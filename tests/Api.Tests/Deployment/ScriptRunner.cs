using System.Diagnostics;

namespace RajFinancial.Api.Tests.Deployment;

/// <summary>
///     Runs a PowerShell script offline. Even a mistake cannot reach a real tool or sign-in: nothing
///     is on the path, and the Azure CLI would find an empty profile.
/// </summary>
internal static class ScriptRunner
{
    public static readonly string Root = FindRoot();

    /// <param name="work">A temporary directory that holds no executables.</param>
    /// <param name="command">The PowerShell to run.</param>
    /// <param name="fake">A script of stand-ins for the tools, loaded before the command.</param>
    /// <param name="settings">Environment variables to set; a null value leaves one unset.</param>
    public static async Task<(int ExitCode, string Output)> Run(string work, string command, string? fake = null,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var start = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true };
        // Stop, so a fake that fails to load can never fall through to a real tool.
        var load = fake is null ? "" : $". '{fake}'; ";
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-Command",
                     $"$ErrorActionPreference = 'Stop'; {load}{command}"
                 })
            start.ArgumentList.Add(argument);
        foreach (var (name, value) in settings ?? new Dictionary<string, string?>())
            start.Environment[name] = value;
        start.Environment["PATH"] = work;
        start.Environment["AZURE_CONFIG_DIR"] = Directory.CreateDirectory(Path.Join(work, "azure")).FullName;
        start.Environment["NO_COLOR"] = "1";

        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            // A pipe read may ignore its token, so the wait for both reads is cancelled too.
            await Task.WhenAll(output, errors).WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The script did not finish in time.");
        }

        return (process.ExitCode, await output + await errors);
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Join(dir.FullName, "infra", "main.bicep")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found above the test output.");
    }
}
