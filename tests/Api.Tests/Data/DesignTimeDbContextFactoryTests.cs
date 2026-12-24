using FluentAssertions;
using RajFinancial.Api.Data;

namespace RajFinancial.Api.Tests.Data;

/// <summary>Design-time tooling picks its settings file the same fail-closed way as the host.</summary>
public class DesignTimeDbContextFactoryTests
{
    [Theory]
    [InlineData(null, null, "Production")]
    [InlineData("", " ", "Production")]
    [InlineData(null, "Development", "Development")]
    [InlineData("Development", null, "Development")]
    [InlineData("", "Dev", "Dev")]
    public void Unset_or_blank_environment_is_Production(string? aspNetCore, string? functions, string expected)
    {
        var variables = new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"] = aspNetCore,
            ["AZURE_FUNCTIONS_ENVIRONMENT"] = functions,
        };

        DesignTimeDbContextFactory.ResolveEnvironmentName(name => variables[name]).Should().Be(expected);
    }
}
