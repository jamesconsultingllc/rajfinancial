namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// The Premium AI-tier policy that rate-limit options validation requires while rate limiting is enabled,
/// so tests that build the real registrations reach the storage settings under test.
/// </summary>
internal static class RequiredRateLimitSettings
{
    public const string PremiumRequestsPerMinute = "60";
    public const string PremiumRequestsPerHour = "1000";

    public static IReadOnlyDictionary<string, string?> PremiumAiTierPolicy { get; } = new Dictionary<string, string?>
    {
        [StorageConfigurationKeys.RateLimitPremiumRequestsPerMinute] = PremiumRequestsPerMinute,
        [StorageConfigurationKeys.RateLimitPremiumRequestsPerHour] = PremiumRequestsPerHour,
    };
}
