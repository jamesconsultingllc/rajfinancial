using AwesomeAssertions;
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

    /// <summary>
    /// The production default binds the static <see cref="TableStorageCredential.CreateSystemAssigned"/> method as
    /// a singleton factory. Checked on descriptors, without building a provider, so no test runs the production
    /// identity factory, even after a regression that made it request a token; that the factory defers the
    /// identity client, and which client it builds, is proven from IL by the architecture tests.
    /// </summary>
    public static void AssertProductionDefaultBindsCreateSystemAssigned(IServiceCollection services)
    {
        var descriptor = services.Should().ContainSingle(d => d.ServiceType == typeof(TableStorageCredential)).Which;
        descriptor.IsKeyedService.Should().BeFalse();
        descriptor.Lifetime.Should().Be(ServiceLifetime.Singleton);
        descriptor.ImplementationInstance.Should().BeNull();
        descriptor.ImplementationFactory.Should().NotBeNull();
        descriptor.ImplementationFactory!.GetInvocationList().Should().ContainSingle(
            "a combined (multicast) factory would run every method in it, while Target and Method describe only the last");
        descriptor.ImplementationFactory.Target.Should().BeNull(
            "the factory is the static method itself, not a closure that could run other code first");
        object factoryMethod = descriptor.ImplementationFactory.Method;
        factoryMethod.Should().Be(
            typeof(TableStorageCredential).GetMethod(
                nameof(TableStorageCredential.CreateSystemAssigned), [typeof(IServiceProvider)]),
            "the registration runs exactly the factory whose deferral the architecture tests prove");
    }
}
