using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Functions.Ai;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Providers;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Services.ClientManagement;
using RajFinancial.Api.Services.EntityService;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.UserProfile;
using UserProfileService = RajFinancial.Api.Services.UserProfile.UserProfileService;

namespace RajFinancial.Api.Configuration;

/// <summary>
///     DI registration for RAJ Financial Planner domain services.
/// </summary>
internal static class ApplicationServicesRegistration
{
    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddScoped<IUserProfileService, UserProfileService>();
        services.AddScoped<IAuthorizationService, AuthorizationService>();
        services.AddScoped<IClientManagementService, ClientManagementService>();
        services.AddScoped<IAssetService, AssetService>();
        services.AddScoped<
            IEntityService,
            EntityService>();

        // AI platform foundation (Tasks #397/#398/#545) + Ollama dev provider (#681) + Foundry (#683).
        services.AddRajFinancialAi(configuration);
        services.AddSingleton<IChatClientProvider, AnthropicChatClientProvider>();
        services.AddSingleton<IChatClientProvider, OllamaChatClientProvider>();
        services.AddSingleton<IChatClientProvider, FoundryChatClientProvider>();

        // B2 PR-A3.5: AI ask endpoint slice (closes AB#654, AB#661).
        services.AddScoped<IAiAskService, AiAskService>();

        // AB#688: multimodal AI ask endpoint (image/PDF attachments routed to vision deployment).
        services.AddOptions<AiAskMultimodalOptions>()
            .Bind(configuration.GetSection(AiAskMultimodalOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<AiAskMultimodalOptions>,
            AiAskMultimodalOptionsValidator>();
        services.AddSingleton<AttachmentVisionRoutingPredicate>();
        services.AddSingleton<MultimodalRequestParser>();
        services.AddScoped<IAiMultimodalAskService, AiMultimodalAskService>();

        // B1: rate-limit subsystem (AI/tool endpoints).
        services.AddRajFinancialRateLimit(configuration);

        return services;
    }
}
