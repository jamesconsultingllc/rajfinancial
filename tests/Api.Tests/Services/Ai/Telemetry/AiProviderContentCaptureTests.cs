using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Providers;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Telemetry;

// Sets a process-wide environment variable, so nothing runs beside it.
[CollectionDefinition(nameof(ContentCaptureEnvironmentCollection), DisableParallelization = true)]
public sealed class ContentCaptureEnvironmentCollection;

/// <summary>AB#1215: prompts and answers stay off provider spans whatever the environment says.</summary>
[Collection(nameof(ContentCaptureEnvironmentCollection))]
public sealed class AiProviderContentCaptureTests
{
    private const string VARIABLE = "OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT";
    private const string LIBRARY = "Microsoft.Extensions.AI";
    private const string MARKER = "synthetic-conversation-text";

    [Fact]
    public async Task The_environment_cannot_turn_on_content_capture()
    {
        var before = Environment.GetEnvironmentVariable(VARIABLE);
        // The default is read once per loaded copy of Microsoft.Extensions.AI, so load a fresh one.
        var isolated = new FreshLibraryContext();
        try
        {
            Environment.SetEnvironmentVariable(VARIABLE, "true");
            var api = isolated.LoadFromAssemblyPath(typeof(AnthropicChatClientProvider).Assembly.Location);
            var options = new AiProviderOptions { Model = "synthetic-model" };
            var build = api.GetType(typeof(AnthropicChatClientProvider).FullName!, true)!
                .GetMethod("BuildPipeline", BindingFlags.Static | BindingFlags.NonPublic)!;

            var recorded = new List<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == ObservabilityDomains.Ai,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = activity =>
                {
                    lock (recorded) recorded.Add(activity);
                },
            };
            ActivitySource.AddActivityListener(listener);
            using var parent = new Activity("content-capture-test").Start();

            using var client = (IChatClient)build.Invoke(null, [new EchoChatClient(), options, null])!;
            await client.GetResponseAsync(MARKER);

            isolated.Assemblies.Select(a => a.GetName().Name).Should().Contain(LIBRARY);
            var span = recorded.Should().ContainSingle(a => a.TraceId == parent.TraceId).Which;
            span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}").Should().OnlyContain(tag => !tag.Contains(MARKER));
        }
        finally
        {
            Environment.SetEnvironmentVariable(VARIABLE, before);
            isolated.Unload();
        }
    }

    // Its own copies of the API and of Microsoft.Extensions.AI; everything else is shared.
    private sealed class FreshLibraryContext() : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName) => assemblyName.Name == LIBRARY
            ? LoadFromAssemblyPath(typeof(ChatClientBuilder).Assembly.Location)
            : null;
    }

    private sealed class EchoChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, MARKER)));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
