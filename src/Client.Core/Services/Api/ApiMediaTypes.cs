namespace RajFinancial.Client.Core.Services.Api;

/// <summary>
/// HTTP / wire-format related constants for the RAJ Financial API client.
/// </summary>
public static class ApiMediaTypes
{
    /// <summary>MemoryPack binary content type (negotiated via <c>Accept</c>).</summary>
    public const string MemoryPack = "application/x-memorypack";

    /// <summary>JSON content type (fallback / browser-readable APIs).</summary>
    public const string Json = "application/json";

    /// <summary>HTTP <c>Authorization</c> bearer scheme.</summary>
    public const string BearerScheme = "Bearer";
}
