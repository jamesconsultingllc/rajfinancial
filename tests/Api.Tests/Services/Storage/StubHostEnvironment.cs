using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace RajFinancial.Api.Tests.Services.Storage;

internal sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = environmentName;
    public string ApplicationName { get; set; } = "RajFinancial.Api.Tests";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
