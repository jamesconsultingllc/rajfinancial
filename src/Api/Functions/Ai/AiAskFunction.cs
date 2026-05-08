// ============================================================================
// RAJ Financial — AI Ask Function (B2 PR-A3.5)
// ============================================================================
// Endpoint:
//   POST /api/ai/ask — submits a user question to the citation-validated AI
//                      pipeline and returns AiAnsweredQuestion.
//
// Closes ADO #654 (AC1 numeric traceability surfaced via real endpoint) and
// #661 (AC8 numeric bypass-attempt logging at request edge).
// ============================================================================

using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Authorization;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Functions.Ai;

/// <summary>
/// AI question-answer endpoint. Routes through the full safety pipeline:
/// capability gate → citation validator → function-invocation → provider.
/// </summary>
/// <remarks>
///     <para>
///         <b>Endpoint:</b> <c>POST /api/ai/ask</c> — submits an
///         <see cref="AiAskRequest"/> and returns an
///         <see cref="AiAnsweredQuestion"/> whose every numeric assertion is
///         backed by a citation entry (AC1 numeric traceability).
///     </para>
///     <para>
///         Restricted to <c>Advisor</c> and <c>Administrator</c> roles via
///         <see cref="RequireRoleAttribute"/>. Subject to AI tool-calling
///         rate limits via <see cref="RateLimitPolicyAttribute"/>.
///     </para>
/// </remarks>
[RequireRole(ClientManagementTelemetry.RoleAdvisor, ClientManagementTelemetry.RoleAdministrator)]
public partial class AiAskFunction(
    ILogger<AiAskFunction> logger,
    IAiAskService askService)
{
    /// <summary>
    /// Submits the user's question to the citation-validated AI pipeline.
    /// </summary>
    /// <returns>
    ///     <list type="bullet">
    ///         <item><b>200 OK</b> — <see cref="AiAnsweredQuestion"/>.</item>
    ///         <item><b>400 Bad Request</b> — Validation failed. The HTTP
    ///             response carries <c>MiddlewareErrorCodes.ValidationFailed</c>
    ///             at the top level (per the project-wide validation
    ///             pipeline). Per-field AI-specific codes
    ///             (<c>AI_ASK_QUESTION_REQUIRED</c> /
    ///             <c>AI_ASK_QUESTION_TOO_LONG</c>) are set on
    ///             <c>ValidationFailure.ErrorCode</c> for in-process
    ///             consumers but are not exposed to the HTTP response body
    ///             today (known follow-up — see
    ///             <see cref="AiAskRequestValidator"/> remarks).</item>
    ///         <item><b>401 Unauthorized</b> — No authenticated user
    ///             (<c>AUTH_REQUIRED</c>).</item>
    ///         <item><b>403 Forbidden</b> — Caller lacks Advisor/Administrator
    ///             (<c>AUTH_FORBIDDEN</c>).</item>
    ///         <item><b>422 Unprocessable Entity</b> — Citation validation
    ///             rejected the model response (AI safety invariant
    ///             violation).</item>
    ///         <item><b>429 Too Many Requests</b> — Rate-limit policy
    ///             <see cref="RateLimitPolicyKind.AiToolCalling"/> exceeded.</item>
    ///     </list>
    /// </returns>
    [Function("AiAsk")]
    [RateLimitPolicy(RateLimitPolicyKind.AiToolCalling)]
    public async Task<HttpResponseData> Ask(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "ai/ask")]
        HttpRequestData req,
        FunctionContext context)
    {
        var userIdGuid = context.GetUserIdAsGuid();

        if (!userIdGuid.HasValue)
        {
            LogAskMissingContext();
            return await FunctionHelpers.WriteErrorResponse(req, HttpStatusCode.Unauthorized,
                MiddlewareErrorCodes.AuthRequired, "Authentication is required");
        }

        var callerSubjectHash = CallerSubjectHasher.Hash(userIdGuid.Value.ToString());

        if (!context.HasRole(ClientManagementTelemetry.RoleAdvisor)
            && !context.HasRole(ClientManagementTelemetry.RoleAdministrator))
        {
            LogAskForbidden(callerSubjectHash);
            return await FunctionHelpers.WriteErrorResponse(req, HttpStatusCode.Forbidden,
                MiddlewareErrorCodes.AuthForbidden, "Insufficient permissions");
        }

        var request = await context.GetValidatedBodyAsync<AiAskRequest>();

        var answer = await askService.AskAsync(request, context.CancellationToken);

        LogAskAnswered(callerSubjectHash, answer.Citations.Count);

        var response = req.CreateResponse(HttpStatusCode.OK);
        response.Headers.Add(HttpHeaderNames.ContentType, FunctionHelpers.JsonContentType);
        await response.WriteStringAsync(
            JsonSerializer.Serialize(answer, FunctionHelpers.JsonOptions));
        return response;
    }

    [LoggerMessage(EventId = 8210, Level = LogLevel.Warning,
        Message = "AI ask: missing authenticated user context.")]
    private partial void LogAskMissingContext();

    [LoggerMessage(EventId = 8211, Level = LogLevel.Warning,
        Message = "AI ask: caller {CallerSubjectHash} forbidden (lacks Advisor/Administrator role).")]
    private partial void LogAskForbidden(string callerSubjectHash);

    [LoggerMessage(EventId = 8212, Level = LogLevel.Information,
        Message = "AI ask: caller {CallerSubjectHash} answered with {CitationCount} citations.")]
    private partial void LogAskAnswered(string callerSubjectHash, int citationCount);
}
