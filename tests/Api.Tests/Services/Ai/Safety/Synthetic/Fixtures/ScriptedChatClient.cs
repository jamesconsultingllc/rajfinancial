using Microsoft.Extensions.AI;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;

/// <summary>
/// Programmable <see cref="IChatClient"/> for scenario (b). Each call dequeues
/// the next pre-canned response text and records the (messages, options)
/// tuple for later assertion.
/// </summary>
/// <remarks>
/// <para>
/// Modeled on <c>SequenceStubChatClient</c> in
/// <c>CitationValidatingChatClientRetryTests.cs</c>; promoted to a shared
/// fixture so the synthetic-test suite can grow additional scenarios that
/// need scripted responses without re-implementing this scaffold.
/// </para>
/// <para>
/// <b>Over-invocation guard:</b> if the response queue is empty when
/// <see cref="GetResponseAsync"/> is called, the client throws — this catches
/// regressions where a retry loop runs more times than the test scripted.
/// </para>
/// <para>
/// <b>Streaming:</b> <see cref="GetStreamingResponseAsync"/> throws
/// <see cref="NotSupportedException"/>. Synthetic tests never need streaming;
/// the citation-validation decorator rejects streaming fail-closed before it
/// reaches the inner client anyway.
/// </para>
/// </remarks>
internal sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<string> _responses;

    internal ScriptedChatClient(params string[] responses)
    {
        _responses = new Queue<string>(responses);
    }

    /// <summary>
    /// Captured per-call snapshot of the messages + options the decorator
    /// passed to this client. Exposed so scenario (b) can assert on the
    /// retry loop's prompt construction.
    /// </summary>
    internal List<(IList<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        // Materialize so the captured copy is stable even if the caller
        // passed a single-shot enumerable (e.g., a LINQ projection).
        var snapshot = messages as IList<ChatMessage> ?? [.. messages];
        Calls.Add((snapshot, options));

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException(
                "ScriptedChatClient: response queue exhausted. The decorator " +
                "called GetResponseAsync more times than the test scripted.");
        }

        var text = _responses.Dequeue();
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            "ScriptedChatClient does not support streaming. Citation validation " +
            "rejects streaming fail-closed; synthetic tests should never hit this path.");

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() { }
}
