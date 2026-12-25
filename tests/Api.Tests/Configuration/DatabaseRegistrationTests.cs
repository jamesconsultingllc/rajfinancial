using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;

namespace RajFinancial.Api.Tests.Configuration;

/// <summary>Verifies that only Development may fall back to volatile storage.</summary>
public class DatabaseRegistrationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Production_rejects_missing_or_blank_SQL_configuration(string? value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SqlConnectionString"] = value })
            .Build();
        var host = Mock.Of<IHostEnvironment>(e => e.EnvironmentName == Environments.Production);

        var register = () => new ServiceCollection().AddApplicationDatabase(configuration, host);

        register.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Development_can_still_run_without_SQL()
    {
        var host = Mock.Of<IHostEnvironment>(e => e.EnvironmentName == Environments.Development);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplicationDatabase(new ConfigurationBuilder().Build(), host);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database;

        database.IsInMemory().Should().BeTrue();
    }
}
