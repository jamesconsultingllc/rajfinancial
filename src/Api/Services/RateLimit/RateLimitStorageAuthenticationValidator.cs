using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Services.RateLimit;

/// <summary>
///     Validates <see cref="RateLimitOptions.StorageAuthentication" /> and
///     <see cref="RateLimitOptions.StorageTableServiceUri" /> (AB#674). Separate from
///     <see cref="RateLimitOptionsValidator" /> because these rules depend on the host
///     environment. Runs even when <see cref="RateLimitOptions.Enabled" /> is <c>false</c>,
///     because the store (and its client) is still constructed for the cleanup timer.
/// </summary>
internal sealed class RateLimitStorageAuthenticationValidator(IHostEnvironment environment)
    : IValidateOptions<RateLimitOptions>
{
    /// <summary>Configuration key of <see cref="RateLimitOptions.StorageAuthentication" />.</summary>
    internal const string StorageAuthenticationKey =
        RateLimitOptions.SectionName + ":" + nameof(RateLimitOptions.StorageAuthentication);

    /// <summary>Configuration key of <see cref="RateLimitOptions.StorageTableServiceUri" />.</summary>
    internal const string StorageTableServiceUriKey =
        RateLimitOptions.SectionName + ":" + nameof(RateLimitOptions.StorageTableServiceUri);

    private readonly TableStorageTokenExchangeStartupCheck tokenExchange = new();

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, RateLimitOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        TableStorageAuthenticationRules.Validate(
            options.StorageAuthentication,
            options.StorageTableServiceUri,
            StorageAuthenticationKey,
            StorageTableServiceUriKey,
            environment,
            tokenExchange,
            failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
