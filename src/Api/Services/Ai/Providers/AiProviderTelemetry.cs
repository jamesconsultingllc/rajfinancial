using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai.Telemetry;

namespace RajFinancial.Api.Services.Ai.Providers;

/// <summary>
/// The one way a provider pipeline adds OpenTelemetry (AB#1215).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="OpenTelemetryChatClient"/> puts text it is given on spans and metrics, whatever its
/// sensitive-data setting: an exception's message, and a response's model, ID and finish reason.
/// A provider's text can hold request content, so that client only ever sees stand-ins: an
/// <see cref="AiProviderCallException"/> and the types in <c>AiTelemetryStandIns.cs</c>
/// (ADR 0003). The caller and the provider still get each other's own objects.
/// </para>
/// <para>
/// <c>caller -&gt; restore originals -&gt; OpenTelemetry -&gt; stand-ins -&gt; provider</c>
/// </para>
/// </remarks>
internal static class AiProviderTelemetry
{
    // Set by OpenTelemetryChatClient when it starts its span, so an unsampled call, where the
    // current activity is the caller's, records nothing on the caller's span.
    private const string OPERATION_TAG = "gen_ai.operation.name";

    internal static ChatClientBuilder UseProviderTelemetry(
        this ChatClientBuilder builder, string model, ILogger? logger = null) =>
        builder
            .Use(inner => new CallerFacingChatClient(inner, model))
            .Use(inner => WithLibraryTelemetry(inner, logger ?? NullLogger.Instance))
            .Use(inner => new ProviderFacingChatClient(inner, model));

    /// <summary>Builds the pipeline, disposing the provider's client if that fails.</summary>
    internal static IChatClient BuildOrDispose(this ChatClientBuilder builder, IChatClient inner)
    {
        try
        {
            return builder.Build();
        }
        catch
        {
            inner.Dispose();
            throw;
        }
    }

    // OpenTelemetryChatClient creates its source, meter and histograms as it is constructed, which
    // publishes them to listeners. One that throws costs the library's telemetry, not the client.
    private static IChatClient WithLibraryTelemetry(IChatClient inner, ILogger logger)
    {
        try
        {
            return new ChatClientBuilder(inner)
                .UseOpenTelemetry(
                    loggerFactory: null,
                    sourceName: ObservabilityDomains.Ai,
                    // Set here, this overrides OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT.
                    configure: telemetry => telemetry.EnableSensitiveData = false)
                .Build();
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException
            or StackOverflowException or AccessViolationException))
        {
            AiTelemetrySources.Report(logger, error);
            return inner;
        }
    }

    /// <summary>
    /// Passes a stream through, mapping each update. Everything that can throw (opening,
    /// advancing, reading and disposing) is caught, and <paramref name="fail"/> is called once,
    /// with the first failure, after the source has been disposed. It must throw.
    /// </summary>
    private static async IAsyncEnumerable<ChatResponseUpdate> RelayAsync(
        Func<IAsyncEnumerable<ChatResponseUpdate>> open,
        Func<ChatResponseUpdate, ChatResponseUpdate> map,
        Action<Exception> fail,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        IAsyncEnumerator<ChatResponseUpdate>? updates = null;
        Exception? failure = null;
        try
        {
            try
            {
                updates = open().GetAsyncEnumerator(cancellationToken);
            }
            catch (Exception error)
            {
                failure = error;
            }

            while (updates is not null)
            {
                ChatResponseUpdate next;
                try
                {
                    if (!await updates.MoveNextAsync().ConfigureAwait(false))
                        break;

                    next = map(updates.Current);
                }
                catch (Exception error)
                {
                    failure = error;
                    break;
                }

                yield return next;
            }
        }
        finally
        {
            await SettleAsync(updates, failure, fail).ConfigureAwait(false);
        }
    }

    private static async ValueTask SettleAsync(
        IAsyncEnumerator<ChatResponseUpdate>? updates, Exception? failure, Action<Exception> fail)
    {
        if (updates is not null)
        {
            try
            {
                await updates.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                failure ??= error;
            }
        }

        if (failure is not null)
            fail(failure);
    }

    private sealed class ProviderFacingChatClient(IChatClient inner, string model) : DelegatingChatClient(inner)
    {
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var span = CallSpan();
            try
            {
                var response = await base
                    .GetResponseAsync(messages, Original(options), cancellationToken)
                    .ConfigureAwait(false);
                return new TelemetryChatResponse(response, model);
            }
            catch (Exception error)
            {
                Close(span, error, cancellationToken);
                throw;
            }
        }

        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var span = CallSpan();
            return RelayAsync(
                () => base.GetStreamingResponseAsync(messages, Original(options), cancellationToken),
                update => new TelemetryChatResponseUpdate(update, model),
                error => Close(span, error, cancellationToken),
                cancellationToken);
        }

        private static ChatOptions? Original(ChatOptions? options) =>
            options is TelemetryChatOptions standIn ? standIn.Original : options;

        // Taken before the provider runs: its SDK may leave a span of its own current.
        private static Activity? CallSpan() =>
            Activity.Current is { } current && current.GetTagItem(OPERATION_TAG) is not null ? current : null;

        private static void Close(Activity? span, Exception error, CancellationToken cancellationToken)
        {
            span?.RecordExceptionOutcome(error, redactDetails: true, callerToken: cancellationToken);
            throw AiProviderCallException.For(error);
        }
    }

    private sealed class CallerFacingChatClient(IChatClient inner, string model) : DelegatingChatClient(inner)
    {
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var response = await base
                    .GetResponseAsync(messages, new TelemetryChatOptions(options, model), cancellationToken)
                    .ConfigureAwait(false);
                return response is TelemetryChatResponse standIn ? standIn.Original : response;
            }
            catch (AiProviderCallException closed)
            {
                Restore(closed);
                throw;
            }
        }

        public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            RelayAsync(
                () => base.GetStreamingResponseAsync(
                    messages, new TelemetryChatOptions(options, model), cancellationToken),
                update => update is TelemetryChatResponseUpdate standIn ? standIn.Original : update,
                Restore,
                cancellationToken);

        // Puts the provider's own exception, with its stack trace, back in the caller's hands.
        private static void Restore(Exception error)
        {
            if (error is AiProviderCallException closed)
                ExceptionDispatchInfo.Throw(closed.Original);

            ExceptionDispatchInfo.Throw(error);
        }
    }
}
