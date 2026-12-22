using Azure.Identity;

namespace RajFinancial.Architecture.Tests.Fixtures.TableStorageSelection;

/// <summary>
/// Read as IL by <c>TableStorageCredentialInvariantsTests</c> to prove that type selection by
/// namespace also covers nested types. Never executed.
/// </summary>
internal static class RegistrationWithNestedHelper
{
    // A forbidden credential hidden in a nested helper of a selected top-level type.
    internal static class Helper
    {
        internal static object CreateCredential() => new DefaultAzureCredential();
    }
}
