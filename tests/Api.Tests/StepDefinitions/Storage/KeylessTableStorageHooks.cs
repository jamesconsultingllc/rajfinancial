using AwesomeAssertions;
using RajFinancial.Api.Tests.Services.Storage;
using Reqnroll;

namespace RajFinancial.Api.Tests.StepDefinitions.Storage;

/// <summary>
/// Checks the real scenario teardown of <c>KeylessTableStorage.feature</c> (AB#674). Before the feature it holds the
/// token-file variable at the runner's own value or, when the runner has none, at the inert
/// <see cref="KeylessCredentialInputs.RunnerTokenFilePath"/>, so a restore that loses the value fails on every runner.
/// Before each scenario, and after the last one, the variable must hold that value again: each scenario's
/// <see cref="KeylessTableStorageContext"/> restores it when Reqnroll disposes the context. The check compares the
/// values without printing them, and the feature runs alone (<c>@nonparallel</c>), so no other test sees the inert value.
/// </summary>
[Binding]
public static class KeylessTableStorageHooks
{
    private const string FEATURE_TAG = "table-storage-auth";
    private const string TOKEN_FILE_VARIABLE = TableStoreFailures.FederatedTokenFileVariable;
    internal const string Restored =
        "Reqnroll disposes each scenario's context, which restores the value the scenario started with";
    internal const string EndsFollowStarts = "Reqnroll ends the feature only on a runner that started it";

    private static string? runnerValue;
    private static string? featureValue;
    private static int featureStarts;

    // Reqnroll starts the feature on each pooled test runner that runs one of its scenarios and ends it on each of
    // them when the feature's class is released, so a second runner can start it before the first ends it. Only the
    // first start records the runner's value, and only the last end restores it.
    [BeforeFeature(FEATURE_TAG)]
    public static void HoldTheTokenFileVariable()
    {
        if (featureStarts++ > 0)
            return;

        runnerValue = Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE);
        featureValue = runnerValue ?? KeylessCredentialInputs.RunnerTokenFilePath;
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, featureValue);
    }

    // Each scenario checks the previous scenario's teardown, so a leak fails a named scenario.
    [BeforeScenario(FEATURE_TAG)]
    public static void ThePreviousScenarioRestoredTheTokenFileVariable() => AssertHeld();

    [AfterFeature(FEATURE_TAG)]
    public static void TheLastScenarioRestoredTheTokenFileVariable()
    {
        // An end without a start would drive the count below zero, and the runner's value would never be restored.
        featureStarts.Should().BePositive(EndsFollowStarts);
        try
        {
            AssertHeld();
        }
        finally
        {
            if (--featureStarts == 0)
                Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, runnerValue);
        }
    }

    private static void AssertHeld() =>
        string.Equals(Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE), featureValue, StringComparison.Ordinal)
            .Should().BeTrue(Restored);
}
