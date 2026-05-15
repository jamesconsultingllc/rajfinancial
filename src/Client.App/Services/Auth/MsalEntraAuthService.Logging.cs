using Microsoft.Extensions.Logging;

namespace RajFinancial.Client.App.Services.Auth;

/// <summary>
/// Source-generated logging for <see cref="MsalEntraAuthService"/>.
/// </summary>
/// <remarks>
/// EventId range 40000-40099 (subset of the Client.App reservation 40000-49999).
/// </remarks>
internal sealed partial class MsalEntraAuthService
{
    [LoggerMessage(EventId = 40000, Level = LogLevel.Information,
        Message = "MSAL token cache attached at {CacheDir}")]
    private partial void LogCacheAttached(string cacheDir);

    [LoggerMessage(EventId = 40001, Level = LogLevel.Debug,
        Message = "Silent token restore — no cached account")]
    private partial void LogSilentRestoreNoAccount();

    [LoggerMessage(EventId = 40002, Level = LogLevel.Information,
        Message = "Silent token restore succeeded for {Username}")]
    private partial void LogSilentRestoreOk(string username);

    [LoggerMessage(EventId = 40003, Level = LogLevel.Information,
        Message = "Silent token restore requires UI — user will see sign-in prompt")]
    private partial void LogSilentRestoreUiRequired();

    [LoggerMessage(EventId = 40004, Level = LogLevel.Warning,
        Message = "Silent token restore failed; falling back to signed-out state")]
    private partial void LogSilentRestoreFailed(Exception ex);

    [LoggerMessage(EventId = 40005, Level = LogLevel.Information,
        Message = "Interactive sign-in succeeded for {Username}")]
    private partial void LogInteractiveSignInOk(string username);

    [LoggerMessage(EventId = 40006, Level = LogLevel.Information,
        Message = "Interactive sign-in cancelled by user")]
    private partial void LogInteractiveSignInCancelled();

    [LoggerMessage(EventId = 40007, Level = LogLevel.Error,
        Message = "Interactive sign-in failed with MSAL error code {MsalErrorCode}")]
    private partial void LogInteractiveSignInFailed(Exception ex, string msalErrorCode);

    [LoggerMessage(EventId = 40008, Level = LogLevel.Information,
        Message = "Signed out; removed {AccountCount} cached account(s)")]
    private partial void LogSignedOut(int accountCount);

    [LoggerMessage(EventId = 40009, Level = LogLevel.Warning,
        Message = "MSAL token cache attachment failed at {CacheDir}; continuing without persistent cache")]
    private partial void LogCacheAttachFailed(Exception ex, string cacheDir);

    [LoggerMessage(EventId = 40010, Level = LogLevel.Debug,
        Message = "Access token acquired silently for scope {Scope}")]
    private partial void LogAccessTokenSilentOk(string scope);

    [LoggerMessage(EventId = 40011, Level = LogLevel.Information,
        Message = "Access token for scope {Scope} requires interaction; prompting user")]
    private partial void LogAccessTokenUiRequired(string scope);

    [LoggerMessage(EventId = 40012, Level = LogLevel.Information,
        Message = "Access token acquired interactively for scope {Scope}")]
    private partial void LogAccessTokenInteractiveOk(string scope);
}
