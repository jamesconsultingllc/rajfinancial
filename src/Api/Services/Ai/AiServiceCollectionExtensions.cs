using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai;

/// <summary>
/// DI registration for the AI platform foundation (Feature #396).
/// </summary>
/// <remarks>
/// <para>
/// Registers <see cref="IChatClientFactory"/> + <see cref="AiOptions"/> binding +
/// <see cref="AiOptionsValidator"/>. Provider implementations
/// (<see cref="IChatClientProvider"/>) are added by separate provider-adapter modules
/// (e.g., the Anthropic adapter in Task #545).
/// </para>
/// <para>
/// <b>Foundation-PR scope:</b> this method is <i>defined</i> in #397 but is not yet called
/// from <c>Program.cs</c>. Wiring is enabled in #545 once at least one
/// <see cref="IChatClientProvider"/> exists. The registered <c>ValidateOnStart</c> hook
/// validates the bound <see cref="AiOptions"/> shape (e.g. missing or invalid AI
/// configuration); it does <b>not</b> verify that matching <see cref="IChatClientProvider"/>
/// implementations are registered for each configured provider id — that check happens
/// later, lazily, inside <see cref="ChatClientFactory.GetClient(AiProviderId)"/>.
/// </para>
/// </remarks>
internal static class AiServiceCollectionExtensions
{
    /// <summary>
    /// Registers the AI platform foundation services: options binding + validation +
    /// <see cref="IChatClientFactory"/>. Intended to be called once per host during
    /// startup; calling it more than once will register duplicate
    /// <see cref="IValidateOptions{TOptions}"/> and <see cref="IChatClientFactory"/>
    /// services.
    /// </summary>
    /// <param name="services">The DI service collection.</param>
    /// <param name="configuration">Application configuration; the <c>Ai</c> section is bound
    /// to <see cref="AiOptions"/>.</param>
    /// <returns>The same <paramref name="services"/> for chaining.</returns>
    public static IServiceCollection AddRajFinancialAi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<AiOptions>, AiOptionsValidator>();
        services.AddSingleton<IChatClientFactory, ChatClientFactory>();

        // Tool calling host (PR-2): registry + telemetry redactor.
        services.AddOptions<AiTelemetryRedactorOptions>()
            .Bind(configuration.GetSection(AiTelemetryRedactorOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AiTelemetryRedactorOptions>, AiTelemetryRedactorOptionsValidator>();
        services.AddSingleton<IAiTelemetryRedactor, DefaultAiTelemetryRedactor>();
        services.AddSingleton<IAiToolRegistry, AiToolRegistry>();

        // B2 v5 (AB#649) — single source of truth for AI request context. Singleton
        // backed by AsyncLocal; populated once per HTTP request by
        // AiRequestContextMiddleware. Decorators (CitationValidatingChatClient,
        // CapabilityEnforcingChatClient) resolve it directly; ChatClientFactory's
        // FunctionInvoker hook reads it to flow the request scope into
        // AIFunctionArguments.Services so tools can resolve scoped services.
        services.AddSingleton<IAiRequestContextAccessor, AiRequestContextAccessor>();

        // B2 (AB#649 AC2) — capability matrix lookup. Singleton because the matrix is
        // bound from configuration once and the validator already guarantees completeness.
        services.AddSingleton<Safety.IAiProviderCapabilities, Safety.AiProviderCapabilities>();

        // B2 PR-B (AB#657/#658/#659) — confirmation-token store factory. Selected at
        // resolution time from Ai:Safety:Confirm:Storage:Type. AiOptionsValidator's
        // deploy gate guarantees Unknown is rejected at startup and InMemory only
        // appears in Development, so the InMemory branch can never reach a non-Dev
        // host. Azure backend lands in PR-C (runtime wiring) — for now it throws so
        // accidental promotion of a half-configured host fails loudly at first use,
        // not silently.
        //
        // TimeProvider is required by InMemoryConfirmationTokenStore (and any future
        // store that needs deterministic clock access for testing). TryAddSingleton
        // so test hosts that supply a FakeTimeProvider win; TimeProvider.System is
        // the appropriate default for production. Mirrors RateLimit's registration
        // pattern (RateLimitServiceCollectionExtensions).
        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<IConfirmationTokenStore>(sp =>
        {
            var optionsMonitor = sp.GetRequiredService<IOptionsMonitor<AiOptions>>();
            var storageOptions = optionsMonitor.CurrentValue.Safety.Confirm.Storage;
            var storageType = storageOptions.Type;
            return storageType switch
            {
                AiConfirmTokenStorageType.InMemory => ActivatorUtilities.CreateInstance<InMemoryConfirmationTokenStore>(sp),
                AiConfirmTokenStorageType.Azure => CreateAzureStore(sp, storageOptions),
                _ => throw new InvalidOperationException(
                    $"Unhandled AiConfirmTokenStorageType '{storageType}'. AiOptionsValidator should have rejected this at startup."),
            };
        });

        return services;
    }

    private static TableStorageConfirmationTokenStore CreateAzureStore(
        IServiceProvider sp,
        AiConfirmStorageOptions storageOptions)
    {
        var configuration = sp.GetRequiredService<IConfiguration>();

        var connectionName = storageOptions.ConnectionStringName;
        if (string.IsNullOrWhiteSpace(connectionName))
        {
            throw new InvalidOperationException(
                "AI confirmation-token storage 'ConnectionStringName' is not configured. " +
                "Set 'Ai:Safety:Confirm:Storage:ConnectionStringName' (AiOptionsValidator should have rejected this at startup).");
        }

        var connectionString =
            configuration.GetConnectionString(connectionName)
            ?? configuration[connectionName]
            ?? Environment.GetEnvironmentVariable(connectionName);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"AI confirmation-token storage connection '{connectionName}' is not configured. " +
                "Set it via ConnectionStrings, top-level config, or environment variable.");
        }

        var tableServiceClient = new global::Azure.Data.Tables.TableServiceClient(connectionString);
        return ActivatorUtilities.CreateInstance<TableStorageConfirmationTokenStore>(sp, tableServiceClient);
    }
}
