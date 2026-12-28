namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Inputs of the keyless credential tests. Literals on purpose, independent of the production constants.
/// </summary>
internal static class KeylessCredentialInputs
{
    /// <summary>The one scope the keyless credential serves, so the tests check it independently.</summary>
    public const string StorageScope = "https://storage.azure.com/.default";

    /// <summary>
    /// A synthetic workload-identity token-file path (AB#674 D2). It carries the inert marker, so any echo of
    /// the value is caught.
    /// </summary>
    public const string TokenFilePath = @"C:\example\" + SyntheticTokenCredential.InertMarker + @"\token";

    /// <summary>
    /// A synthetic value standing in for the runner's own token-file path, distinct from
    /// <see cref="TokenFilePath"/> so a restore can be told apart from a test's value. No such file exists.
    /// </summary>
    public const string RunnerTokenFilePath = @"C:\example\runner\" + SyntheticTokenCredential.InertMarker + @"\token";
}
