using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Tests.Services.Ai.Fakes;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai;

public class ChatClientFactoryToolsTests
{
    private static AiOptions Options() => new()
    {
        DefaultProvider = AiProviderId.Anthropic,
        Providers = new Dictionary<AiProviderId, AiProviderOptions>
        {
            [AiProviderId.Anthropic] = new()
            {
                Model = "claude-sonnet-4-5",
                ApiKeyEnvVar = "ANTHROPIC_API_KEY",
            },
        },
        ProviderCapabilities = new()
        {
            [AiProviderId.Anthropic] =
            [
                new() { Model = "claude-sonnet-4-5", StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput },
            ],
        },
    };

    private static IAiProviderCapabilities Capabilities(AiOptions options) =>
        new AiProviderCapabilities(new TestOptionsMonitor(options));

    private static IOptionsMonitor<AiOptions> Monitor(AiOptions options) =>
        new TestOptionsMonitor(options);

    private sealed class TestOptionsMonitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue { get; } = value;
        public AiOptions Get(string? name) => CurrentValue;
        public IDisposable OnChange(Action<AiOptions, string?> listener) => NoopDisposable.Instance;
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }

    private static IAiTelemetryRedactor Redactor() => new DefaultAiTelemetryRedactor(
        Microsoft.Extensions.Options.Options.Create(new AiTelemetryRedactorOptions
        {
            MerchantHashSecret = new string('p', 32),
            HmacPrefixLength = 12,
        }));

    [Fact]
    public void Wraps_With_Capability_Decorator_Even_When_Registry_Empty()
    {
        // PR-A2: the capability decorator is installed UNCONDITIONALLY, even when the
        // tool registry is empty. Rationale: a caller can populate ChatOptions.Tools
        // directly without going through the registry, so gating the decorator on the
        // registry would leave AC2 bypassable. The decorator no-ops when Tools is
        // null/empty, so the cost is negligible.
        var fake = new FakeChatClient("default");
        var options = Options();
        var factory = new ChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(options),
            Monitor(options),
            [new FakeChatClientProvider(AiProviderId.Anthropic, _ => fake)],
            EmptyAiToolRegistry.Instance,
            Capabilities(options),
            new AiRequestContextAccessor(),
            NullLoggerFactory.Instance,
            NullLogger<ChatClientFactory>.Instance);

        var client = factory.GetClient();

        // Decorator now wraps unconditionally — identity is no longer the raw fake.
        client.Should().NotBeSameAs(fake);
    }

    [Fact]
    public void Non_empty_registry_wraps_client_with_function_invocation()
    {
        var fake = new FakeChatClient("default");
        var d = new AiToolDescriptor(
            AiToolScopes.Diagnostics,
            "diag_ping",
            _ => AIFunctionFactory.Create(() => "pong", name: "diag_ping"),
            AiToolKind.Diagnostic,
            EntityScopeRequirement.None);
        var registry = new AiToolRegistry(
            [d],
            new ServiceCollection().BuildServiceProvider(),
            Redactor(),
            NullLogger<SafetyAIFunction>.Instance,
            Moq.Mock.Of<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenStore>(),
            NullLogger<AiConfirmFunction>.Instance,
            NullLogger<AiToolRegistry>.Instance);

        var options = Options();
        var factory = new ChatClientFactory(
            Microsoft.Extensions.Options.Options.Create(options),
            Monitor(options),
            [new FakeChatClientProvider(AiProviderId.Anthropic, _ => fake)],
            registry,
            Capabilities(options),
            new AiRequestContextAccessor(),
            NullLoggerFactory.Instance,
            NullLogger<ChatClientFactory>.Instance);

        var client = factory.GetClient();

        // UseFunctionInvocation wraps the inner client — the returned reference is no longer the fake.
        client.Should().NotBeSameAs(fake);
    }
}
