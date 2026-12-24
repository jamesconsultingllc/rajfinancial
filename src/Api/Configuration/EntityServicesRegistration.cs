using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.EntityService;

namespace RajFinancial.Api.Configuration;

/// <summary>
///     Registers the services behind the entity endpoints.
/// </summary>
internal static class EntityServicesRegistration
{
    public static void AddEntityServices(this IServiceCollection services)
    {
        services.AddSingleton<EntitySensitiveValues>();
        services.AddScoped<IEntityService, EntityService>();
    }
}
