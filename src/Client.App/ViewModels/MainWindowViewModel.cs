using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RajFinancial.Client.Core.Services.Api;
using RajFinancial.Client.Core.Services.Auth;

namespace RajFinancial.Client.App.ViewModels;

/// <summary>
/// Shell view-model. Phase 1b: hosts the left-rail navigation, owns sign-in /
/// sign-out commands, and pushes the <c>/api/auth/me</c> response into the
/// route VMs (<see cref="DashboardViewModel"/>, <see cref="ProfileViewModel"/>).
/// </summary>
/// <remarks>
/// <para>
/// The shell is the single owner of authentication and API I/O — route VMs
/// only display state. This keeps the surface small for tests and avoids
/// duplicate <c>/auth/me</c> calls when the user tabs between routes.
/// </para>
/// <para>
/// The navigation rail is a flat <see cref="ObservableCollection{T}"/> of
/// <see cref="NavigationItem"/>; the SplitView content is bound to
/// <c>SelectedItem.ViewModel</c> and resolved to a view at render time by
/// the DataTemplate-based view locator declared in <c>App.axaml</c>.
/// </para>
/// </remarks>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly IEntraAuthService authService;
    private readonly IApiClient apiClient;
    private readonly ILogger<MainWindowViewModel> logger;
    private bool disposed;

    [ObservableProperty]
    private bool isAuthenticated;

    [ObservableProperty]
    private string displayName = string.Empty;

    [ObservableProperty]
    private string statusMessage = "Not signed in";

    [ObservableProperty]
    private bool isBusy;

    /// <summary>Top-to-bottom navigation rail entries.</summary>
    public ObservableCollection<NavigationItem> NavigationItems { get; }

    /// <summary>
    /// Dashboard route VM. Held as a typed field so the shell can push
    /// auth state down without searching the navigation collection.
    /// </summary>
    public DashboardViewModel Dashboard { get; }

    /// <summary>Profile route VM. Receives <c>/auth/me</c> state.</summary>
    public ProfileViewModel Profile { get; }

    /// <summary>Settings route VM. Placeholder in Phase 1b.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>Ask route VM — local AI Q&amp;A via <c>POST /api/ai/ask</c>.</summary>
    public AiAskViewModel AiAsk { get; }

    [ObservableProperty]
    private NavigationItem? selectedItem;

    /// <summary>Creates the shell view-model and subscribes to auth state changes.</summary>
    public MainWindowViewModel(
        IEntraAuthService authService,
        IApiClient apiClient,
        DashboardViewModel dashboard,
        ProfileViewModel profile,
        SettingsViewModel settings,
        AiAskViewModel aiAsk,
        ILogger<MainWindowViewModel> logger)
    {
        this.authService = authService;
        this.apiClient = apiClient;
        this.logger = logger;
        Dashboard = dashboard;
        Profile = profile;
        Settings = settings;
        AiAsk = aiAsk;

        NavigationItems =
        [
            new NavigationItem("Dashboard", Dashboard),
            new NavigationItem("Ask", AiAsk),
            new NavigationItem("Profile", Profile),
            new NavigationItem("Settings", Settings),
        ];
        SelectedItem = NavigationItems[0];

        authService.AuthStateChanged += OnAuthStateChanged;
        ApplyState(authService.Current);
    }

    /// <summary>
    /// Performs the initial silent token restore. Called from <c>MainWindow</c> after
    /// it's been shown, so the UI doesn't block on a (potentially slow) keychain unlock.
    /// If the restore yields an authenticated session, the user profile is then loaded
    /// over MemoryPack so the window populates without a manual sign-in click.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            await authService.TryRestoreAsync(cancellationToken).ConfigureAwait(true);
            if (authService.Current.IsAuthenticated)
            {
                await LoadProfileAsync(cancellationToken).ConfigureAwait(true);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadProfileAsync(CancellationToken cancellationToken)
    {
        try
        {
            var profile = await apiClient.GetMeAsync(cancellationToken).ConfigureAwait(true);
            Profile.Locale = profile.Locale;
            Profile.Timezone = profile.Timezone;
            Profile.Currency = profile.Currency;
            Profile.MemberSince = profile.CreatedAt;
            Profile.IsLoaded = true;
            LogProfileLoaded(profile.UserId);
        }
        catch (ApiClientException ex)
        {
            LogProfileLoadFailed(ex);
            StatusMessage = ex.StatusCode == System.Net.HttpStatusCode.Unauthorized
                ? "Session expired — please sign in again"
                : "Could not load profile — see logs";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogProfileLoadFailed(ex);
            StatusMessage = "Could not load profile — see logs";
        }
    }

    /// <summary>Trigger the interactive sign-in flow.</summary>
    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        StatusMessage = "Signing in…";
        try
        {
            await authService.SignInAsync(cancellationToken).ConfigureAwait(true);
            if (authService.Current.IsAuthenticated)
            {
                await LoadProfileAsync(cancellationToken).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Sign-in cancelled";
        }
        catch (Exception ex)
        {
            LogSignInFailedFromVm(ex);
            StatusMessage = "Sign-in failed — see logs";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Clear the token cache and return to the signed-out state.</summary>
    [RelayCommand(CanExecute = nameof(CanSignOut))]
    private async Task SignOutAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            await authService.SignOutAsync(cancellationToken).ConfigureAwait(true);
            // StatusMessage is intentionally NOT set here — ApplyState() (invoked
            // via the AuthStateChanged event) is the single authority for the
            // status string. Setting "Signed out" here would be immediately
            // overwritten by ApplyState's "Not signed in" and flicker.
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Sign-out cancelled";
        }
        catch (Exception ex)
        {
            LogSignOutFailedFromVm(ex);
            StatusMessage = "Sign-out failed — see logs";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanSignIn() => !IsAuthenticated && !IsBusy;
    private bool CanSignOut() => IsAuthenticated && !IsBusy;

    partial void OnIsAuthenticatedChanged(bool value) => NotifyCommandsCanExecuteChanged();
    partial void OnIsBusyChanged(bool value) => NotifyCommandsCanExecuteChanged();

    private void NotifyCommandsCanExecuteChanged()
    {
        SignInCommand.NotifyCanExecuteChanged();
        SignOutCommand.NotifyCanExecuteChanged();
    }

    private void OnAuthStateChanged(object? sender, AuthState state)
    {
        // The auth service raises this event from whatever thread completed the
        // MSAL operation (typically a thread-pool thread because internal awaits
        // use ConfigureAwait(false)). Marshal back to the Avalonia UI thread
        // before touching bindable properties to avoid cross-thread exceptions.
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyState(state);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ApplyState(state));
        }
    }

    private void ApplyState(AuthState state)
    {
        IsAuthenticated = state.IsAuthenticated;
        DisplayName = state.DisplayName;
        Dashboard.DisplayName = state.DisplayName;
        StatusMessage = state.IsAuthenticated
            ? $"Hello, {state.DisplayName}"
            : "Not signed in";
        if (!state.IsAuthenticated)
        {
            // Drop cached profile data on sign-out so the next sign-in doesn't
            // briefly display the previous user's settings.
            Profile.Clear();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed) return;
        authService.AuthStateChanged -= OnAuthStateChanged;
        disposed = true;
    }

    [LoggerMessage(EventId = 40100, Level = LogLevel.Error,
        Message = "Sign-in command failed in MainWindowViewModel")]
    private partial void LogSignInFailedFromVm(Exception ex);

    [LoggerMessage(EventId = 40101, Level = LogLevel.Error,
        Message = "Sign-out command failed in MainWindowViewModel")]
    private partial void LogSignOutFailedFromVm(Exception ex);

    [LoggerMessage(EventId = 40102, Level = LogLevel.Information,
        Message = "Loaded user profile for {UserId}")]
    private partial void LogProfileLoaded(string userId);

    [LoggerMessage(EventId = 40103, Level = LogLevel.Warning,
        Message = "Failed to load user profile from /api/auth/me")]
    private partial void LogProfileLoadFailed(Exception ex);
}
