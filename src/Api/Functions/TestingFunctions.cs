using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Authorization;
using RajFinancial.Api.Services.Contacts;

namespace RajFinancial.Api.Functions;

/// <summary>
///     Test-only endpoints for seeding integration test data into the running host.
///     Triple-guarded for defense-in-depth:
///     <list type="number">
///         <item>The <c>ENABLE_CONTACT_TEST_SEEDING</c> environment flag must be
///             <c>true</c> (returns 404 otherwise, so production cannot reach the route
///             even if the assembly is deployed there).</item>
///         <item><see cref="RequireRoleAttribute"/> requires the caller to present a
///             valid Entra token containing the <c>Administrator</c> app-role
///             (401 if unauthenticated, 403 if authenticated without role).</item>
///         <item><see cref="ContactResolverRegistration.ShouldUseSeedableResolver"/>
///             throws at startup unless the host runs in Development or Dev, so the seedable
///             resolver is never even constructed elsewhere.</item>
///     </list>
///     Together these mean a public dev Function App with the flag set still
///     refuses anonymous callers — only callers holding an Administrator token
///     issued for this tenant can mutate the in-memory contact resolver.
/// </summary>
/// <remarks>
///     The Functions host runs out-of-process from the test runner, so Reqnroll
///     steps cannot directly mutate DI singletons. This bridge lets
///     <c>Given a contact "x" exists for user "y"</c> steps seed the
///     <see cref="SeedableContactResolver" /> via an HTTP POST.
/// </remarks>
[RequireRole("Administrator")]
public partial class TestingFunctions(
    ILogger<TestingFunctions> logger,
    IContactResolver contactResolver)
{
    private const string INVALID_JSON_MESSAGE = "Invalid JSON.";
    private const string BAD_SEED_PAYLOAD_MESSAGE = "Bad seed payload: contactId and userId must be non-empty GUIDs.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    ///     Seeds a single <c>(contactId, ownerUserId)</c> pair into the seedable
    ///     contact resolver. Returns 404 if the feature is disabled or if the
    ///     resolver is not the seedable variant.
    /// </summary>
    [Function("SeedContact")]
    public async Task<HttpResponseData> SeedContact(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "testing/seed-contact")]
        HttpRequestData req)
    {
        if (!IsTestSeedingEnabled() || contactResolver is not SeedableContactResolver seedable)
        {
            return req.CreateResponse(HttpStatusCode.NotFound);
        }

        SeedContactRequest? payload;
        string bodyText;
        try
        {
            if (req.FunctionContext.Items.TryGetValue(FunctionContextKeys.RequestBody, out var bodyObj)
                && bodyObj is string stashed
                && !string.IsNullOrWhiteSpace(stashed))
            {
                bodyText = stashed;
            }
            else
            {
                using var reader = new StreamReader(req.Body);
                bodyText = await reader.ReadToEndAsync();
            }

            payload = string.IsNullOrWhiteSpace(bodyText)
                ? null
                : JsonSerializer.Deserialize<SeedContactRequest>(bodyText, JsonOptions);
        }
        catch (JsonException ex)
        {
            LogInvalidSeedJson(ex);
            var errResp = req.CreateResponse(HttpStatusCode.BadRequest);
            // The JsonException is logged above; its message never goes to the caller.
            await errResp.WriteStringAsync(INVALID_JSON_MESSAGE);
            return errResp;
        }

        if (payload is null || payload.ContactId == Guid.Empty || payload.UserId == Guid.Empty)
        {
            var errResp = req.CreateResponse(HttpStatusCode.BadRequest);
            // The request body is never echoed back.
            await errResp.WriteStringAsync(BAD_SEED_PAYLOAD_MESSAGE);
            return errResp;
        }

        seedable.Seed(payload.ContactId, payload.UserId);
        LogContactSeeded(payload.ContactId, payload.UserId);

        return req.CreateResponse(HttpStatusCode.NoContent);
    }

    /// <summary>Clears every seeded contact. Called between scenarios.</summary>
    [Function("ResetSeededContacts")]
    public HttpResponseData ResetSeededContacts(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "testing/reset-contacts")]
        HttpRequestData req)
    {
        if (!IsTestSeedingEnabled() || contactResolver is not SeedableContactResolver seedable)
        {
            return req.CreateResponse(HttpStatusCode.NotFound);
        }

        seedable.Clear();
        return req.CreateResponse(HttpStatusCode.NoContent);
    }

    private static bool IsTestSeedingEnabled() =>
        string.Equals(
            Environment.GetEnvironmentVariable("ENABLE_CONTACT_TEST_SEEDING"),
            "true",
            StringComparison.OrdinalIgnoreCase);

    private sealed record SeedContactRequest(Guid ContactId, Guid UserId);

    [LoggerMessage(EventId = 9501, Level = LogLevel.Warning, Message = "Invalid JSON on seed-contact request")]
    private partial void LogInvalidSeedJson(Exception ex);

    [LoggerMessage(EventId = 9502, Level = LogLevel.Information, Message = "Seeded test contact {ContactId} -> user {UserId}")]
    private partial void LogContactSeeded(Guid contactId, Guid userId);
}
