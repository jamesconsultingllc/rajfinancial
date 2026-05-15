using Microsoft.Extensions.Logging;

namespace RajFinancial.Client.App;

/// <summary>Source-generated logging methods for <see cref="MainWindow"/>.</summary>
public partial class MainWindow
{
    [LoggerMessage(EventId = 40200, Level = LogLevel.Error,
        Message = "MainWindow initialization failed")]
    private static partial void LogInitializationFailed(ILogger logger, Exception ex);
}
