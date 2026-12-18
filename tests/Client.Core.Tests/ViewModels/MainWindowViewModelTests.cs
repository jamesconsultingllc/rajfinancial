// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.Core.Tests.ViewModels;

using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RajFinancial.Client.App.Services.Settings;
using RajFinancial.Client.App.Services.Theme;
using RajFinancial.Client.App.ViewModels;
using RajFinancial.Client.Core.Services.Api;
using RajFinancial.Client.Core.Services.Auth;

/// <summary>
/// Unit tests for the desktop shell behaviour on <see cref="MainWindowViewModel"/>:
/// shortcut navigation, the remembered sidebar state, theme toggling and the
/// avatar initials.
/// </summary>
public class MainWindowViewModelTests
{
    private readonly IEntraAuthService auth = Substitute.For<IEntraAuthService>();
    private readonly IThemeService theme = Substitute.For<IThemeService>();
    private readonly IDesktopSettingsStore settings = Substitute.For<IDesktopSettingsStore>();
    private DesktopSettings saved = DesktopSettings.Default;

    public MainWindowViewModelTests()
    {
        auth.Current.Returns(AuthState.SignedOut);
        settings.Current.Returns(_ => saved);
        settings.When(s => s.Update(Arg.Any<Func<DesktopSettings, DesktopSettings>>()))
            .Do(call => saved = call.Arg<Func<DesktopSettings, DesktopSettings>>()(saved));
    }

    private MainWindowViewModel CreateVm() => new(
        auth,
        Substitute.For<IApiClient>(),
        new DashboardViewModel(),
        new ProfileViewModel(),
        new SettingsViewModel(),
        new AiAskViewModel(Substitute.For<IApiClient>(), NullLogger<AiAskViewModel>.Instance),
        theme,
        settings,
        NullLogger<MainWindowViewModel>.Instance);

    [Theory]
    [InlineData("0", "Dashboard")]
    [InlineData("1", "Profile")]
    [InlineData("2", "Settings")]
    public void NavigateTo_SelectsItemAtIndex(string index, string expectedLabel)
    {
        var vm = CreateVm();

        vm.NavigateToCommand.Execute(index);

        vm.SelectedItem!.Label.Should().Be(expectedLabel);
    }

    [Theory]
    [InlineData("3")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData(null)]
    public void NavigateTo_IgnoresInvalidIndex(string? index)
    {
        var vm = CreateVm();
        vm.NavigateToCommand.Execute("1");

        vm.NavigateToCommand.Execute(index);

        vm.SelectedItem!.Label.Should().Be("Profile");
    }

    [Fact]
    public void NavigationItems_ExposeShortcutsInTooltips()
    {
        var vm = CreateVm();

        vm.NavigationItems.Select(i => i.ToolTip).Should().Equal(
            "Dashboard (Ctrl+1)", "Profile (Ctrl+2)", "Settings (Ctrl+3)");
    }

    [Fact]
    public void AskPanel_IsClosedAndDockedRight_ByDefault()
    {
        var vm = CreateVm();

        vm.IsAskPanelOpen.Should().BeFalse();
        vm.IsAskDockedRight.Should().BeTrue();
        vm.IsAskDockedBottom.Should().BeFalse();
    }

    [Fact]
    public void AskPanel_StartsFromSavedSettings()
    {
        saved = saved with { IsAskPanelOpen = true, AskPanelDock = DesktopSettings.DockBottom };

        var vm = CreateVm();

        vm.IsAskPanelOpen.Should().BeTrue();
        vm.IsAskDockedBottom.Should().BeTrue();
    }

    [Fact]
    public void AskPanel_FallsBackToRight_WhenSavedDockIsUnknown()
    {
        saved = saved with { AskPanelDock = "Left" };

        CreateVm().IsAskDockedRight.Should().BeTrue();
    }

    [Fact]
    public void ToggleAskPanel_OpensClosesAndPersists()
    {
        var vm = CreateVm();

        vm.ToggleAskPanelCommand.Execute(null);
        vm.IsAskPanelOpen.Should().BeTrue();
        saved.IsAskPanelOpen.Should().BeTrue();
        vm.AskPanelToolTip.Should().Be("Close Ask (Ctrl+K)");

        vm.ToggleAskPanelCommand.Execute(null);
        vm.IsAskPanelOpen.Should().BeFalse();
        saved.IsAskPanelOpen.Should().BeFalse();
    }

    [Fact]
    public void DockAskPanel_MovesOpensAndPersists()
    {
        var vm = CreateVm();

        vm.DockAskPanelCommand.Execute(DesktopSettings.DockBottom);

        vm.IsAskDockedBottom.Should().BeTrue();
        vm.IsAskPanelOpen.Should().BeTrue();
        saved.AskPanelDock.Should().Be(DesktopSettings.DockBottom);
    }

    [Theory]
    [InlineData("Left")]
    [InlineData("")]
    [InlineData(null)]
    public void DockAskPanel_IgnoresUnknownSide(string? dock)
    {
        var vm = CreateVm();

        vm.DockAskPanelCommand.Execute(dock);

        vm.IsAskDockedRight.Should().BeTrue();
        vm.IsAskPanelOpen.Should().BeFalse();
    }

    [Fact]
    public void IsSidebarCollapsed_StartsFromSavedSetting()
    {
        saved = saved with { IsSidebarCollapsed = true };

        CreateVm().IsSidebarCollapsed.Should().BeTrue();
    }

    [Fact]
    public void ToggleSidebar_FlipsAndPersists()
    {
        var vm = CreateVm();

        vm.ToggleSidebarCommand.Execute(null);

        vm.IsSidebarCollapsed.Should().BeTrue();
        saved.IsSidebarCollapsed.Should().BeTrue();
    }

    [Fact]
    public void ToggleTheme_DelegatesToThemeService()
    {
        var vm = CreateVm();

        vm.ToggleThemeCommand.Execute(null);

        theme.Received(1).Toggle();
    }

    [Theory]
    [InlineData("", "U")]
    [InlineData("Ada", "A")]
    [InlineData("ada lovelace", "AL")]
    [InlineData("Mary Ann Evans", "ME")]
    public void Initials_DeriveFromDisplayName(string name, string expected)
    {
        var vm = CreateVm();

        vm.DisplayName = name;

        vm.Initials.Should().Be(expected);
    }
}
