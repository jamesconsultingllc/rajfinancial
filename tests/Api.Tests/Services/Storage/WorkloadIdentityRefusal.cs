using Azure;
using AwesomeAssertions;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Structural shape of the credential's refusal while the workload-identity token-file variable is set
/// (AB#674 D2): status 401, its own error code, the fixed message that names the variable, no inner
/// exception, and no echo of the variable's value.
/// </summary>
internal static class WorkloadIdentityRefusal
{
    public static bool Matches(Exception? exception) =>
        exception is RequestFailedException
        {
            Status: SanitizedTokenFailure.UnauthorizedStatus,
            ErrorCode: TableStoreFailures.WorkloadIdentityRefusedErrorCode,
            Message: TableStoreFailures.WorkloadIdentityRefusedMessage,
            InnerException: null,
        };

    /// <summary>
    /// Asserts that a store logged the refusal: at least one exception was logged, every logged exception
    /// has the refusal's shape, and no captured entry contains the variable's synthetic value
    /// (<see cref="KeylessCredentialInputs.TokenFilePath"/>, which carries the inert marker). The same
    /// bounded AC8 privacy check as <see cref="SanitizedTokenFailure.AssertOnlySanitizedFailuresLogged(CapturingLoggerProvider)"/>,
    /// applied to the refusal, and coordinator-approved for exactly these callers: the two late-appearance tests of
    /// <c>TableStorageTokenExchangeTests</c> and the shared refusal step of <c>KeylessTableStorageSteps</c>. No level,
    /// template, EventId, structured field or other log text is asserted.
    /// </summary>
    public static void AssertOnlyRefusalsLogged(CapturingLoggerProvider logs)
    {
        ArgumentNullException.ThrowIfNull(logs);
        logs.Exceptions.Should().NotBeEmpty().And.OnlyContain(exception => Matches(exception),
            "a store must log only the refusal, so the operator sees why it failed");
        logs.Entries.Should().NotContain(entry => entry.Contains(SyntheticTokenCredential.InertMarker));
    }

    public static void AssertShape(RequestFailedException thrown)
    {
        ArgumentNullException.ThrowIfNull(thrown);
        thrown.Status.Should().Be(SanitizedTokenFailure.UnauthorizedStatus);
        thrown.ErrorCode.Should().Be(TableStoreFailures.WorkloadIdentityRefusedErrorCode);
        thrown.Message.Should().Be(TableStoreFailures.WorkloadIdentityRefusedMessage);
        thrown.InnerException.Should().BeNull("the refusal carries no original exception");
        thrown.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
    }
}
