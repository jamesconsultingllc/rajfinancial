using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Records every formatted log message and logged exception for the AC8 privacy checks in
/// <see cref="SanitizedTokenFailure"/> and <see cref="WorkloadIdentityRefusal"/>, the only places their contents
/// are asserted: an exception, bounded to those checks, to the tests/Api.Tests rule that unit tests don't assert
/// log content. The coordinator approved this bounded exception for both checks (AB#674 AC8): only marker absence and
/// the sanitized or refusal exception's shape are asserted, never a level, template, event id, field or other text.
/// <see cref="Entries"/> holds the messages plus each exception's <see cref="Exception.ToString"/>, inner
/// exceptions included, for the inert-marker leak check; <see cref="Exceptions"/> holds the logged exceptions
/// for the structural shape check.
/// </summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<string> entries = new();
    private readonly ConcurrentQueue<Exception> exceptions = new();

    public IReadOnlyCollection<string> Entries => entries;

    public IReadOnlyCollection<Exception> Exceptions => exceptions;

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(entries, exceptions);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(ConcurrentQueue<string> entries, ConcurrentQueue<Exception> exceptions) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            entries.Enqueue(formatter(state, exception));
            if (exception is null)
                return;

            entries.Enqueue(exception.ToString());
            exceptions.Enqueue(exception);
        }
    }
}
