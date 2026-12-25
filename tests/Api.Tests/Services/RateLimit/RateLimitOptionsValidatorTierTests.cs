using AwesomeAssertions;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Tests.Services.RateLimit;

/// <summary>
///     Tier-specific validation rules for <see cref="RateLimitOptionsValidator" />:
///     Premium is required (most-permissive fallback); per-tier numeric values
///     must be sane; <c>Enabled=false</c> bypasses every check including tier
///     shape.
/// </summary>
public sealed class RateLimitOptionsValidatorTierTests
{
    private static RateLimitOptions BaseOptions(IDictionary<SubscriptionTier, AiPolicyOptions>? tiers = null) => new()
    {
        Enabled = true,
        StorageConnectionName = "AzureWebJobsStorage",
        TableName = "RateLimitCounters",
        RetryAttempts = 5,
        JitterMaxMs = 50,
        CleanupRetention = TimeSpan.FromDays(7),
        AiTierPolicies = tiers ?? new Dictionary<SubscriptionTier, AiPolicyOptions>
        {
            [SubscriptionTier.Premium] = new()
            {
                RequestsPerMinute = 60,
                RequestsPerHour = 1000,
                FailureMode = RateLimitFailureMode.FailClosed,
            },
        },
    };

    [Fact]
    public void Missing_Premium_entry_fails()
    {
        var validator = new RateLimitOptionsValidator();
        var options = BaseOptions(new Dictionary<SubscriptionTier, AiPolicyOptions>
        {
            [SubscriptionTier.Free] = new()
            {
                RequestsPerMinute = 20,
                RequestsPerHour = 200,
                FailureMode = RateLimitFailureMode.FailClosed,
            },
        });

        var result = validator.Validate(null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("Premium", StringComparison.Ordinal));
    }

    [Fact]
    public void Premium_present_Free_missing_passes()
    {
        var validator = new RateLimitOptionsValidator();
        var options = BaseOptions(); // only Premium

        var result = validator.Validate(null, options);

        result.Succeeded.Should().BeTrue("Free is optional — only Premium is required as the most-permissive fallback");
    }

    [Fact]
    public void Negative_or_zero_RequestsPerMinute_in_any_tier_fails()
    {
        var validator = new RateLimitOptionsValidator();
        var options = BaseOptions(new Dictionary<SubscriptionTier, AiPolicyOptions>
        {
            [SubscriptionTier.Premium] = new()
            {
                RequestsPerMinute = 60,
                RequestsPerHour = 1000,
                FailureMode = RateLimitFailureMode.FailClosed,
            },
            [SubscriptionTier.Free] = new()
            {
                RequestsPerMinute = 0,
                RequestsPerHour = 200,
                FailureMode = RateLimitFailureMode.FailClosed,
            },
        });

        var result = validator.Validate(null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("Free", StringComparison.Ordinal) && f.Contains("RequestsPerMinute", StringComparison.Ordinal));
    }

    [Fact]
    public void Disabled_bypasses_tier_validation_entirely()
    {
        var validator = new RateLimitOptionsValidator();
        var options = BaseOptions(new Dictionary<SubscriptionTier, AiPolicyOptions>()); // empty, would otherwise fail
        options.Enabled = false;

        var result = validator.Validate(null, options);

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Undefined_SubscriptionTier_enum_key_fails()
    {
        var validator = new RateLimitOptionsValidator();
        var options = BaseOptions(new Dictionary<SubscriptionTier, AiPolicyOptions>
        {
            [SubscriptionTier.Premium] = new()
            {
                RequestsPerMinute = 60,
                RequestsPerHour = 1000,
                FailureMode = RateLimitFailureMode.FailClosed,
            },
            // An out-of-range cast — config must reject it rather than silently
            // accept a tier that bypasses the closed Free/Premium taxonomy.
            [(SubscriptionTier)99] = new()
            {
                RequestsPerMinute = 5,
                RequestsPerHour = 50,
                FailureMode = RateLimitFailureMode.FailClosed,
            },
        });

        var result = validator.Validate(null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("undefined SubscriptionTier", StringComparison.Ordinal));
    }
}
