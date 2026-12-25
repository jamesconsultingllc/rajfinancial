using AwesomeAssertions;
using Microsoft.Extensions.Hosting;
using Moq;
using RajFinancial.Api.Configuration;

namespace RajFinancial.Api.Tests.Configuration;

public class DevelopmentLogPathTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "worktree-{Date}");

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void NonDevelopment_DoesNotSearchForLocalLogs(string environment)
    {
        var host = Mock.Of<IHostEnvironment>(e => e.EnvironmentName == environment);

        var directory = DevelopmentLogPath.ResolveDirectory(host, _ => throw new InvalidOperationException());

        directory.Should().BeNull();
    }

    [Fact]
    public void Development_WithoutCheckout_DoesNotFallBackToWatchedOutput()
    {
        var host = DevelopmentHost(Path.Combine(Root, "bin", "output"));

        var resolve = () => DevelopmentLogPath.ResolveDirectory(host, _ => false);

        resolve.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData("src", "Api", "bin", "output")]
    [InlineData("src", "Api")]
    [InlineData("src", "Api", "bin", "Debug", "net10.0")]
    public void Development_UsesWorktreeLogsAcrossMidnight(params string[] segments)
    {
        var host = DevelopmentHost(Path.Combine(Root, Path.Combine(segments)));
        var solution = Path.Combine(Root, "src", "RajFinancial.sln");

        var directory = DevelopmentLogPath.ResolveDirectory(host, path => path == solution);

        directory.Should().Be(Path.Combine(Root, "logs"));
        var before = new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Local);
        DevelopmentLogPath.ForDate(directory!, before).Should().Be(Path.Combine(Root, "logs", "rajfinancial-2026-12-31.log"));
        DevelopmentLogPath.ForDate(directory!, before.AddSeconds(1)).Should().Be(Path.Combine(Root, "logs", "rajfinancial-2027-01-01.log"));
    }

    private static IHostEnvironment DevelopmentHost(string path) =>
        Mock.Of<IHostEnvironment>(e => e.EnvironmentName == Environments.Development && e.ContentRootPath == path);
}
