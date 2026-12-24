namespace RajFinancial.Api.Services.Mcp;

/// <summary>Who is calling, in the invocation's own scope, for the audit of its tool call.</summary>
internal sealed class McpCallContext
{
    public string? SubjectHash { get; set; }

    public string? ClientId { get; set; }

    /// <summary>The protocol version date the client named, or <c>null</c> if it named none.</summary>
    public string? ProtocolVersion { get; set; }

    /// <summary>A tool of this call has begun, so a failure from here on is not the message's.</summary>
    public bool ToolStarted { get; set; }

    /// <summary>The call is already on record as refused, so its error answer is not recorded again.</summary>
    public bool Recorded { get; set; }
}
