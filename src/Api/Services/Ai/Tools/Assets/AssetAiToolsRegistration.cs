using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Ai.Safety;

namespace RajFinancial.Api.Services.Ai.Tools.Assets;

/// <summary>
/// Registers the read-only asset tools, only when <c>Ai:Tools:Assets:Enabled</c> is <c>true</c>.
/// It is off by default.
/// </summary>
internal static class AssetAiToolsRegistration
{
    internal const string EnabledKey = "Ai:Tools:Assets:Enabled";

    internal const string ListToolName = "assets_list";

    internal const string SummaryToolName = "assets_summary";

    /// <summary>Anything but a plain "true" leaves the tools off, including a section in its place.</summary>
    internal static bool IsEnabled(IConfiguration configuration)
    {
        var setting = configuration.GetSection(EnabledKey);
        return !setting.GetChildren().Any() && bool.TryParse(setting.Value, out var enabled) && enabled;
    }

    internal static IServiceCollection AddAssetAiTools(this IServiceCollection services, IConfiguration configuration)
    {
        if (!IsEnabled(configuration))
        {
            return services;
        }

        Add(services, ListToolName, AssetReadTools.ListAsync,
            "Lists the signed-in user's own assets, largest value first, 25 per page: reference, type, value and dates. "
            + $"Optionally filtered by assetType. For totals use {SummaryToolName}; never add up pages.");
        Add(services, SummaryToolName, AssetReadTools.SummaryAsync,
            "Totals of the signed-in user's own assets: count and value, overall and by type. "
            + $"Use this for totals; never add up the pages of {ListToolName}.");
        return services;
    }

    private static void Add(IServiceCollection services, string name, Delegate method, string description) =>
        services.AddAiTool(
            AiToolScopes.Assets,
            name,
            AiToolKind.Read,
            EntityScopeRequirement.CallerOwned,
            _ => CallerOwnedTool.Create(method, name, description));
}
