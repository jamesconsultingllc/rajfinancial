namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>Fictitious public-cloud Table endpoints and a SAS-shaped marker query shared by the keyless-path tests.</summary>
internal static class SyntheticTableEndpoints
{
    public const string Scheme = "https://";

    /// <summary>The public-cloud Table host suffix, without the trailing slash.</summary>
    public const string PublicTableHostSuffix = ".table.core.windows.net";

    private const string PUBLIC_TABLE_SUFFIX = PublicTableHostSuffix + "/";

    /// <summary>An account for tests of the endpoint rules and the client factory, apart from either store.</summary>
    public const string ExampleAccount = "examplefake01";
    public const string Example = Scheme + ExampleAccount + PUBLIC_TABLE_SUFFIX;

    /// <summary><see cref="ExampleAccount"/> in capitals, for tests that an endpoint is normalized to lower case.</summary>
    public const string ExampleAccountInCapitals = "EXAMPLEFAKE01";

    public const string RateLimitAccount = "examplerlfake01";
    public const string RateLimit = Scheme + RateLimitAccount + PUBLIC_TABLE_SUFFIX;

    public const string ConfirmAccount = "examplecffake01";
    public const string Confirm = Scheme + ConfirmAccount + PUBLIC_TABLE_SUFFIX;

    /// <summary>The SAS signature parameter, which diagnostics must never echo.</summary>
    public const string SasSignatureParameter = "sig=";

    /// <summary>A SAS-shaped query whose signature is the inert marker.</summary>
    public const string SasMarkerQuery = "?sv=2024-01-01&" + SasSignatureParameter + SyntheticTokenCredential.InertMarker;
}
