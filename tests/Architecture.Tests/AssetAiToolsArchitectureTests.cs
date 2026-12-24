using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Services.Ai.Tools.Assets;

namespace RajFinancial.Architecture.Tests;

public class AssetAiToolsArchitectureTests
{
    [Fact]
    public void The_CallerOwned_AI_tools_are_exactly_the_reviewed_asset_tools()
    {
        // Every production tool that uses CallerOwned is named here, with its kind.
        // Adding one is a deliberate change to this list.
        string[] reviewed = ["assets_get (Read)", "assets_list (Read)", "assets_summary (Read)"];
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [AssetAiToolsRegistration.EnabledKey] = "true" })
            .Build();

        new ServiceCollection()
            .AddAssetAiTools(configuration)
            .Select(service => service.ImplementationInstance)
            .OfType<AiToolDescriptor>()
            .Where(tool => tool.EntityScope == EntityScopeRequirement.CallerOwned)
            .Select(tool => $"{tool.Name} ({tool.Kind})")
            .Should().BeEquivalentTo(reviewed);
    }

    [Fact]
    public void Asset_AI_tools_read_only_through_the_asset_service()
    {
        var forbidden = new Regex(@"ApplicationDbContext|\bDbContext\b|EntityFrameworkCore|RajFinancial\.Api\.Data\b",
            RegexOptions.CultureInvariant);

        var files = Directory.EnumerateFiles(ToolsRoot(), "*.cs", SearchOption.AllDirectories).ToList();

        files.Should().NotBeEmpty();
        files.Where(file => forbidden.IsMatch(File.ReadAllText(file)))
            .Should().BeEmpty("the tools must not query the database around the service's authorization");
    }

    private static string ToolsRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Api", "Services", "Ai", "Tools", "Assets");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("The asset tools folder was not found.");
    }
}
