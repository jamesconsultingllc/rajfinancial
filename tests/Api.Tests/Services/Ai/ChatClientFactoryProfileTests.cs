using System.Diagnostics;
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

/// <summary>
/// AB#686: Foundry vision-routing dispatch tests. Asserts that the factory selects the
/// configured <c>VisionModel</c> deployment when the caller asks for
/// <see cref="AiCapabilityProfile.Vision"/>, caches chat and vision pipelines separately,
/// fails closed when <c>VisionModel</c> is missing, and tags the per-request activity
/// with <see cref="DeploymentTaggingChatClient.DeploymentTag"/>.
/// </summary>
public class ChatClientFactoryProfileTests
{
    private const string ChatModel = "gpt-5-mini";
    private const string VisionModel = "gpt-5";

    private static AiOptions OptionsWithFoundry(string? visionModel = VisionModel) => new()
    {
        DefaultProvider = AiProviderId.Foundry,
        Providers = new Dictionary<AiProviderId, AiProviderOptions>
        {
            [AiProviderId.Foundry] = new()
            {
                Model = ChatModel,
                VisionModel = visionModel,
                BaseUrl = "https://example.openai.azure.com/",
            },
        },
        ProviderCapabilities = new()
        {
            [AiProviderId.Foundry] =
            [
                new() { Model = ChatModel, StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput },
                new() { Model = VisionModel, StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput },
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

    [Fact]
    public void A_failed_client_build_is_not_cached()
    {
        var built = new RecordingChatClient();
        var provider = new Moq.Mock<IChatClientProvider>();
        provider.SetupGet(p => p.Id).Returns(AiProviderId.Foundry);
        provider.SetupSequence(p => p.CreateClient(Moq.It.IsAny<AiProviderOptions>()))
            .Throws(new InvalidOperationException("synthetic construction failure"))
            .Returns(built);
        using var factory = CreateFactory(OptionsWithFoundry(), provider.Object);

        var first = () => factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Chat);

        first.Should().Throw<InvalidOperationException>();
        var client = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Chat);
        client.Should().BeSameAs(factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Chat));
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
    public void GetClient_chat_profile_uses_Model_deployment()
    {
        var receivedModels = new List<string>();
        var provider = new FakeChatClientProvider(
            AiProviderId.Foundry,
            opts =>
            {
                receivedModels.Add(opts.Model);
                return new FakeChatClient(opts.Model);
            });

        using var factory = CreateFactory(OptionsWithFoundry(), provider);

        _ = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Chat);

        receivedModels.Should().ContainSingle().Which.Should().Be(ChatModel);
    }

    [Fact]
    public void GetClient_vision_profile_uses_VisionModel_deployment()
    {
        var receivedModels = new List<string>();
        var provider = new FakeChatClientProvider(
            AiProviderId.Foundry,
            opts =>
            {
                receivedModels.Add(opts.Model);
                return new FakeChatClient(opts.Model);
            });

        using var factory = CreateFactory(OptionsWithFoundry(), provider);

        _ = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Vision);

        receivedModels.Should().ContainSingle().Which.Should().Be(VisionModel);
    }

    [Fact]
    public void GetClient_caches_chat_and_vision_separately()
    {
        var provider = new FakeChatClientProvider(
            AiProviderId.Foundry,
            opts => new FakeChatClient(opts.Model));

        using var factory = CreateFactory(OptionsWithFoundry(), provider);

        var chat1 = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Chat);
        var chat2 = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Chat);
        var vision1 = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Vision);
        var vision2 = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Vision);

        chat1.Should().BeSameAs(chat2);
        vision1.Should().BeSameAs(vision2);
        chat1.Should().NotBeSameAs(vision1);
        provider.CreateCallCount.Should().Be(2, "chat and vision pipelines must each construct exactly one underlying client");
    }

    [Fact]
    public void GetClient_no_args_resolves_to_chat_profile_of_default_provider()
    {
        var receivedModels = new List<string>();
        var provider = new FakeChatClientProvider(
            AiProviderId.Foundry,
            opts =>
            {
                receivedModels.Add(opts.Model);
                return new FakeChatClient(opts.Model);
            });

        using var factory = CreateFactory(OptionsWithFoundry(), provider);

        var chat = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Chat);
        var defaulted = factory.GetClient();

        defaulted.Should().BeSameAs(chat);
        receivedModels.Should().ContainSingle().Which.Should().Be(ChatModel);
    }

    [Fact]
    public void GetClient_vision_throws_when_VisionModel_missing()
    {
        var provider = new FakeChatClientProvider(
            AiProviderId.Foundry,
            opts => new FakeChatClient(opts.Model));

        using var factory = CreateFactory(OptionsWithFoundry(visionModel: null), provider);

        var act = () => factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Vision);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*VisionModel*");
        provider.CreateCallCount.Should().Be(0, "no client should be constructed when configuration is missing");
    }

    [Fact]
    public async Task DeploymentTaggingChatClient_tags_current_activity_with_deployment_name()
    {
        var inner = new RecordingChatClient();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TestSourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);

        var tagged = new DeploymentTaggingChatClient(inner, VisionModel);
        using var source = new ActivitySource(TestSourceName);
        using var activity = source.StartActivity("test-span")!;
        activity.Should().NotBeNull();

        await tagged.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]);

        activity!.GetTagItem(DeploymentTaggingChatClient.DeploymentTag).Should().Be(VisionModel);
    }

    [Fact]
    public async Task Factory_routes_chat_and_vision_to_distinct_deployment_tags()
    {
        // End-to-end factory-level proof for AB#686: a single factory, two profile
        // requests, two distinct ai.deployment tag values landing on the consumer's
        // Activity.Current. This is the assertion the public XML doc on
        // DeploymentTaggingChatClient promises.
        //
        // The pipeline includes CitationValidatingChatClient which would otherwise
        // reject the empty fake response — bypass it via the safety sentinel since
        // citation validation is orthogonal to the routing/tagging concern under test.
        var provider = new FakeChatClientProvider(
            AiProviderId.Foundry,
            opts => new RecordingChatClient());

        using var factory = CreateFactory(OptionsWithFoundry(), provider);

        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TestSourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        using var source = new ActivitySource(TestSourceName);

        var bypassOptions = new ChatOptions
        {
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [AiSafetyErrorCodes.BypassCitationValidationKey] = true,
            },
        };

        string? chatTag;
        using (var chatActivity = source.StartActivity("chat-span")!)
        {
            chatActivity.Should().NotBeNull();
            var chatClient = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Chat);
            await chatClient.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], bypassOptions);
            chatTag = chatActivity!.GetTagItem(DeploymentTaggingChatClient.DeploymentTag) as string;
        }

        string? visionTag;
        using (var visionActivity = source.StartActivity("vision-span")!)
        {
            visionActivity.Should().NotBeNull();
            var visionClient = factory.GetClient(AiProviderId.Foundry, AiCapabilityProfile.Vision);
            await visionClient.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], bypassOptions);
            visionTag = visionActivity!.GetTagItem(DeploymentTaggingChatClient.DeploymentTag) as string;
        }

        chatTag.Should().Be(ChatModel);
        visionTag.Should().Be(VisionModel);
        chatTag.Should().NotBe(visionTag, "chat and vision must produce distinct ai.deployment tag values");
    }

    private const string TestSourceName = "RajFinancial.Tests.Ai.Vision";

    private sealed class RecordingChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse());

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            System.Linq.AsyncEnumerable.Empty<ChatResponseUpdate>();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
