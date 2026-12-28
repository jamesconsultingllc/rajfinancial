using RajFinancial.Api.Tests.Services.Storage;

namespace RajFinancial.Api.Tests.StepDefinitions.Storage;

/// <summary>
/// One of the two Table stores the keyless scenarios configure, named as the feature file names it, with
/// its configuration keys and the made-up endpoint the scenarios give it.
/// </summary>
internal sealed record KeylessTableStore(
    string Name,
    string AuthenticationKey,
    string TableServiceUriKey,
    string Endpoint,
    string Account)
{
    public const string RateLimitName = "rate-limit";
    public const string ConfirmationTokenName = "confirmation-token";

    /// <summary>The step-text pattern that matches either store's name.</summary>
    public const string NamePattern = "(" + RateLimitName + "|" + ConfirmationTokenName + ")";

    public static KeylessTableStore RateLimit { get; } = new(
        RateLimitName,
        StorageConfigurationKeys.RateLimitAuthentication,
        StorageConfigurationKeys.RateLimitTableServiceUri,
        SyntheticTableEndpoints.RateLimit,
        SyntheticTableEndpoints.RateLimitAccount);

    public static KeylessTableStore ConfirmationToken { get; } = new(
        ConfirmationTokenName,
        StorageConfigurationKeys.ConfirmAuthentication,
        StorageConfigurationKeys.ConfirmTableServiceUri,
        SyntheticTableEndpoints.Confirm,
        SyntheticTableEndpoints.ConfirmAccount);

    public static KeylessTableStore Named(string name) => name switch
    {
        RateLimitName => RateLimit,
        ConfirmationTokenName => ConfirmationToken,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a store the scenarios configure."),
    };
}
