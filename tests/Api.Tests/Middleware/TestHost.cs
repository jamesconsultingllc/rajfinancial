using Microsoft.Extensions.Hosting;
using Moq;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>Host environments for code that only reads the environment name.</summary>
internal static class TestHost
{
    public static IHostEnvironment Named(string environmentName) =>
        Mock.Of<IHostEnvironment>(e => e.EnvironmentName == environmentName);
}
