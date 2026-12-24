using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.AssetService.Sensitive;

namespace RajFinancial.Api.Configuration;

/// <summary>
///     DI registration for the asset services.
/// </summary>
internal static class AssetServicesRegistration
{
    public static IServiceCollection AddAssetServices(this IServiceCollection services)
    {
        services.AddSingleton<ISensitiveValueProtector, UnencryptedSensitiveValueProtector>();
        services.AddSingleton<AssetSensitiveValues>();
        services.AddScoped<IAssetService, AssetService>();
        services.AddScoped<IAssetDisposalService, AssetDisposalService>();
        services.AddScoped<IAssetValueReader, AssetValueReader>();
        return services;
    }
}
