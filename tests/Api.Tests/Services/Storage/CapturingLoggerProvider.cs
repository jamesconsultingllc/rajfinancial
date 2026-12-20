using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Records every formatted log message and logged exception (including inner exceptions via
/// <see cref="Exception.ToString"/>) so privacy tests can assert that inert markers never
/// reach diagnostics.
/// </summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<string> entries = new();

    public IReadOnlyCollection<string> Entries => entries;

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(ConcurrentQueue<string> entries) : ILogger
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
            if (exception is not null)
                entries.Enqueue(exception.ToString());
        }
    }
}
