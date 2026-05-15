// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;

/// <summary>
/// View-model for the Profile tab. Phase 1b: receives the <c>/api/auth/me</c>
/// response from the shell and exposes it as bindable properties for the
/// read-only profile display. Phase 1c+ will add an editable form with
/// FluentValidation.
/// </summary>
/// <remarks>
/// This VM does NOT call <see cref="Services.Api.IApiClient"/> itself — the
/// shell loads the profile once on sign-in and pushes it here. Keeping
/// network I/O in one place avoids duplicate <c>/auth/me</c> calls when the
/// user tabs between Dashboard and Profile.
/// </remarks>
public sealed partial class ProfileViewModel : ObservableObject
{
    /// <summary>BCP-47 locale (e.g. <c>en-US</c>).</summary>
    [ObservableProperty]
    private string locale = string.Empty;

    /// <summary>IANA timezone (e.g. <c>America/New_York</c>).</summary>
    [ObservableProperty]
    private string timezone = string.Empty;

    /// <summary>ISO-4217 currency code (e.g. <c>USD</c>).</summary>
    [ObservableProperty]
    private string currency = string.Empty;

    /// <summary>UTC timestamp at which the user profile was created.</summary>
    [ObservableProperty]
    private DateTime? memberSince;

    /// <summary>True once <c>/api/auth/me</c> has been loaded for the current session.</summary>
    [ObservableProperty]
    private bool isLoaded;

    /// <summary>Clears all profile fields, e.g. on sign-out.</summary>
    public void Clear()
    {
        Locale = string.Empty;
        Timezone = string.Empty;
        Currency = string.Empty;
        MemberSince = null;
        IsLoaded = false;
    }
}
