using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace RajFinancial.IntegrationTests.Support;

/// <summary>
///     Posts seeded <c>(contactId, ownerUserId)</c> pairs to the running Functions
///     host's <c>/api/testing/seed-contact</c> endpoint. The host gates the endpoint
///     with both <c>ENABLE_CONTACT_TEST_SEEDING=true</c> (see <c>local.settings.json</c>
///     / Function App settings) AND <c>[RequireRole("Administrator")]</c>, so callers
///     MUST supply an Administrator Bearer token via <paramref name="adminToken"/>.
///     A 404 indicates the flag is off; a 401/403 indicates the token is missing,
///     invalid, or lacks the role.
/// </summary>
public static class ContactSeedingHelper
{
    internal const string SeedPath = "/api/testing/seed-contact";
    internal const string ResetPath = "/api/testing/reset-contacts";

    /// <summary>Seeds a single contact → owner mapping.</summary>
    public static async Task SeedAsync(HttpClient client, string adminToken, Guid contactId, Guid ownerUserId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, SeedPath)
        {
            Content = JsonContent.Create(new { contactId, userId = ownerUserId })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        using var response = await client.SendAsync(request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new InvalidOperationException(
                $"Functions host returned 404 from {SeedPath}. " +
                "Ensure ENABLE_CONTACT_TEST_SEEDING=true is set (in src/Api/local.settings.json " +
                "locally, or as an app setting on the deployed Function App) and that the host " +
                "has been restarted after the change.");
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new InvalidOperationException(
                $"Seed-contact returned {(int)response.StatusCode} {response.StatusCode}. " +
                "The endpoint requires an Administrator Bearer token — verify the admin test " +
                "user is configured (Entra:TestUsers:Administrator + TEST_ADMINISTRATOR_PASSWORD) " +
                "and was granted the Administrator app-role in Entra.");
        }

        if (!response.IsSuccessStatusCode)
        {
            if (client.BaseAddress?.IsLoopback == true)
                throw new InvalidOperationException($"Seed-contact returned {(int)response.StatusCode}.");

            var body = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException(
                $"Seed-contact returned {(int)response.StatusCode} {response.StatusCode} for " +
                $"contactId={contactId}, userId={ownerUserId}. Body: {body}");
        }
    }

    /// <summary>Clears every seeded contact. Invoke between scenarios.</summary>
    public static async Task ResetAsync(HttpClient client, string adminToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ResetPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        using var response = await client.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return;
        }

        // 401/403 means admin credentials are missing or invalid — fail loudly so
        // CI surfaces the misconfiguration rather than silently running scenarios
        // against a stale, non-reset contact map.
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new InvalidOperationException(
                $"Reset-contacts returned {(int)response.StatusCode} {response.StatusCode}. " +
                "The endpoint requires an Administrator Bearer token.");
        }

        if (!response.IsSuccessStatusCode && client.BaseAddress?.IsLoopback == true)
            throw new HttpRequestException($"Reset-contacts returned {(int)response.StatusCode}.", null, response.StatusCode);

        response.EnsureSuccessStatusCode();
    }
}
