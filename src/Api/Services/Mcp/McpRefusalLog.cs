using Microsoft.Extensions.Logging;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Services.Ai.Safety;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>Why a request was refused. A closed list: nothing from a request is ever a reason.</summary>
internal static class McpRefusalReason
{
    public const string HostNotAllowed = "host_not_allowed";
    public const string OriginNotAllowed = "origin_not_allowed";
    public const string MethodNotAllowed = "method_not_allowed";
    public const string NoToken = "no_token";
    public const string InvalidToken = "invalid_token";
    public const string TokenExpired = "token_expired";
    public const string TokenCheckFailed = "token_check_failed";
    public const string SigningKeysUnavailable = "signing_keys_unavailable";
    public const string IssuerMismatch = "issuer_mismatch";
    public const string NotAUser = "not_a_user";
    public const string WrongTenant = "wrong_tenant";
    public const string UnknownClient = "unknown_client";
    public const string MissingScope = "missing_scope";
    public const string RateLimited = "rate_limited";
    public const string RateLimitUnavailable = "rate_limit_unavailable";
    public const string UnsupportedMediaType = "unsupported_media_type";
    public const string BodyTooLarge = "body_too_large";
    public const string NotOneMessage = "not_one_message";
    public const string ProtocolRefused = "protocol_refused";
    public const string ProtocolError = "protocol_error";
    public const string UnreadableMessage = "unreadable_message";
    public const string UnknownTool = "unknown_tool";
    public const string TimedOut = "timed_out";
}

/// <summary>
///     Records the refusals of the MCP endpoint: a fixed reason and, only for a token whose signature
///     was verified, the caller hash and the client. Never text from the request. A verified caller's
///     refusal writes its own line. Anyone can cause the others, so they are counted, and each reason
///     writes at most one line in an interval.
/// </summary>
internal sealed partial class McpRefusalLog(ILogger<McpRefusalLog> logger, TimeProvider time)
{
    private static readonly TimeSpan AnonymousLineInterval = TimeSpan.FromMinutes(1);

    private readonly Lock gate = new();

    // Keyed by McpRefusalReason, so it cannot grow past that list.
    private readonly Dictionary<string, (long LineAt, long NotLogged)> anonymous = new(StringComparer.Ordinal);

    /// <summary>A refusal of a request whose token was verified.</summary>
    public void Record(string reason, string? callerHash, string? clientId, string? errorType = null) =>
        LogRefused(reason, callerHash, clientId, errorType);

    public void Record(string reason, McpCaller caller) =>
        LogRefused(reason, CallerSubjectHasher.Hash(caller.ObjectId), caller.ClientId, null);

    /// <summary>A refusal before any token was verified.</summary>
    public void RecordAnonymous(string reason, string? errorType = null)
    {
        MiddlewareTelemetry.RecordAnonymousMcpRefusal(reason);
        if (TryTakeLine(reason, out var notLogged))
        {
            LogAnonymous(reason, errorType, notLogged);
        }
    }

    // True when this refusal may write a line, with how many of its reason wrote none since the last.
    private bool TryTakeLine(string reason, out long notLogged)
    {
        var now = time.GetTimestamp();
        lock (gate)
        {
            var seen = anonymous.TryGetValue(reason, out var last);
            var take = !seen || time.GetElapsedTime(last.LineAt, now) >= AnonymousLineInterval;
            notLogged = take ? last.NotLogged : 0;
            anonymous[reason] = take ? (now, 0) : (last.LineAt, last.NotLogged + 1);
            return take;
        }
    }

    /// <summary>A call of a tool that does not exist. The name it was given is not written down.</summary>
    public void RecordUnknownTool(string? callerHash, string? clientId) =>
        LogUnknownTool(McpRefusalReason.UnknownTool, callerHash, clientId);

    /// <summary>A fault of the server, not of the caller, met while a message was handled.</summary>
    public void RecordFault(string errorType) => LogFault(errorType);

    [LoggerMessage(EventId = 5604, Level = LogLevel.Error,
        Message = "MCP server fault while handling a message: errorType={ErrorType}")]
    private partial void LogFault(string errorType);

    [LoggerMessage(EventId = 5605, Level = LogLevel.Warning,
        Message = "MCP request refused: reason={Reason} errorType={ErrorType} notLogged={NotLogged}")]
    private partial void LogAnonymous(string reason, string? errorType, long notLogged);

    [LoggerMessage(EventId = 5601, Level = LogLevel.Warning,
        Message = "MCP request refused: reason={Reason} callerHash={CallerHash} clientId={ClientId} "
                  + "errorType={ErrorType}")]
    private partial void LogRefused(string reason, string? callerHash, string? clientId, string? errorType);

    [LoggerMessage(EventId = 5602, Level = LogLevel.Warning,
        Message = "MCP request refused: reason={Reason} tool=unknown callerHash={CallerHash} clientId={ClientId}")]
    private partial void LogUnknownTool(string reason, string? callerHash, string? clientId);
}
