using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RajFinancial.Client.Core.Services.Api;
using RajFinancial.Client.Core.Services.Auth;

namespace RajFinancial.Client.App.ViewModels;

/// <summary>
/// View-model for <c>MainWindow</c>. Phase 1a: surfaces sign-in / sign-out and binds
/// the signed-in user's display name from <see cref="IEntraAuthService"/>.
/// </summary>
/// <remarks>
/// <para>
/// Uses <c>CommunityToolkit.Mvvm</c> source generators (<c>ObservableProperty</c>,
/// <c>RelayCommand</c>) — view-model lives in <c>Client.App</c> because it touches
/// view concerns; the headless auth abstraction (<see cref="IEntraAuthService"/>)
/// keeps <c>Client.Core</c> UI-free.
/// </para>
/// <para>
/// Phase 1b will introduce a navigation shell and dedicated route VMs; this class
/// becomes the shell host, not the home content.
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

    /// <summary>BCP-47 locale (e.g. <c>en-US</c>) from the user profile.</summary>
    [ObservableProperty]
    private string locale = string.Empty;

    /// <summary>IANA timezone (e.g. <c>America/New_York</c>) from the user profile.</summary>
    [ObservableProperty]
    private string timezone = string.Empty;

    /// <summary>ISO-4217 currency code (e.g. <c>USD</c>) from the user profile.</summary>
    [ObservableProperty]
    private string currency = string.Empty;

    /// <summary>UTC timestamp at which the user profile was created.</summary>
    [ObservableProperty]
    private DateTime? memberSince;

    /// <summary>True once <c>/api/auth/me</c> has been loaded for the current session.</summary>
    [ObservableProperty]
    private bool isProfileLoaded;

    /// <summary>Creates the view-model and subscribes to auth state changes.</summary>
    public MainWindowViewModel(
        IEntraAuthService authService,
        IApiClient apiClient,
        ILogger<MainWindowViewModel> logger)
    {
        this.authService = authService;
        this.apiClient = apiClient;
        this.logger = logger;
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
            Locale = profile.Locale;
            Timezone = profile.Timezone;
            Currency = profile.Currency;
            MemberSince = profile.CreatedAt;
            IsProfileLoaded = true;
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
        StatusMessage = state.IsAuthenticated
            ? $"Hello, {state.DisplayName}"
            : "Not signed in";
        if (!state.IsAuthenticated)
        {
            // Drop cached profile data on sign-out so the next sign-in doesn't
            // briefly display the previous user's settings.
            Locale = string.Empty;
            Timezone = string.Empty;
            Currency = string.Empty;
            MemberSince = null;
            IsProfileLoaded = false;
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
