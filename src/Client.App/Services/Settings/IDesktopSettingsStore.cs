// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.Services.Settings;

/// <summary>
/// Loads and saves <see cref="DesktopSettings"/>. Reads are served from memory;
/// every <see cref="Update"/> writes through to disk.
/// </summary>
public interface IDesktopSettingsStore
{
    /// <summary>The current settings (loaded from disk on first access).</summary>
    DesktopSettings Current { get; }

    /// <summary>Applies <paramref name="change"/> to <see cref="Current"/> and saves the result.</summary>
    void Update(Func<DesktopSettings, DesktopSettings> change);
}
