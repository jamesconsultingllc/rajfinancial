namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>Synthetic legacy connection strings for keyless-path tests (no real account or key).</summary>
internal static class SyntheticStorageConnection
{
    /// <summary>
    /// A parseable shared-key connection string whose table endpoint is a closed loopback port, so
    /// even a fallback regression that used it could not send a request off this machine or reach a
    /// running Azurite instance.
    /// </summary>
    public const string LoopbackOnly =
        "DefaultEndpointsProtocol=http;AccountName=examplelegacy01;AccountKey=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=;" +
        "TableEndpoint=http://127.0.0.1:9/examplelegacy01";
}
