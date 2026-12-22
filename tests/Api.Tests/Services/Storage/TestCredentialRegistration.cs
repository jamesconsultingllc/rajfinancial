using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Keeps keyless tests offline (AC11): a test registers its synthetic <see cref="TableStorageCredential"/>
/// before the production registrations, which use <c>TryAddSingleton</c>.
/// </summary>
internal static class TestCredentialRegistration
{
    /// <summary>The test's own credential registration, read before the production registrations run.</summary>
    public static ServiceDescriptor? Find(IServiceCollection services) =>
        services.LastOrDefault(d => d.ServiceType == typeof(TableStorageCredential));

    /// <summary>
    /// DI resolves the last registration. Checked on descriptors, so nothing is resolved (some tests
    /// count factory resolutions): if a production registration ever replaced the test's synthetic
    /// credential, keyless tests would request a real managed-identity token instead of failing here.
    /// </summary>
    public static void AssertStillWins(IServiceCollection services, ServiceDescriptor? testRegistration)
    {
        if (testRegistration is not null)
        {
            Find(services).Should().BeSameAs(
                testRegistration, "no production credential registration may replace a test's synthetic credential");
        }
    }
}
