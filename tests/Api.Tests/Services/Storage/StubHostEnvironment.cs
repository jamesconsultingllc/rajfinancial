using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace RajFinancial.Api.Tests.Services.Storage;

internal sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
{
    // Compile-time copies of the Environments names, usable in attributes and default parameter values.
    public const string Production = "Production";
    public const string Development = "Development";

    public string EnvironmentName { get; set; } = environmentName;
    public string ApplicationName { get; set; } = typeof(StubHostEnvironment).Assembly.GetName().Name!;
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
