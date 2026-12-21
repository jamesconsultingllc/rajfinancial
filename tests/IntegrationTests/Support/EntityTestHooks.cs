using Reqnroll;

namespace RajFinancial.IntegrationTests.Support;

/// <summary>
/// Reqnroll hooks that keep entity-related tests isolated across runs by
/// wiping residual test data before each scenario tagged <c>@entities</c>
/// or <c>@entity-roles</c>.
/// </summary>
[Binding]
public static class EntityTestHooks
{
    private const string ROLE_TAG = "entity-roles";

    [BeforeScenario(Order = 10)]
    [Scope(Tag = "entities")]
    [Scope(Tag = ROLE_TAG)]
    public static async Task CleanupBeforeEntityScenarioAsync(FeatureContext feature, ScenarioContext scenario)
    {
        var fixture = feature.FeatureContainer.Resolve<FunctionsHostFixture>();
        if (fixture.IsLocal)
        {
            // Reuse the pre-cleanup probe in this scenario's Background, never across scenarios.
            fixture = fixture.ForEntityScenario();
            scenario.ScenarioContainer.RegisterInstanceAs(fixture);
            await fixture.EnsureHostIsRunningAsync();
        }

        var seedsContacts = scenario.ScenarioInfo.CombinedTags.Contains(ROLE_TAG, StringComparer.OrdinalIgnoreCase);
        // The transaction ends before authenticated reset/seed requests can sync profiles.
        // No other writer may reuse these identities: exclusive disposable SQL locally,
        // dedicated accounts and per-ref workflow serialization in deployed dev.
        await EntityTestDataCleanup.CleanupAsync(fixture, seedsContacts);
    }

    [BeforeScenario(Order = 11)]
    [Scope(Tag = ROLE_TAG)]
    public static async Task ResetSeededContactsAsync(FunctionsHostFixture fixture, TestAuthHelper authHelper)
    {
        // The SeedableContactResolver is process-scoped: contacts seeded by a prior
        // scenario remain in memory and could mask "this contactId is not seeded"
        // assertions in subsequent scenarios. Reset between role scenarios so
        // each test starts from an empty contact map.
        var adminToken = await authHelper.GetAdminTokenAsync();
        await ContactSeedingHelper.ResetAsync(fixture.Client, adminToken);
    }
}
