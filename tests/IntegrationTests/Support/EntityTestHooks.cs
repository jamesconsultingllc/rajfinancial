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
    internal const string EntityTag = "entities";
    internal const string RoleTag = "entity-roles";

    /// <summary>
    /// Runs before every <c>@entities</c> or <c>@entity-roles</c> scenario. Locally it registers a per-scenario fixture
    /// copy, so the Background's probes and requests share its guarded clients; in every mode it then cleans the
    /// synthetic test data.
    /// </summary>
    /// <param name="feature">The feature context that holds the shared Functions host fixture.</param>
    /// <param name="scenario">The scenario whose container receives the per-scenario fixture and whose tags select cleanup.</param>
    [BeforeScenario(Order = 10)]
    [Scope(Tag = EntityTag)]
    [Scope(Tag = RoleTag)]
    public static async Task CleanupBeforeEntityScenarioAsync(FeatureContext feature, ScenarioContext scenario)
    {
        var fixture = feature.FeatureContainer.Resolve<FunctionsHostFixture>();
        if (fixture.IsLocal)
        {
            // Reuse the pre-cleanup probe in this scenario's Background, never across scenarios.
            fixture = fixture.ForEntityScenario();
            scenario.ScenarioContainer.RegisterInstanceAs(fixture);
        }

        await CleanupForTagsAsync(fixture, scenario.ScenarioInfo.CombinedTags);
    }

    internal static async Task CleanupForTagsAsync(FunctionsHostFixture fixture, IEnumerable<string> tags)
    {
        if (fixture.IsLocal)
            await fixture.EnsureHostIsRunningAsync();

        var seedsContacts = tags.Contains(RoleTag, StringComparer.OrdinalIgnoreCase);
        // The transaction ends before authenticated reset/seed requests can sync profiles.
        // No other writer may reuse these identities: exclusive disposable SQL locally,
        // dedicated accounts and per-environment workflow serialization in deployed dev.
        await EntityTestDataCleanup.CleanupAsync(fixture, seedsContacts);
    }

    /// <summary>Clears the process-scoped seeded contacts before each <c>@entity-roles</c> scenario.</summary>
    /// <param name="fixture">The scenario's Functions host fixture; its client, origin-guarded locally, sends the reset.</param>
    /// <param name="authHelper">Provides the administrator token the reset endpoint requires.</param>
    [BeforeScenario(Order = 11)]
    [Scope(Tag = RoleTag)]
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
