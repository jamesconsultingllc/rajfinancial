using Microsoft.Extensions.Logging;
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
///     Records each refusal of the MCP endpoint: a fixed reason and, only for a token whose signature
///     was verified, the caller hash and the client. Never text from the request.
/// </summary>
internal sealed partial class McpRefusalLog(ILogger<McpRefusalLog> logger)
{
    public void Record(string reason, string? callerHash = null, string? clientId = null, string? errorType = null) =>
        LogRefused(reason, callerHash, clientId, errorType);

    public void Record(string reason, McpCaller caller) =>
        LogRefused(reason, CallerSubjectHasher.Hash(caller.ObjectId), caller.ClientId, null);

    /// <summary>A call of a tool that does not exist. The name it was given is not written down.</summary>
    public void RecordUnknownTool(string? callerHash, string? clientId) =>
        LogUnknownTool(McpRefusalReason.UnknownTool, callerHash, clientId);

    /// <summary>A fault of the server, not of the caller, met while a message was handled.</summary>
    public void RecordFault(string errorType) => LogFault(errorType);

    [LoggerMessage(EventId = 5604, Level = LogLevel.Error,
        Message = "MCP server fault while handling a message: errorType={ErrorType}")]
    private partial void LogFault(string errorType);

    [LoggerMessage(EventId = 5601, Level = LogLevel.Warning,
        Message = "MCP request refused: reason={Reason} callerHash={CallerHash} clientId={ClientId} "
                  + "errorType={ErrorType}")]
    private partial void LogRefused(string reason, string? callerHash, string? clientId, string? errorType);

    [LoggerMessage(EventId = 5602, Level = LogLevel.Warning,
        Message = "MCP request refused: reason={Reason} tool=unknown callerHash={CallerHash} clientId={ClientId}")]
    private partial void LogUnknownTool(string reason, string? callerHash, string? clientId);
}
