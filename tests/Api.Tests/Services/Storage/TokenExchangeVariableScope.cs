namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Clears the workload-identity token-file variable for one test or scenario, then restores the value it
/// found (AB#674 D2). A runner with workload identity (for example a self-hosted agent on AKS) sets the
/// variable, and the keyless tests that expect a token or a passing startup would get the refusal instead.
/// The affected tests are whole test classes (each class with a test that needs the variable absent, including
/// that class's other tests) and every keyless scenario: each class instance and each scenario takes a fresh
/// scope, and the tests that need the variable present set it while holding that scope (the scenarios through
/// <see cref="Set"/>). The only other writer is <c>KeylessTableStorageHooks</c>, which holds the runner's value, or an
/// inert one, for the keyless feature and then restores the runner's value. Every other test keeps the runner's
/// environment. The variable is process-wide, so the test classes that use a scope run in
/// <see cref="TokenExchangeVariableCollection"/>, and the scenarios run in Reqnroll's non-parallel collection for
/// <c>@nonparallel</c> features.
/// </summary>
internal sealed class TokenExchangeVariableScope : IDisposable
{
    private const string VARIABLE = TableStoreFailures.FederatedTokenFileVariable;

    // A field initializer runs before the constructor body, so this records the value before it is cleared.
    private readonly string? found = Environment.GetEnvironmentVariable(VARIABLE);
    private bool restored;

    private TokenExchangeVariableScope() => Environment.SetEnvironmentVariable(VARIABLE, null);

    /// <summary>Records the variable's current value and clears it until the scope is disposed.</summary>
    internal static TokenExchangeVariableScope Clear() => new();

    /// <summary>
    /// Sets the variable for the rest of the scope. A disposed scope throws instead, because nothing would restore
    /// the value afterwards.
    /// </summary>
    internal void Set(string? value)
    {
        ObjectDisposedException.ThrowIf(restored, this);
        Environment.SetEnvironmentVariable(VARIABLE, value);
    }

    /// <summary>Restores the value the scope found, whatever the test set meanwhile.</summary>
    public void Dispose()
    {
        restored = true;
        Environment.SetEnvironmentVariable(VARIABLE, found);
    }
}

/// <summary>
/// Serializes the tests that clear or set the process-wide token-exchange variable. Disabling parallelization also
/// keeps them from running beside the parallel tests, which keep the runner's value;
/// <see cref="TokenExchangeVariableScopeTests"/> checks the flag.
/// </summary>
[CollectionDefinition(nameof(TokenExchangeVariableCollection), DisableParallelization = true)]
public sealed class TokenExchangeVariableCollection;
