using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai;

/// <summary>
/// Resolves the effective <see cref="AiProviderOptions"/> for a given
/// <see cref="AiCapabilityProfile"/>.
/// </summary>
/// <remarks>
/// Pure helper extracted to its own type so <c>ChatClientFactory</c> stays focused on
/// caching and lifetime concerns; the model-selection rule lives in one auditable spot.
/// </remarks>
internal static class AiProviderOptionsResolver
{
    /// <summary>
    /// Returns options whose <see cref="AiProviderOptions.Model"/> is the deployment
    /// that should serve <paramref name="profile"/>. For
    /// <see cref="AiCapabilityProfile.Chat"/> the input is returned unchanged. For
    /// <see cref="AiCapabilityProfile.Vision"/> a clone is returned with
    /// <see cref="AiProviderOptions.Model"/> swapped to
    /// <see cref="AiProviderOptions.VisionModel"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="profile"/> is <see cref="AiCapabilityProfile.Vision"/> but
    /// <paramref name="options"/> has no <see cref="AiProviderOptions.VisionModel"/>
    /// configured.
    /// </exception>
    public static AiProviderOptions Resolve(
        AiProviderId providerId,
        AiProviderOptions options,
        AiCapabilityProfile profile)
    {
        ArgumentNullException.ThrowIfNull(options);
        EnsureSupports(providerId, options, profile);

        if (profile == AiCapabilityProfile.Chat)
        {
            return options;
        }

        if (profile == AiCapabilityProfile.Vision)
        {
            return new AiProviderOptions
            {
                Model = options.VisionModel!,
                VisionModel = options.VisionModel,
                ApiKeyEnvVar = options.ApiKeyEnvVar,
                BaseUrl = options.BaseUrl,
            };
        }

        throw new InvalidOperationException(
            $"Unknown {nameof(AiCapabilityProfile)} value '{profile}'.");
    }

    /// <summary>
    /// Allocation-free precondition check: throws the same configuration error as
    /// <see cref="Resolve"/> without cloning <paramref name="options"/>. Lets callers
    /// fail fast on a hot path (e.g., before a cache lookup) without paying for the
    /// clone every call.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="profile"/> is <see cref="AiCapabilityProfile.Vision"/> but
    /// <paramref name="options"/> has no <see cref="AiProviderOptions.VisionModel"/>
    /// configured, or <paramref name="profile"/> is an unknown enum value.
    /// </exception>
    public static void EnsureSupports(
        AiProviderId providerId,
        AiProviderOptions options,
        AiCapabilityProfile profile)
    {
        ArgumentNullException.ThrowIfNull(options);

        switch (profile)
        {
            case AiCapabilityProfile.Chat:
                return;
            case AiCapabilityProfile.Vision:
                if (string.IsNullOrWhiteSpace(options.VisionModel))
                {
                    throw new InvalidOperationException(
                        $"AI provider '{providerId}' was requested with " +
                        $"AiCapabilityProfile.Vision but {AiOptions.SectionName}:Providers:{providerId}:VisionModel " +
                        "is not configured. Set VisionModel to the deployment / model id that should serve " +
                        "image and PDF requests, or use AiCapabilityProfile.Chat.");
                }
                return;
            default:
                throw new InvalidOperationException(
                    $"Unknown {nameof(AiCapabilityProfile)} value '{profile}'.");
        }
    }
}
