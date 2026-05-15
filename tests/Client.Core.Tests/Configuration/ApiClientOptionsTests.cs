using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RajFinancial.Client.Core.Configuration;

namespace RajFinancial.Client.Core.Tests.Configuration;

/// <summary>
/// Unit tests for <see cref="ApiClientOptions"/>: default base URL, configuration
/// section name, and the standard <c>IOptions&lt;T&gt;</c> binding round-trip.
/// </summary>
public sealed class ApiClientOptionsTests
{
    [Fact]
    public void Defaults_Point_At_Local_Functions_Host()
    {
        var opts = new ApiClientOptions();

        opts.BaseUrl.Should().Be(ApiClientOptions.DefaultBaseUrl);
        opts.BaseUrl.Should().StartWith("https://localhost:");
        opts.BaseUrl.Should().EndWith("/", "the base URL must include a trailing slash so relative paths concatenate correctly");
    }

    [Fact]
    public void Section_Name_Matches_Documented_Convention()
    {
        ApiClientOptions.SectionName.Should().Be("ApiClient");
    }

    [Fact]
    public void Binds_From_IConfiguration_Via_Options_Pattern()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ApiClient:BaseUrl"] = "https://api.example.com/"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddOptions<ApiClientOptions>().Bind(config.GetSection(ApiClientOptions.SectionName));
        using var sp = services.BuildServiceProvider();

        var resolved = sp.GetRequiredService<IOptions<ApiClientOptions>>().Value;

        resolved.BaseUrl.Should().Be("https://api.example.com/");
    }
}
