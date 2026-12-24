using RajFinancial.Api.Services.Ai.Safety;

namespace RajFinancial.Api.Services.Mcp;

/// <summary>Who is calling, in the invocation's own scope, for the audit of its tool call.</summary>
internal sealed class McpCallContext
{
    /// <summary>The verified caller's hash, or <c>null</c> until the call is admitted.</summary>
    public string? SubjectHash { get; private set; }

    public string? ClientId { get; private set; }

    /// <summary>The protocol version date the client named, or <c>null</c> if it named none.</summary>
    public string? ProtocolVersion { get; set; }

    /// <summary>A tool of this call has begun, so a failure from here on is not the message's.</summary>
    public bool ToolStarted { get; set; }

    /// <summary>The call is already on record as refused, so its error answer is not recorded again.</summary>
    public bool Recorded { get; set; }

    /// <summary>Names the caller, once the token is verified and the call is within its limit.</summary>
    public void Admit(McpCaller caller)
    {
        SubjectHash = CallerSubjectHasher.Hash(caller.ObjectId);
        ClientId = caller.ClientId;
    }
}
