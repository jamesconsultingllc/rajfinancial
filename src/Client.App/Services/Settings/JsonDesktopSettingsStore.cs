// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.Services.Settings;

using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RajFinancial.Client.Core.Configuration;

/// <summary>
/// Stores <see cref="DesktopSettings"/> as JSON at
/// <c>%LOCALAPPDATA%/RajFinancial/desktop-settings.json</c> (the same folder as
/// the MSAL token cache). A missing or unreadable file falls back to
/// <see cref="DesktopSettings.Default"/>; a failed save is logged and ignored,
/// because losing a preference must never take the app down.
/// </summary>
public sealed partial class JsonDesktopSettingsStore : IDesktopSettingsStore
{
    private const string FileName = "desktop-settings.json";

    private readonly string filePath;
    private readonly ILogger<JsonDesktopSettingsStore> logger;
    private readonly Lock gate = new();
    private DesktopSettings? current;

    /// <summary>Creates a store under the default per-user app-data folder.</summary>
    public JsonDesktopSettingsStore(ILogger<JsonDesktopSettingsStore> logger)
        : this(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                EntraConstants.TokenCacheDirectory,
                FileName),
            logger)
    {
    }

    /// <summary>Creates a store at an explicit path (for tests).</summary>
    public JsonDesktopSettingsStore(string filePath, ILogger<JsonDesktopSettingsStore> logger)
    {
        this.filePath = filePath;
        this.logger = logger;
    }

    /// <inheritdoc />
    public DesktopSettings Current
    {
        get
        {
            lock (gate)
            {
                return current ??= Load();
            }
        }
    }

    /// <inheritdoc />
    public void Update(Func<DesktopSettings, DesktopSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (gate)
        {
            current = change(current ?? Load());
            Save(current);
        }
    }

    private DesktopSettings Load()
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return DesktopSettings.Default;
            }

            using var stream = File.OpenRead(filePath);
            return JsonSerializer.Deserialize(stream, DesktopSettingsJsonContext.Default.DesktopSettings)
                ?? DesktopSettings.Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LogLoadFailed(filePath, ex);
            return DesktopSettings.Default;
        }
    }

    private void Save(DesktopSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var tempPath = filePath + ".tmp";
            using (var stream = File.Create(tempPath))
            {
                JsonSerializer.Serialize(stream, settings, DesktopSettingsJsonContext.Default.DesktopSettings);
            }

            File.Move(tempPath, filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(filePath, ex);
        }
    }

    [LoggerMessage(EventId = 40400, Level = LogLevel.Warning,
        Message = "Desktop settings could not be read from {Path}; using defaults")]
    private partial void LogLoadFailed(string path, Exception exception);

    [LoggerMessage(EventId = 40401, Level = LogLevel.Warning,
        Message = "Desktop settings could not be saved to {Path}")]
    private partial void LogSaveFailed(string path, Exception exception);
}

/// <summary>Source-generated (trim/AOT-safe) JSON metadata for <see cref="DesktopSettings"/>.</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(DesktopSettings))]
internal sealed partial class DesktopSettingsJsonContext : JsonSerializerContext;
