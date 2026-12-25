using Azure;
using FluentAssertions;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Structural shape of the single sanitized identity failure that <see cref="TableStorageCredential"/>
/// throws (type, status, error code, fixed message and no inner exception), so tests can recognise it in
/// logged exceptions without matching rendered log text.
/// </summary>
internal static class SanitizedTokenFailure
{
    public const int UnauthorizedStatus = 401;

    public static bool Matches(Exception? exception) =>
        exception is RequestFailedException
        {
            Status: UnauthorizedStatus,
            ErrorCode: TableStorageCredential.TokenUnavailableErrorCode,
            Message: TableStorageCredential.TokenUnavailableMessage,
            InnerException: null,
        };

    /// <summary>
    /// Asserts that at least one exception was logged and every logged exception has the sanitized shape,
    /// and that no captured entry (rendered message or logged exception text) contains the inert marker.
    /// These two checks are the whole coordinator-approved exception to the tests/Api.Tests rule against
    /// asserting log content (AB#674 AC8); no other log assertion belongs here.
    /// </summary>
    public static void AssertOnlySanitizedFailuresLogged(CapturingLoggerProvider logs)
    {
        ArgumentNullException.ThrowIfNull(logs);
        AssertOnlySanitizedFailuresLogged(logs.Entries, logs.Exceptions);
    }

    /// <inheritdoc cref="AssertOnlySanitizedFailuresLogged(CapturingLoggerProvider)"/>
    public static void AssertOnlySanitizedFailuresLogged(IReadOnlyCollection<string> entries, IReadOnlyCollection<Exception> exceptions)
    {
        exceptions.Should().NotBeEmpty().And.OnlyContain(exception => Matches(exception),
            "every exception the store logs must have the sanitized shape");
        entries.Should().NotContain(entry => entry.Contains(SyntheticTokenCredential.InertMarker));
    }
}
