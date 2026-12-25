namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>Fictitious public-cloud Table endpoints and a SAS-shaped marker query shared by the keyless-path tests.</summary>
internal static class SyntheticTableEndpoints
{
    public const string Scheme = "https://";
    private const string PublicTableSuffix = ".table.core.windows.net/";

    /// <summary>An account for tests of the endpoint rules and the client factory, apart from either store.</summary>
    public const string ExampleAccount = "examplefake01";
    public const string Example = Scheme + ExampleAccount + PublicTableSuffix;

    public const string RateLimitAccount = "examplerlfake01";
    public const string RateLimit = Scheme + RateLimitAccount + PublicTableSuffix;

    public const string ConfirmAccount = "examplecffake01";
    public const string Confirm = Scheme + ConfirmAccount + PublicTableSuffix;

    /// <summary>The SAS signature parameter, which diagnostics must never echo.</summary>
    public const string SasSignatureParameter = "sig=";

    /// <summary>A SAS-shaped query whose signature is the inert marker.</summary>
    public const string SasMarkerQuery = "?sv=2024-01-01&" + SasSignatureParameter + SyntheticTokenCredential.InertMarker;
}
