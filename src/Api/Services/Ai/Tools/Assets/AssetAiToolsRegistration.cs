using Microsoft.Extensions.AI;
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

    // The caller-owned rule accepts no parameter outside the declared, typed ones.
    private static readonly AIJsonSchemaCreateOptions ClosedSchema = new()
    {
        TransformOptions = new AIJsonSchemaTransformOptions { DisallowAdditionalProperties = true },
    };

    internal static IServiceCollection AddAssetAiTools(this IServiceCollection services, IConfiguration configuration)
    {
        // Anything but a plain "true" leaves the tools off, including a section in its place.
        var setting = configuration.GetSection(EnabledKey);
        if (setting.GetChildren().Any() || !bool.TryParse(setting.Value, out var enabled) || !enabled)
        {
            return services;
        }

        services.AddSingleton<IAssetToolCaller, RequestContextAssetToolCaller>();
        services.AddScoped<IAssetTotalsProvider, AssetListTotalsProvider>();

        Add(services, "assets.list", AssetReadTools.ListAsync,
            "Lists the signed-in user's own assets, largest value first, 25 per page: reference, type, value and dates. "
            + "Optionally filtered by assetType.");
        Add(services, "assets.get", AssetReadTools.GetAsync,
            "Gets one of the signed-in user's own assets by the reference returned from assets.list: type, value and dates.");
        Add(services, "assets.summary", AssetReadTools.SummaryAsync,
            "Totals of the signed-in user's own assets: count and value, overall and by type.");
        return services;
    }

    private static void Add(IServiceCollection services, string name, Delegate method, string description) =>
        services.AddAiTool(
            AiToolScopes.Assets,
            name,
            AiToolKind.Read,
            EntityScopeRequirement.CallerOwned,
            _ => AIFunctionFactory.Create(method, new AIFunctionFactoryOptions
            {
                Name = name,
                Description = description,
                JsonSchemaCreateOptions = ClosedSchema,
            }));
}
