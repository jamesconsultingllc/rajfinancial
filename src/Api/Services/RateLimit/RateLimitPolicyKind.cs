namespace RajFinancial.Api.Services.RateLimit;

public enum RateLimitPolicyKind
{
    None = 0,
    Bypass = 1,
    AiToolCalling = 2,

    /// <summary>A request to the MCP endpoint, counted per user and client application.</summary>
    McpToolCalling = 3,
}
