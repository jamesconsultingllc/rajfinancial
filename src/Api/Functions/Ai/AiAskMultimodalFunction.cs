using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Authorization;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.RateLimit;

namespace RajFinancial.Api.Functions.Ai;

/// <summary>
/// Multimodal AI question-answer endpoint. Accepts a <c>multipart/form-data</c> body
/// with one <c>question</c> text part and zero or more <c>attachment</c> file parts
/// (image/* or application/pdf). Routes through the chat or vision deployment based
/// on whether attachments were supplied. (AB#688) Attachments are refused by default:
/// while <c>Ai:Safety:Multimodal:AllowAttachments</c> is off, the service rejects any
/// request that carries one before it reaches the provider. (AB#1137)
/// </summary>
/// <remarks>
/// <para>
/// Restricted to <c>Advisor</c> and <c>Administrator</c> roles. Subject to the
/// AI tool-calling rate-limit policy.
/// </para>
/// <para>
/// Status codes: 200 / 400 (malformed multipart, missing question) / 401 / 403 /
/// 413 (oversize attachment, oversize total, too many attachments) /
/// 415 (unsupported media type) / 422 (citation validation failure, or
/// <c>AI_ASK_ATTACHMENTS_DISABLED</c> when a valid attachment is sent while the
/// attachment gate is off) / 429 (rate limit).
/// </para>
/// </remarks>
[RequireRole(ClientManagementTelemetry.RoleAdvisor, ClientManagementTelemetry.RoleAdministrator)]
public partial class AiAskMultimodalFunction(
    ILogger<AiAskMultimodalFunction> logger,
    IAiMultimodalAskService askService,
    MultimodalRequestParser parser)
{
    private const string ASK_CANCELED = "AI_ASK_CANCELED";

    [Function("AiAskMultimodal")]
    [RateLimitPolicy(RateLimitPolicyKind.AiToolCalling)]
    public async Task<HttpResponseData> Ask(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "ai/ask/multimodal")]
        HttpRequestData req,
        FunctionContext context)
    {
        // This endpoint always writes JSON, including errors handled by ExceptionMiddleware.
        // ApiErrorResponse has no MemoryPack formatter, even when production prefers binary.
        context.Items[FunctionContextKeys.ResponseContentType] = SerializationFactory.JsonContentType;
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

        string? failureStage = AiAskMultimodalTelemetry.Parsing;
        var responseWritten = false;
        try
        {
            var parseResult = await parser.ParseAsync(req, context, context.CancellationToken);
            if (!parseResult.IsSuccess)
            {
                failureStage = AiAskMultimodalTelemetry.RejectionResponse;
                var status = parseResult.FailureStatus!.Value;
                AiAskMultimodalTelemetry.Observe(
                    () => LogAskRejected(callerSubjectHash, parseResult.FailureCode!, (int)status),
                    sinkWriteFailuresOnly: true);
                var failure = await FunctionHelpers.WriteErrorResponse(
                    req,
                    status,
                    parseResult.FailureCode!,
                    parseResult.FailureMessage ?? "Multimodal Ask request was rejected.");
                responseWritten = true;
                RecordRejected(parseResult.FailureCode!);
                return failure;
            }

            HttpResponseData? response = null;
            failureStage = null; // Service reports its own failures up to the response callback.
            var answer = await askService.AskAsync(parseResult.Request!, async result =>
            {
                failureStage = AiAskMultimodalTelemetry.AnswerResponse;
                response = req.CreateResponse(HttpStatusCode.OK);
                response.Headers.Add(HttpHeaderNames.ContentType, FunctionHelpers.JsonContentType);
                await response.WriteStringAsync(
                    JsonSerializer.Serialize(result, FunctionHelpers.JsonOptions), context.CancellationToken);
                responseWritten = true;
            }, context.CancellationToken);

            var attachments = parseResult.Request!.Attachments;
            AiAskMultimodalTelemetry.Observe(() => AiAskMultimodalTelemetry.RecordSuccess(attachments));
            AiAskMultimodalTelemetry.Observe(() => LogAskAnswered(callerSubjectHash, attachments.Count, answer.Citations.Count));
            return response!;
        }
        catch (Exception ex) when (responseWritten)
        {
            // Already counted: never count again. ExceptionMiddleware handles anything escaping after the write.
            throw MultimodalAskFailure.Sanitize(ex);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            RecordRejected(ASK_CANCELED);
            throw new OperationCanceledException(context.CancellationToken);
        }
        catch (Exception ex)
        {
            var safe = MultimodalAskFailure.Sanitize(ex);
            var code = ExceptionClassification.MapToResponseErrorCode(safe);
            RecordRejected(code ?? MiddlewareErrorCodes.InternalError);
            if (failureStage is not null)
                AiAskMultimodalTelemetry.Observe(() => LogRequestFailed(failureStage, ex.GetType().FullName));
            throw safe;
        }

        static void RecordRejected(string errorCode)
        {
            var tags = new TagList
            {
                { AiAskMultimodalTelemetry.TagOutcome, AiAskMultimodalTelemetry.OutcomeRejected },
                { AiAskMultimodalTelemetry.TagErrorCode, errorCode },
            };
            AiAskMultimodalTelemetry.Observe(() => AiAskMultimodalTelemetry.Requests?.Add(1, tags));
        }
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

    [LoggerMessage(EventId = 8224, Level = LogLevel.Error,
        Message = "AI multimodal request failed at {FailureKind} (errorType={ErrorType}).")]
    private partial void LogRequestFailed(string failureKind, string? errorType);
}
