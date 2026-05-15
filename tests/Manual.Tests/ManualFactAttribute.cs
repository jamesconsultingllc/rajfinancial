namespace RajFinancial.Manual.Tests;

/// <summary>
/// xUnit fact gated by the <c>RAJFIN_RUN_MANUAL_TESTS</c> environment variable.
/// Set to <c>1</c> to opt in. Otherwise the test is reported as Skipped.
/// </summary>
/// <remarks>
/// Manual tests hit live external dependencies (Ollama daemon, downloaded models)
/// and must never run in CI or as part of the default <c>dotnet test</c> sweep.
/// This project is intentionally NOT added to <c>src/RajFinancial.sln</c>.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ManualFactAttribute : FactAttribute
{
    private const string EnvVar = "RAJFIN_RUN_MANUAL_TESTS";

    public ManualFactAttribute()
    {
        var value = Environment.GetEnvironmentVariable(EnvVar);
        if (!string.Equals(value, "1", StringComparison.Ordinal))
        {
            Skip = $"Manual test. Set {EnvVar}=1 to run.";
        }
    }
}
