using Azure.Identity;

namespace RajFinancial.Architecture.Tests.Fixtures.ConfiguredCredentials;

/// <summary>
/// Builds the default credential chain's options. Read as IL by <c>TableStorageCredentialInvariantsTests</c> to prove
/// its forbidden-credential rule (NetArchTest) sees that dependency; never executed. Azure.Core's evaluation-only
/// (SCME0002) configuration-driven credential surface has no compiled fixture: it is emitted in memory
/// (TableStorageInMemoryRuleFixtures.ConfigurationDrivenSurface) and checked by the IL configuration-surface rule.
/// </summary>
internal static class BuildsDefaultCredentialOptions
{
    internal static object Options() => new DefaultAzureCredentialOptions();
}
