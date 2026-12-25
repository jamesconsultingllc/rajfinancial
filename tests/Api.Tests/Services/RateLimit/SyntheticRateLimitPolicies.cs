using RajFinancial.Api.Services.RateLimit;

namespace RajFinancial.Api.Tests.Services.RateLimit;

/// <summary>
/// Synthetic rate-limit settings shared by the rate-limit store tests: a small AI tool-calling policy in
/// either failure mode, and store options that make one attempt with no jitter delay.
/// </summary>
internal static class SyntheticRateLimitPolicies
{
    /// <summary>A <see cref="RateLimitOptions.RetryAttempts"/> value of one: the store tries once.</summary>
    public const int SingleAttempt = 1;

    /// <summary>A <see cref="RateLimitOptions.JitterMaxMs"/> value of zero: no delay between attempts.</summary>
    public const int NoJitterMs = 0;

    public static RateLimitPolicy FailClosed { get; } = For(RateLimitFailureMode.FailClosed);

    public static RateLimitPolicy FailOpen { get; } = For(RateLimitFailureMode.FailOpen);

    public static RateLimitPolicy For(RateLimitFailureMode failureMode) =>
        new(RateLimitPolicyKind.AiToolCalling, RequestsPerMinute: 10, RequestsPerHour: 100, failureMode);
}
