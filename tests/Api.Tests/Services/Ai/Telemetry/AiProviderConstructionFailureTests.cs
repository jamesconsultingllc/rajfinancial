using System.Diagnostics;
using System.Diagnostics.Metrics;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Services.Ai.Providers;
using RajFinancial.Api.Tests.Observability;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Telemetry;

/// <summary>
/// AB#1233: a listener that fails as Microsoft.Extensions.AI creates its own instruments does not
/// stop a provider client from being built.
/// </summary>
[Collection(nameof(AiTelemetryListenerFailureCollection))]
public sealed class AiProviderConstructionFailureTests
{
    private static readonly AiProviderOptions Options = new() { Model = "synthetic-model" };

    [Theory]
    [InlineData(AiProviderId.Anthropic)]
    [InlineData(AiProviderId.Foundry)]
    [InlineData(AiProviderId.Ollama)]
    public async Task A_listener_failing_on_the_library_instruments_leaves_a_working_client(AiProviderId provider)
    {
        var telemetry = new TelemetryTestScope();
        var published = 0;
        var armed = false;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, _) =>
        {
            if (!armed || !telemetry.IsCurrent || !instrument.Name.StartsWith("gen_ai.", StringComparison.Ordinal)) return;
            published++;
            throw new InvalidOperationException("synthetic listener failure");
        };
        listener.Start();
        armed = true;
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var inner = new Mock<IChatClient>();
        inner.Setup(c => c.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "synthetic answer")));

        using var client = Build(provider, inner.Object, logger.Object);
        var response = await client.GetResponseAsync("synthetic question");

        response.Text.Should().Be("synthetic answer");
        published.Should().BePositive("otherwise nothing was tested");
        var entry = logger.Invocations.Should().ContainSingle(i => i.Method.Name == nameof(ILogger.Log)).Which;
        entry.Arguments[2]!.ToString().Should().Contain(typeof(InvalidOperationException).FullName)
            .And.NotContain("synthetic listener failure");
    }

    [Theory]
    [InlineData(AiProviderId.Anthropic)]
    [InlineData(AiProviderId.Foundry)]
    [InlineData(AiProviderId.Ollama)]
    public void A_build_that_fails_disposes_the_provider_client(AiProviderId provider)
    {
        var telemetry = new TelemetryTestScope();
        var armed = false;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, _) =>
        {
            if (armed && telemetry.IsCurrent && instrument.Name.StartsWith("gen_ai.", StringComparison.Ordinal))
                throw new OperationCanceledException("synthetic cancellation");
        };
        listener.Start();
        armed = true;
        var inner = new Mock<IChatClient>();

        var build = () => Build(provider, inner.Object, Mock.Of<ILogger>());

        build.Should().Throw<OperationCanceledException>();
        inner.Verify(c => c.Dispose(), Times.Once);
    }

    private static IChatClient Build(AiProviderId provider, IChatClient inner, ILogger logger) => provider switch
    {
        AiProviderId.Anthropic => AnthropicChatClientProvider.BuildPipeline(inner, Options, logger),
        AiProviderId.Foundry => FoundryChatClientProvider.BuildPipeline(inner, Options, logger),
        _ => OllamaChatClientProvider.BuildPipeline(inner, Options, logger),
    };
}
