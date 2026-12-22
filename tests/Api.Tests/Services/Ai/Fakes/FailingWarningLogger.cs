using Microsoft.Extensions.Logging;

namespace RajFinancial.Api.Tests.Services.Ai.Fakes;

internal sealed class FailingWarningLogger<T>(Exception failure) : ILogger<T>
{
    public int WriteAttempts { get; private set; }

    public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        WriteAttempts++;
        throw failure;
    }
}
