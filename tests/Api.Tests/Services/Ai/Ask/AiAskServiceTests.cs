using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Ask;

/// <summary>
/// Unit tests for <see cref="AiAskService"/> (B2 PR-A3.5, AB#654).
/// Uses a stub <see cref="IChatClient"/> and mocked <see cref="IChatClientFactory"/>
/// so the service's contract with the (already-tested) citation decorator is
/// exercised without instantiating the full pipeline.
/// </summary>
public class AiAskServiceTests
{
    private const string ValidJson = """
        {
          "answer": "Your balance is 100 USD.",
          "question": "What is my balance?",
          "citations": [
            { "sourceId": "acct-1", "sourceLabel": "Checking", "value": 100, "currencyCode": "USD" }
          ]
        }
        """;

    private sealed class StubChatClient : IChatClient
    {
        public string ResponseText { get; init; } = string.Empty;
        public CancellationToken LastCancellationToken { get; private set; }
        public IEnumerable<ChatMessage>? LastMessages { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastMessages = messages.ToList();
            LastCancellationToken = cancellationToken;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, ResponseText)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private static (AiAskService service, StubChatClient client) CreateService(string responseText)
    {
        var client = new StubChatClient { ResponseText = responseText };
        var factory = new Mock<IChatClientFactory>();
        factory.Setup(f => f.GetClient()).Returns(client);

        var service = new AiAskService(factory.Object, NullLogger<AiAskService>.Instance);
        return (service, client);
    }

    [Fact]
    public async Task AskAsync_with_valid_json_returns_deserialized_dto()
    {
        var (service, _) = CreateService(ValidJson);
        var request = new AiAskRequest { Question = "What is my balance?" };

        var result = await service.AskAsync(request, CancellationToken.None);

        result.Should().NotBeNull();
        result.Answer.Should().Be("Your balance is 100 USD.");
        result.Question.Should().Be("What is my balance?");
        result.Citations.Should().HaveCount(1);
        result.Citations[0].Value.Should().Be(100m);
        result.Citations[0].CurrencyCode.Should().Be("USD");
    }

    [Fact]
    public async Task AskAsync_strips_code_fence_and_parses()
    {
        var fenced = $"```json\n{ValidJson}\n```";
        var (service, _) = CreateService(fenced);
        var request = new AiAskRequest { Question = "What is my balance?" };

        var result = await service.AskAsync(request, CancellationToken.None);

        result.Citations.Should().HaveCount(1);
    }

    [Fact]
    public async Task AskAsync_with_empty_response_throws_invariant_violation()
    {
        var (service, _) = CreateService(string.Empty);
        var request = new AiAskRequest { Question = "Q?" };

        var act = () => service.AskAsync(request, CancellationToken.None);

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.CitationValidationFailed);
    }

    [Fact]
    public async Task AskAsync_with_whitespace_response_throws_invariant_violation()
    {
        var (service, _) = CreateService("   \r\n\t  ");
        var request = new AiAskRequest { Question = "Q?" };

        var act = () => service.AskAsync(request, CancellationToken.None);

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.CitationValidationFailed);
    }

    [Fact]
    public async Task AskAsync_with_malformed_json_throws_invariant_violation()
    {
        var (service, _) = CreateService("{ this is not valid json");
        var request = new AiAskRequest { Question = "Q?" };

        var act = () => service.AskAsync(request, CancellationToken.None);

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.CitationValidationFailed);
    }

    [Fact]
    public async Task AskAsync_with_literal_null_json_throws_invariant_violation()
    {
        var (service, _) = CreateService("null");
        var request = new AiAskRequest { Question = "Q?" };

        var act = () => service.AskAsync(request, CancellationToken.None);

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.CitationValidationFailed);
    }

    [Fact]
    public async Task AskAsync_with_null_request_throws_argument_null()
    {
        var (service, _) = CreateService(ValidJson);

        var act = () => service.AskAsync(null!, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task AskAsync_propagates_cancellation_token_to_chat_client()
    {
        var (service, client) = CreateService(ValidJson);
        using var cts = new CancellationTokenSource();
        var request = new AiAskRequest { Question = "Q?" };

        await service.AskAsync(request, cts.Token);

        client.LastCancellationToken.Should().Be(cts.Token);
    }

    [Fact]
    public async Task AskAsync_sends_system_prompt_and_user_question_to_chat_client()
    {
        var (service, client) = CreateService(ValidJson);
        var request = new AiAskRequest { Question = "What is my net worth?" };

        await service.AskAsync(request, CancellationToken.None);

        client.LastMessages.Should().NotBeNull();
        var messages = client.LastMessages!.ToList();
        messages.Should().HaveCount(2);
        messages[0].Role.Should().Be(ChatRole.System);
        messages[1].Role.Should().Be(ChatRole.User);
        messages[1].Text.Should().Be("What is my net worth?");
    }

    [Fact]
    public async Task AskAsync_does_NOT_set_bypass_citation_validation_flag()
    {
        // Architectural guard: AiAskService must never opt out of citation
        // validation. We verify by capturing the ChatOptions passed to the
        // chat client and asserting the bypass key is absent.
        ChatOptions? capturedOptions = null;
        var capturingClient = new Mock<IChatClient>();
        capturingClient
            .Setup(c => c.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken>(
                (_, opts, _) => capturedOptions = opts)
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, ValidJson)));

        var factory = new Mock<IChatClientFactory>();
        factory.Setup(f => f.GetClient()).Returns(capturingClient.Object);
        var service = new AiAskService(factory.Object, NullLogger<AiAskService>.Instance);

        await service.AskAsync(new AiAskRequest { Question = "Q?" }, CancellationToken.None);

        capturedOptions.Should().NotBeNull();
        var bypassPresent = capturedOptions!.AdditionalProperties is not null
            && capturedOptions.AdditionalProperties.ContainsKey(AiSafetyErrorCodes.BypassCitationValidationKey);
        bypassPresent.Should().BeFalse(
            "AiAskService must never bypass citation validation");
    }
}
