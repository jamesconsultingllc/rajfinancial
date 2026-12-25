using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Hosting;

namespace RajFinancial.Api.Tests.Configuration;

/// <summary>
///     Pins how the isolated worker host names its environment. Every environment gate in the API
///     relies on an unset value meaning Production.
/// </summary>
[Collection(nameof(HostEnvironmentVariablesCollection))]
public sealed class HostEnvironmentResolutionTests : IDisposable
{
    private static readonly string[] Variables =
        ["AZURE_FUNCTIONS_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT"];

    private readonly Dictionary<string, string?> originals =
        Variables.ToDictionary(name => name, Environment.GetEnvironmentVariable);

    public HostEnvironmentResolutionTests()
    {
        foreach (var name in Variables)
            Environment.SetEnvironmentVariable(name, null);
    }

    public void Dispose()
    {
        foreach (var (name, value) in originals)
            Environment.SetEnvironmentVariable(name, value);
    }

    [Fact]
    public void Unset_environment_is_Production()
    {
        var environment = FunctionsApplication.CreateBuilder([]).Environment;

        environment.EnvironmentName.Should().Be(Environments.Production);
        environment.IsDevelopment().Should().BeFalse();
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("development", true)]
    [InlineData("Dev", false)]
    [InlineData("Production", false)]
    public void Functions_environment_variable_names_the_environment(string value, bool isDevelopment)
    {
        Environment.SetEnvironmentVariable("AZURE_FUNCTIONS_ENVIRONMENT", value);

        var environment = FunctionsApplication.CreateBuilder([]).Environment;

        environment.EnvironmentName.Should().Be(value);
        environment.IsDevelopment().Should().Be(isDevelopment);
    }

    // DOTNET_ENVIRONMENT wins over the Functions variable, which is why startup refuses
    // Development on App Service whatever named it.
    [Theory]
    [InlineData("Production", "Development", "Development")]
    [InlineData("Development", "Production", "Production")]
    public void DOTNET_ENVIRONMENT_overrides_the_Functions_variable(string functions, string dotnet, string expected)
    {
        Environment.SetEnvironmentVariable("AZURE_FUNCTIONS_ENVIRONMENT", functions);
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", dotnet);

        FunctionsApplication.CreateBuilder([]).Environment.EnvironmentName.Should().Be(expected);
    }

    [Fact]
    public void ASPNETCORE_ENVIRONMENT_does_not_name_the_environment()
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");

        FunctionsApplication.CreateBuilder([]).Environment.EnvironmentName.Should().Be(Environments.Production);
    }
}

/// <summary>Serializes the tests that change the host's environment variables.</summary>
[CollectionDefinition(nameof(HostEnvironmentVariablesCollection), DisableParallelization = true)]
public sealed class HostEnvironmentVariablesCollection;
