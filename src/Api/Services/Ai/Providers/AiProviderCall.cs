using Microsoft.Extensions.AI;

namespace RajFinancial.Api.Services.Ai.Providers;

/// <summary>
/// One call to a provider, held outside the library's telemetry client. If a listener makes that
/// client fail, the caller takes the same call on from here, so the provider is never asked twice
/// (AB#1233).
/// </summary>
/// <remarks>Used by one caller at a time, as a stream is.</remarks>
internal sealed class AiProviderCall(IChatClient provider, IEnumerable<ChatMessage> messages, ChatOptions? options)
{
    private Task<ChatResponse>? response;
    private IAsyncEnumerator<ChatResponseUpdate>? updates;
    private Task<bool>? read;
    private Task? closed;

    /// <summary>The update read last, until the caller has been given it.</summary>
    internal ChatResponseUpdate? Undelivered { get; set; }

    /// <summary>
    /// Whether the caller has finished with the stream. Until then, a telemetry client that closes
    /// the stream has failed, and the stream stays open for the caller.
    /// </summary>
    internal bool CallerDone { get; set; }

    /// <summary>Sends the request, or returns the outcome of having sent it.</summary>
    internal Task<ChatResponse> GetResponseAsync(CancellationToken cancellationToken) =>
        response ??= SendAsync(cancellationToken);

    /// <summary>
    /// Reads the next update into <see cref="Undelivered"/>, opening the stream if need be. The
    /// stream is closed at its end or first failure, and later reads repeat that outcome.
    /// </summary>
    internal Task<bool> MoveNextAsync(CancellationToken cancellationToken)
    {
        if (read is null || closed is null)
            read = ReadAsync(cancellationToken);

        return read;
    }

    /// <summary>Closes the stream, or returns the outcome of having closed it.</summary>
    internal Task CloseAsync() => closed ??= DisposeUpdatesAsync();

    // Async, so that a provider that throws before returning a task is remembered too.
    private async Task<ChatResponse> SendAsync(CancellationToken cancellationToken) =>
        await provider.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);

    private async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            updates ??= provider.GetStreamingResponseAsync(messages, options, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);
            if (await updates.MoveNextAsync().ConfigureAwait(false))
            {
                Undelivered = updates.Current;
                return true;
            }
        }
        catch
        {
            // The first failure is the one to report, so one from closing is dropped.
            closed = Task.CompletedTask;
            await DisposeUpdatesAsync().ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }

        await CloseAsync().ConfigureAwait(false);
        return false;
    }

    private async Task DisposeUpdatesAsync()
    {
        if (updates is not null)
            await updates.DisposeAsync().ConfigureAwait(false);
    }
}
