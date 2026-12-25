using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Contacts;

namespace RajFinancial.Api.Tests.Configuration;

/// <summary>
///     Verifies which environments may use the seedable test resolver. These tests set the
///     process-wide seeding flag, so they share the non-parallel collection that owns it.
/// </summary>
[Collection("TestingFunctionsEnv")]
public sealed class ContactResolverRegistrationTests : IDisposable
{
    private const string SEEDING_FLAG = "ENABLE_CONTACT_TEST_SEEDING";

    private readonly string? originalFlag = Environment.GetEnvironmentVariable(SEEDING_FLAG);

    public void Dispose() => Environment.SetEnvironmentVariable(SEEDING_FLAG, originalFlag);

    private static Type? Register(string environmentName)
    {
        var host = Mock.Of<IHostEnvironment>(e => e.EnvironmentName == environmentName);
        var services = new ServiceCollection().AddContactResolver(host);
        return services.Single(d => d.ServiceType == typeof(IContactResolver)).ImplementationType;
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("development")]
    [InlineData("Dev")]
    public void Seeding_is_allowed_in_local_Development_and_the_deployed_dev_app(string environment)
    {
        Environment.SetEnvironmentVariable(SEEDING_FLAG, "true");

        Register(environment).Should().Be<SeedableContactResolver>();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("")]
    [InlineData("Prod")]
    [InlineData("Staging")]
    [InlineData("Test")]
    public void Seeding_is_refused_in_Production_and_unknown_environments(string environment)
    {
        Environment.SetEnvironmentVariable(SEEDING_FLAG, "true");

        var register = () => Register(environment);

        register.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Without_the_flag_every_environment_gets_the_placeholder()
    {
        Environment.SetEnvironmentVariable(SEEDING_FLAG, null);

        Register("Production").Should().Be<PlaceholderContactResolver>();
    }
}
