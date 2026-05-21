using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.EntityFrameworkCore;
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
/// Multimodal AI question-answer endpoint. Accepts a <c>multipart/form-data</c> body
/// with one <c>question</c> text part and zero or more <c>attachment</c> file parts
/// (image/* or application/pdf). Routes through the chat or vision deployment based
/// on whether attachments were supplied. (AB#688)
/// </summary>
/// <remarks>
/// <para>
/// Restricted to <c>Advisor</c> and <c>Administrator</c> roles. Subject to the
/// AI tool-calling rate-limit policy.
/// </para>
/// <para>
/// Status codes: 200 / 400 (malformed multipart, missing question) / 401 / 403 /
/// 413 (oversize attachment, oversize total, too many attachments) /
/// 415 (unsupported media type) / 422 (citation validation failure) /
/// 429 (rate limit).
/// </para>
/// </remarks>
[RequireRole(ClientManagementTelemetry.RoleAdvisor, ClientManagementTelemetry.RoleAdministrator)]
public partial class AiAskMultimodalFunction(
    ILogger<AiAskMultimodalFunction> logger,
    IAiMultimodalAskService askService,
    MultimodalRequestParser parser)
{
    [Function("AiAskMultimodal")]
    [RateLimitPolicy(RateLimitPolicyKind.AiToolCalling)]
    public async Task<HttpResponseData> Ask(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "ai/ask/multimodal")]
        HttpRequestData req,
        FunctionContext context)
    {
        var userIdGuid = context.GetUserIdAsGuid();

        // [RequireRole] above causes AuthorizationMiddleware to short-circuit
        // unauthenticated/unauthorized requests with 401/403 before this function
        // runs, so these guards are defense-in-depth. We deliberately do NOT
        // increment the rejected counter here — middleware-rejected requests
        // never reach this code path in production, and emitting the counter
        // only from the test-harness path would skew metrics.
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

        var parseResult = await parser.ParseAsync(req, context, context.CancellationToken);
        if (!parseResult.IsSuccess)
        {
            RecordRejected(parseResult.FailureCode!);
            LogAskRejected(callerSubjectHash, parseResult.FailureCode!, (int)parseResult.FailureStatus!.Value);
            return await FunctionHelpers.WriteErrorResponse(
                req,
                parseResult.FailureStatus.Value,
                parseResult.FailureCode!,
                parseResult.FailureMessage ?? "Multimodal Ask request was rejected.");
        }

        AiAnsweredQuestion answer;
        try
        {
            answer = await askService.AskAsync(parseResult.Request!, context.CancellationToken);
        }
        catch (Exception ex)
        {
            // Record the terminal-rejected outcome before the exception propagates.
            // The success-path counter increment lives in AiMultimodalAskService and
            // runs only after deserialization; any exception path (provider failure,
            // citation validation, cancellation, etc.) must still be counted so
            // total request volume is accurate. Note ExceptionMiddleware rethrows
            // OperationCanceledException without writing a response envelope, so
            // those calls terminate the request without a status code — they are
            // still tagged AI_ASK_CANCELED here for visibility.
            RecordRejected(ClassifyExceptionCode(ex));
            throw;
        }

        LogAskAnswered(callerSubjectHash, parseResult.Request!.Attachments.Count, answer.Citations.Count);

        var response = req.CreateResponse(HttpStatusCode.OK);
        response.Headers.Add(HttpHeaderNames.ContentType, FunctionHelpers.JsonContentType);
        await response.WriteStringAsync(
            JsonSerializer.Serialize(answer, FunctionHelpers.JsonOptions));
        return response;

        static void RecordRejected(string errorCode)
        {
            var tags = new TagList
            {
                { AiAskMultimodalTelemetry.TagOutcome, AiAskMultimodalTelemetry.OutcomeRejected },
                { AiAskMultimodalTelemetry.TagErrorCode, errorCode },
            };
            AiAskMultimodalTelemetry.Requests.Add(1, tags);
        }

        static string ClassifyExceptionCode(Exception ex) => ex switch
        {
            // Mirror ExceptionMiddleware.HandleExceptionAsync so the
            // ai.ask.multimodal.requests.count error_code tag matches the stable
            // error code that ExceptionMiddleware writes to the response envelope.
            OperationCanceledException => "AI_ASK_CANCELED",
            BusinessRuleException brex => brex.ErrorCode,
            ConflictException cex => cex.ErrorCode,
            NotFoundException nfe => nfe.ErrorCode,
            ValidationException => MiddlewareErrorCodes.ValidationFailed,
            UnauthorizedException => MiddlewareErrorCodes.AuthRequired,
            ForbiddenException => MiddlewareErrorCodes.AuthForbidden,
            DbUpdateConcurrencyException => MiddlewareErrorCodes.DbConcurrencyConflict,
            ConfigurationException => MiddlewareErrorCodes.ConfigurationError,
            _ => MiddlewareErrorCodes.InternalError,
        };
    }

    [LoggerMessage(EventId = 8220, Level = LogLevel.Warning,
        Message = "AI multimodal ask: missing authenticated user context.")]
    private partial void LogAskMissingContext();

    [LoggerMessage(EventId = 8221, Level = LogLevel.Warning,
        Message = "AI multimodal ask: caller {CallerSubjectHash} forbidden (lacks Advisor/Administrator role).")]
    private partial void LogAskForbidden(string callerSubjectHash);

    [LoggerMessage(EventId = 8222, Level = LogLevel.Warning,
        Message = "AI multimodal ask: caller {CallerSubjectHash} rejected (code={ErrorCode}, status={StatusCode}).")]
    private partial void LogAskRejected(string callerSubjectHash, string errorCode, int statusCode);

    [LoggerMessage(EventId = 8223, Level = LogLevel.Information,
        Message = "AI multimodal ask: caller {CallerSubjectHash} answered with {AttachmentCount} attachments and {CitationCount} citations.")]
    private partial void LogAskAnswered(string callerSubjectHash, int attachmentCount, int citationCount);
}
