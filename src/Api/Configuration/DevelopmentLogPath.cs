using System.Globalization;
using Microsoft.Extensions.Hosting;

namespace RajFinancial.Api.Configuration;

/// <summary>Locates local logs outside the Functions host's watched worker output.</summary>
internal static class DevelopmentLogPath
{
    private const string SOURCE_DIRECTORY = "src";
    private const string SOLUTION = "RajFinancial.sln";
    private const string LOG_DIRECTORY = "logs";

    /// <summary>Returns the absolute worktree log directory, or null outside Development.</summary>
    /// <exception cref="InvalidOperationException">The worker is not inside a source checkout.</exception>
    internal static string? ResolveDirectory(IHostEnvironment environment, Func<string, bool> fileExists)
    {
        if (!environment.IsDevelopment())
            return null;

        for (var dir = new DirectoryInfo(environment.ContentRootPath); dir != null; dir = dir.Parent)
        {
            if (fileExists(Path.Combine(dir.FullName, SOURCE_DIRECTORY, SOLUTION)))
                return Path.Combine(dir.FullName, LOG_DIRECTORY);
        }

        throw new InvalidOperationException($"Development file logging requires a checkout containing {SOLUTION}.");
    }

    /// <summary>Names the log for the local date, matching NReco's default local timestamps.</summary>
    internal static string ForDate(string directory, DateTime date) =>
        Path.Combine(directory, string.Format(CultureInfo.InvariantCulture, ObservabilityConstants.FileLogNameFormat, date));
}
