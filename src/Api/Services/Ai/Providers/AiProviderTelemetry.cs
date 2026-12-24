using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.AI;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Observability;

namespace RajFinancial.Api.Services.Ai.Providers;

/// <summary>
/// The one way a provider pipeline adds OpenTelemetry (AB#1215).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="OpenTelemetryChatClient"/> uses an exception's message as its span's status
/// description, whatever its sensitive-data setting. A provider's message can hold request
/// content, so that client only ever sees an <see cref="AiProviderCallException"/>, whose message
/// comes from a closed set (ADR 0003). The caller still gets the provider's own exception.
/// </para>
/// <para>
/// <c>caller -&gt; restore original -&gt; OpenTelemetry -&gt; replace with closed set -&gt; provider</c>
/// </para>
/// </remarks>
internal static class AiProviderTelemetry
{
    // Set by OpenTelemetryChatClient when it starts its span, so an unsampled call, where the
    // current activity is the caller's, records nothing on the caller's span.
    private const string OPERATION_TAG = "gen_ai.operation.name";

    internal static ChatClientBuilder UseProviderTelemetry(this ChatClientBuilder builder) =>
        builder
            .Use(inner => new RestoreOriginalChatClient(inner))
            .UseOpenTelemetry(loggerFactory: null, sourceName: ObservabilityDomains.Ai)
            .Use(inner => new CloseDescriptionChatClient(inner));

    private class ObservingChatClient(IChatClient inner, Action<Exception, CancellationToken> onFailure)
        : DelegatingChatClient(inner)
    {
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                onFailure(error, cancellationToken);
                throw;
            }
        }

        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            ObserveAsync(() => base.GetStreamingResponseAsync(messages, options, cancellationToken),
                onFailure, cancellationToken);

        // onFailure may throw a replacement; if it returns, the failure propagates unchanged.
        [SuppressMessage("Reliability", "CA2007", Justification = "The enumerator is disposed with ConfigureAwait below.")]
        private static async IAsyncEnumerable<ChatResponseUpdate> ObserveAsync(
            Func<IAsyncEnumerable<ChatResponseUpdate>> open,
            Action<Exception, CancellationToken> onFailure,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            IAsyncEnumerator<ChatResponseUpdate> updates;
            try
            {
                updates = open().GetAsyncEnumerator(cancellationToken);
            }
            catch (Exception error)
            {
                onFailure(error, cancellationToken);
                throw;
            }

            try
            {
                while (true)
                {
                    try
                    {
                        if (!await updates.MoveNextAsync().ConfigureAwait(false))
                            break;
                    }
                    catch (Exception error)
                    {
                        onFailure(error, cancellationToken);
                        throw;
                    }

                    yield return updates.Current;
                }
            }
            finally
            {
                await DisposeAsync(updates, onFailure, cancellationToken).ConfigureAwait(false);
            }
        }

        private static async ValueTask DisposeAsync(
            IAsyncEnumerator<ChatResponseUpdate> updates,
            Action<Exception, CancellationToken> onFailure,
            CancellationToken cancellationToken)
        {
            try
            {
                await updates.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                onFailure(error, cancellationToken);
                throw;
            }
        }
    }

    private sealed class CloseDescriptionChatClient(IChatClient inner) : ObservingChatClient(inner, Close)
    {
        private static void Close(Exception error, CancellationToken cancellationToken)
        {
            var activity = Activity.Current;
            if (activity?.GetTagItem(OPERATION_TAG) is not null)
                activity.RecordExceptionOutcome(error, redactDetails: true, callerToken: cancellationToken);

            throw AiProviderCallException.For(error);
        }
    }

    private sealed class RestoreOriginalChatClient(IChatClient inner) : ObservingChatClient(inner, Restore)
    {
        private static void Restore(Exception error, CancellationToken cancellationToken)
        {
            if (error is AiProviderCallException closed)
                ExceptionDispatchInfo.Throw(closed.Original);
        }
    }
}
