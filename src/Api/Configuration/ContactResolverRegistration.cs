using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RajFinancial.Api.Services.Contacts;

namespace RajFinancial.Api.Configuration;

/// <summary>
///     DI registration for <see cref="IContactResolver"/>. Uses a seedable
///     implementation when <c>ENABLE_CONTACT_TEST_SEEDING=true</c> in Development or the deployed
///     <c>Dev</c> app; the flag in any other environment stops startup. Without the flag it
///     registers a placeholder.
/// </summary>
internal static class ContactResolverRegistration
{
    private const string CONTACT_TEST_SEEDING_ENV_VAR = "ENABLE_CONTACT_TEST_SEEDING";

    // The value infra/parameters/dev.bicepparam gives the deployed dev app, where CI seeds contacts.
    private const string DEPLOYED_DEV_ENVIRONMENT = "Dev";

    public static IServiceCollection AddContactResolver(
        this IServiceCollection services,
        IHostEnvironment environment)
    {
        if (ShouldUseSeedableResolver(environment))
            services.AddSingleton<IContactResolver, SeedableContactResolver>();
        else
            services.AddSingleton<IContactResolver, PlaceholderContactResolver>();

        return services;
    }

    private static bool ShouldUseSeedableResolver(IHostEnvironment environment)
    {
        var seedingEnabled = string.Equals(
            Environment.GetEnvironmentVariable(CONTACT_TEST_SEEDING_ENV_VAR),
            bool.TrueString,
            StringComparison.OrdinalIgnoreCase);

        if (!seedingEnabled)
            return false;

        if (!environment.IsDevelopment() && !environment.IsEnvironment(DEPLOYED_DEV_ENVIRONMENT))
            throw new InvalidOperationException(
                $"{CONTACT_TEST_SEEDING_ENV_VAR} may only be enabled in Development or {DEPLOYED_DEV_ENVIRONMENT} " +
                $"(was '{environment.EnvironmentName}').");

        return true;
    }
}
