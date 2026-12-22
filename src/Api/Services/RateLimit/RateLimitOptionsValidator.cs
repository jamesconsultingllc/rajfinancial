using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using RajFinancial.Shared.Contracts.Storage;
using RajFinancial.Shared.Entities.Users;

namespace RajFinancial.Api.Services.RateLimit;

/// <summary>Shape-validation for <see cref="RateLimitOptions" />. Fails host boot on misconfiguration.</summary>
internal sealed partial class RateLimitOptionsValidator : IValidateOptions<RateLimitOptions>
{
    // Azure Table naming rules: 3-63 characters, must start with a letter,
    // and contain only letters/digits. See:
    // https://learn.microsoft.com/rest/api/storageservices/understanding-the-table-service-data-model#table-names
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{2,62}$")]
    private static partial Regex AzureTableNameRegex();

    public ValidateOptionsResult Validate(string? name, RateLimitOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Disabled is a valid configuration; skip remaining checks so a clean
        // "RateLimit:Enabled=false" toggles off all enforcement without forcing
        // operators to also supply valid AiTierPolicies values.
        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();
        ValidateConnection(options, failures);
        ValidateRetryAndCleanup(options, failures);
        ValidateAiTierPolicies(options, failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateConnection(RateLimitOptions options, List<string> failures)
    {
        // The connection name is only read on the connection-string path; the keyless path
        // ignores it (and its AzureWebJobsStorage default), so it may be blank there.
        if (options.StorageAuthentication == TableStorageAuthentication.ConnectionString
            && string.IsNullOrWhiteSpace(options.StorageConnectionName))
            failures.Add($"{RateLimitOptions.SectionName}:StorageConnectionName is required when Enabled=true.");

        if (string.IsNullOrWhiteSpace(options.TableName))
            failures.Add($"{RateLimitOptions.SectionName}:TableName is required when Enabled=true.");
        else if (!AzureTableNameRegex().IsMatch(options.TableName))
            failures.Add(
                $"{RateLimitOptions.SectionName}:TableName must be 3-63 characters, " +
                "start with a letter, and contain only letters and digits (Azure table naming rules).");
    }

    private static void ValidateRetryAndCleanup(RateLimitOptions options, List<string> failures)
    {
        if (options.RetryAttempts < 1)
            failures.Add($"{RateLimitOptions.SectionName}:RetryAttempts must be >= 1.");
        if (options.RetryAttempts > 10)
            failures.Add($"{RateLimitOptions.SectionName}:RetryAttempts must be <= 10 (bounded retry budget).");

        if (options.JitterMaxMs < 0)
            failures.Add($"{RateLimitOptions.SectionName}:JitterMaxMs must be >= 0.");
        // Upper bound prevents overflow in DelayJitterAsync (which calls Random.Next(0, maxMs + 1))
        // and rejects unreasonable backoff delays. 60s is well above any sane retry-jitter budget.
        if (options.JitterMaxMs > 60_000)
            failures.Add($"{RateLimitOptions.SectionName}:JitterMaxMs must be <= 60000 (60s upper bound).");

        if (options.CleanupRetention <= TimeSpan.Zero)
            failures.Add($"{RateLimitOptions.SectionName}:CleanupRetention must be > 0.");
    }

    private static void ValidateAiTierPolicies(RateLimitOptions options, List<string> failures)
    {
        if (options.AiTierPolicies is null || options.AiTierPolicies.Count == 0)
        {
            failures.Add($"{RateLimitOptions.SectionName}:AiTierPolicies is required when Enabled=true.");
            return;
        }

        // Premium MUST be present — it's the most-permissive fallback when a caller's
        // SubscriptionTier is missing/unknown and the configured key is absent.
        if (!options.AiTierPolicies.TryGetValue(SubscriptionTier.Premium, out _))
        {
            failures.Add(
                $"{RateLimitOptions.SectionName}:AiTierPolicies must contain a '{SubscriptionTier.Premium}' entry " +
                "(required as the most-permissive fallback).");
        }

        foreach (var (tier, policy) in options.AiTierPolicies)
        {
            // Reject undefined enum keys ((SubscriptionTier)99 etc.) so config can't
            // smuggle in tiers that bypass the closed taxonomy.
            if (!Enum.IsDefined(tier))
            {
                failures.Add(
                    $"{RateLimitOptions.SectionName}:AiTierPolicies contains undefined SubscriptionTier value '{(int)tier}'. " +
                    "Only declared enum values are allowed.");
                continue;
            }

            if (policy is null)
            {
                failures.Add($"{RateLimitOptions.SectionName}:AiTierPolicies:{tier} entry must not be null.");
                continue;
            }

            if (policy.RequestsPerMinute <= 0)
                failures.Add($"{RateLimitOptions.SectionName}:AiTierPolicies:{tier}:RequestsPerMinute must be > 0.");
            if (policy.RequestsPerHour <= 0)
                failures.Add($"{RateLimitOptions.SectionName}:AiTierPolicies:{tier}:RequestsPerHour must be > 0.");
            if (policy.RequestsPerHour < policy.RequestsPerMinute)
                failures.Add(
                    $"{RateLimitOptions.SectionName}:AiTierPolicies:{tier}:RequestsPerHour must be >= RequestsPerMinute.");
        }
    }
}
