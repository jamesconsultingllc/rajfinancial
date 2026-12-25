using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Tests.Services.Ai.Fakes;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai;

public class ChatClientFactoryTests
{
    private static AiOptions OptionsWithAnthropic() => new()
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

    private static ChatClientFactory CreateFactory(
        AiOptions options,
        params IChatClientProvider[] providers)
    {
        var monitor = new TestOptionsMonitor(options);
        return new(
            Options.Create(options),
            monitor,
            providers,
            EmptyAiToolRegistry.Instance,
            new AiProviderCapabilities(monitor),
            new AiRequestContextAccessor(),
            NullLoggerFactory.Instance,
            NullLogger<ChatClientFactory>.Instance);
    }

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

    [Fact]
    public void GetClient_returns_client_from_default_provider()
    {
        var fakeClient = new FakeChatClient("default");
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic, _ => fakeClient);
        var factory = CreateFactory(OptionsWithAnthropic(), provider);

        var result = factory.GetClient();

        // PR-A2 + AB#686: client is wrapped with CapabilityEnforcingChatClient (PR-A2)
        // and then with DeploymentTaggingChatClient (AB#686, outermost).
        result.Should().BeOfType<DeploymentTaggingChatClient>();
        provider.CreateCallCount.Should().Be(1);
        provider.ReceivedOptions.Should().HaveCount(1);
    }

    [Fact]
    public void GetClient_with_explicit_id_dispatches_to_matching_provider()
    {
        var fakeClient = new FakeChatClient("anthropic");
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic, _ => fakeClient);
        var factory = CreateFactory(OptionsWithAnthropic(), provider);

        var result = factory.GetClient(AiProviderId.Anthropic);

        // PR-A2 + AB#686: wrapped with CapabilityEnforcingChatClient then DeploymentTaggingChatClient (outermost).
        result.Should().BeOfType<DeploymentTaggingChatClient>();
        provider.CreateCallCount.Should().Be(1);
    }

    [Fact]
    public void GetClient_passes_provider_specific_options_to_provider()
    {
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic);
        var options = OptionsWithAnthropic();
        var factory = CreateFactory(options, provider);

        factory.GetClient();

        provider.ReceivedOptions.Should().ContainSingle()
            .Which.Should().BeSameAs(options.Providers[AiProviderId.Anthropic]);
    }

    [Fact]
    public void GetClient_caches_per_provider_id_across_calls()
    {
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic);
        var factory = CreateFactory(OptionsWithAnthropic(), provider);

        var first = factory.GetClient();
        var second = factory.GetClient();
        var third = factory.GetClient(AiProviderId.Anthropic);

        first.Should().BeSameAs(second).And.BeSameAs(third);
        provider.CreateCallCount.Should().Be(1);
    }

    [Fact]
    public void GetClient_throws_when_provider_id_is_not_in_options()
    {
        // Options bind, but DefaultProvider points at an id that has no Providers entry.
        // The startup validator would catch this; the factory must also defend at
        // GetClient time so a bad config can't slip past lazy validation.
        var options = new AiOptions
        {
            DefaultProvider = (AiProviderId)999,
            Providers = new Dictionary<AiProviderId, AiProviderOptions>
            {
                [AiProviderId.Anthropic] = new()
                {
                    Model = "claude-sonnet-4-5",
                    ApiKeyEnvVar = "ANTHROPIC_API_KEY",
                },
            },
        };
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic);
        var factory = CreateFactory(options, provider);

        var act = () => factory.GetClient();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*No configuration found for AI provider*");
    }

    [Fact]
    public void GetClient_throws_when_no_provider_implementation_is_registered()
    {
        var factory = CreateFactory(OptionsWithAnthropic());

        var act = () => factory.GetClient();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*No IChatClientProvider implementation is registered*");
    }

    [Fact]
    public void GetClient_throws_InvalidOperationException_when_providers_dictionary_is_null()
    {
        // Defense-in-depth: the startup validator already rejects this, but if a misconfigured
        // host bypassed ValidateOnStart, GetClient must still throw a descriptive
        // InvalidOperationException — never a NullReferenceException.
        var options = new AiOptions
        {
            DefaultProvider = AiProviderId.Anthropic,
            Providers = null!,
        };
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic);
        var factory = CreateFactory(options, provider);

        var act = () => factory.GetClient();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Ai:Providers is not configured*");
    }

    [Fact]
    public void Constructor_throws_when_two_providers_claim_the_same_id()
    {
        var first = new FakeChatClientProvider(AiProviderId.Anthropic);
        var second = new FakeChatClientProvider(AiProviderId.Anthropic);

        var act = () => CreateFactory(OptionsWithAnthropic(), first, second);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Multiple IChatClientProvider implementations*");
    }

    [Fact]
    public void GetClient_throws_when_provider_returns_null_client()
    {
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic, _ => null!);
        var factory = CreateFactory(OptionsWithAnthropic(), provider);

        var act = () => factory.GetClient();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*returned a null IChatClient*");
    }

    [Fact]
    public void Dispose_disposes_all_cached_clients()
    {
        var fakeClient = new FakeChatClient();
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic, _ => fakeClient);
        var factory = CreateFactory(OptionsWithAnthropic(), provider);

        _ = factory.GetClient();
        factory.Dispose();

        fakeClient.DisposeCallCount.Should().Be(1);
    }

    [Fact]
    public void Dispose_is_idempotent()
    {
        var fakeClient = new FakeChatClient();
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic, _ => fakeClient);
        var factory = CreateFactory(OptionsWithAnthropic(), provider);

        _ = factory.GetClient();
        factory.Dispose();
        factory.Dispose();

        fakeClient.DisposeCallCount.Should().Be(1);
    }

    [Fact]
    public void GetClient_after_dispose_throws_object_disposed()
    {
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic);
        var factory = CreateFactory(OptionsWithAnthropic(), provider);
        factory.Dispose();

        var act = () => factory.GetClient();

        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void Dispose_swallows_per_client_dispose_errors()
    {
        // A misbehaving client must not block disposal of the factory or sibling clients.
        var throwingClient = new ThrowingChatClient();
        var provider = new FakeChatClientProvider(AiProviderId.Anthropic, _ => throwingClient);
        var factory = CreateFactory(OptionsWithAnthropic(), provider);
        _ = factory.GetClient();

        var act = () => factory.Dispose();

        act.Should().NotThrow();
    }

    [Fact]
    public void Factory_dispatches_to_real_AnthropicChatClientProvider_round_trip()
    {
        // End-to-end-ish: register the real provider (not a fake), set the env var the
        // provider expects, and prove the factory hands back a non-null IChatClient.
        // No HTTP calls are made — provider construction is local.
        const string envVar = "RAJFIN_TEST_FACTORY_ROUND_TRIP_KEY";
        var prior = Environment.GetEnvironmentVariable(envVar);
        try
        {
            Environment.SetEnvironmentVariable(envVar, "test-key");
            var realProvider = new RajFinancial.Api.Services.Ai.Providers.AnthropicChatClientProvider(
                Microsoft.Extensions.Logging.Abstractions.NullLogger<
                    RajFinancial.Api.Services.Ai.Providers.AnthropicChatClientProvider>.Instance);
            var options = new AiOptions
            {
                DefaultProvider = AiProviderId.Anthropic,
                Providers = new Dictionary<AiProviderId, AiProviderOptions>
                {
                    [AiProviderId.Anthropic] = new()
                    {
                        Model = "claude-sonnet-4-5",
                        ApiKeyEnvVar = envVar,
                    },
                },
            };
            var factory = CreateFactory(options, realProvider);

            var client = factory.GetClient();

            client.Should().NotBeNull();
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVar, prior);
        }
    }

    [Fact]
    public void GetClient_invokes_CreateClient_at_most_once_under_concurrent_first_access()
    {
        // Many threads hit GetClient simultaneously for the same (uncached) provider id.
        // Under the broken ConcurrentDictionary.GetOrAdd-of-IDisposable pattern the value
        // factory could fire more than once and leak "losing" clients. With
        // Lazy<IChatClient>(ExecutionAndPublication) the contract is single-creation.
        const int Threads = 64;
        var createdClients = new System.Collections.Concurrent.ConcurrentBag<FakeChatClient>();
        var provider = new FakeChatClientProvider(
            AiProviderId.Anthropic,
            _ =>
            {
                var c = new FakeChatClient();
                createdClients.Add(c);
                return c;
            });
        var factory = CreateFactory(OptionsWithAnthropic(), provider);

        var results = new IChatClient[Threads];
        Parallel.For(0, Threads, i => results[i] = factory.GetClient());

        provider.CreateCallCount.Should().Be(1, "Lazy<T>(ExecutionAndPublication) must serialize provider creation");
        createdClients.Should().HaveCount(1, "no losing clients should ever be constructed");
        results.Should().AllBeEquivalentTo(results[0]);
        results.Should().AllSatisfy(c => c.Should().BeSameAs(results[0]));
    }

    [Fact]
    public async Task Concurrent_GetClient_and_Dispose_never_leak_a_live_client()
    {
        // Race GetClient against Dispose: every IChatClient that the provider produces
        // must end up disposed exactly once, even if it was created after Dispose started
        // draining the cache. No live IChatClient may survive factory teardown.
        const int Iterations = 200;

        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            var createdClients = new System.Collections.Concurrent.ConcurrentBag<FakeChatClient>();
            var provider = new FakeChatClientProvider(
                AiProviderId.Anthropic,
                _ =>
                {
                    var c = new FakeChatClient();
                    createdClients.Add(c);
                    return c;
                });
            var factory = CreateFactory(OptionsWithAnthropic(), provider);

            using var start = new ManualResetEventSlim(false);
            var getClient = Task.Run(() =>
            {
                start.Wait();
                try { _ = factory.GetClient(); }
                catch (ObjectDisposedException) { /* expected possibility */ }
            });
            var dispose = Task.Run(() =>
            {
                start.Wait();
                factory.Dispose();
            });

            start.Set();
            await Task.WhenAll(getClient, dispose).WaitAsync(TimeSpan.FromSeconds(5));

            // Every client the provider produced must be disposed exactly once. Whichever
            // task wins the race, the IChatClient must end up disposed: if Dispose ran
            // first, GetClient observes IsDisposed and throws ObjectDisposedException
            // without publishing a new client; if GetClient won, Dispose's drain loop
            // disposes everything currently in _clients.
            createdClients.Should().AllSatisfy(
                c => c.DisposeCallCount.Should().Be(
                    1,
                    "every constructed IChatClient must be disposed exactly once across the GetClient/Dispose race"));
        }
    }

    private sealed class ThrowingChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

#pragma warning disable S3877 // Throwing from Dispose is the intended behavior under test.
        public void Dispose()
        {
            throw new InvalidOperationException("dispose blew up");
        }
#pragma warning restore S3877
    }
}
