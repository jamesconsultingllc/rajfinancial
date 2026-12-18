// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.Core.Tests.Services.Settings;

using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Client.App.Services.Settings;

/// <summary>
/// Unit tests for <see cref="JsonDesktopSettingsStore"/>: first-run defaults,
/// round-tripping through disk, and falling back when the file is unreadable.
/// </summary>
public sealed class JsonDesktopSettingsStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "rajfin-settings-tests", Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(directory, "desktop-settings.json");

    private JsonDesktopSettingsStore CreateStore()
        => new(FilePath, NullLogger<JsonDesktopSettingsStore>.Instance);

    [Fact]
    public void Current_IsDarkDefault_WhenNoFileExists()
    {
        var store = CreateStore();

        store.Current.Should().Be(DesktopSettings.Default);
        store.Current.Theme.Should().Be(DesktopSettings.DarkTheme);
    }

    [Fact]
    public void Update_PersistsAcrossStoreInstances()
    {
        CreateStore().Update(s => s with
        {
            Theme = DesktopSettings.LightTheme,
            IsSidebarCollapsed = true,
            IsMaximized = true,
            WindowBounds = new WindowBounds(10, 20, 1100, 700),
            IsAskPanelOpen = true,
            AskPanelDock = DesktopSettings.DockBottom,
            AskPanelHeight = 280,
        });

        var reloaded = CreateStore().Current;

        reloaded.Theme.Should().Be(DesktopSettings.LightTheme);
        reloaded.IsSidebarCollapsed.Should().BeTrue();
        reloaded.IsMaximized.Should().BeTrue();
        reloaded.WindowBounds.Should().Be(new WindowBounds(10, 20, 1100, 700));
        reloaded.IsAskPanelOpen.Should().BeTrue();
        reloaded.AskPanelDock.Should().Be(DesktopSettings.DockBottom);
        reloaded.AskPanelHeight.Should().Be(280);
    }

    [Fact]
    public void Current_FallsBackToDefaults_WhenFileIsCorrupt()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(FilePath, "{ not json");

        CreateStore().Current.Should().Be(DesktopSettings.Default);
    }

    [Fact]
    public void Update_LeavesNoTempFileBehind()
    {
        CreateStore().Update(s => s with { IsSidebarCollapsed = true });

        File.Exists(FilePath).Should().BeTrue();
        File.Exists(FilePath + ".tmp").Should().BeFalse();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
