using AwesomeAssertions;
using Microsoft.Extensions.Hosting;
using Moq;
using RajFinancial.Api.Configuration;

namespace RajFinancial.Api.Tests.Configuration;

/// <summary>Azure App Service must never run the API as Development.</summary>
public class HostEnvironmentGuardTests
{
    private const string SiteName = "example-site";

    private static IHostEnvironment Named(string name) =>
        Mock.Of<IHostEnvironment>(e => e.EnvironmentName == name);

    [Theory]
    [InlineData("Development")]
    [InlineData("development")]
    public void Development_on_App_Service_refuses_to_start(string environment)
    {
        using var error = new StringWriter();

        var check = () => HostEnvironmentGuard.RefuseDevelopmentOnAppService(Named(environment), SiteName, error);

        check.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("WEBSITE_SITE_NAME").And.Contain("DOTNET_ENVIRONMENT")
            .And.Contain("AZURE_FUNCTIONS_ENVIRONMENT").And.NotContain(SiteName);
        error.ToString().Should().StartWith("FATAL: ").And.NotContain(SiteName);
    }

    [Theory]
    [InlineData("Dev", SiteName)]
    [InlineData("Production", SiteName)]
    [InlineData("Development", null)]
    [InlineData("Development", "")]
    public void Other_hosts_start(string environment, string? siteName)
    {
        using var error = new StringWriter();

        var check = () => HostEnvironmentGuard.RefuseDevelopmentOnAppService(Named(environment), siteName, error);

        check.Should().NotThrow();
        error.ToString().Should().BeEmpty();
    }
}
