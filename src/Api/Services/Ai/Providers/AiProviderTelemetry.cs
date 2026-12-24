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
/// <para>
/// That client also runs listeners during the call, unguarded. When one throws, the caller is
/// given the rest of the same <see cref="AiProviderCall"/> without telemetry (AB#1233).
/// Cancellation and fatal errors pass through.
/// </para>
/// </remarks>
internal static class AiProviderTelemetry
{
    // Set by OpenTelemetryChatClient when it starts its span, so an unsampled call, where the
    // current activity is the caller's, records nothing on the caller's span.
    private const string OPERATION_TAG = "gen_ai.operation.name";

    internal static ChatClientBuilder UseProviderTelemetry(
        this ChatClientBuilder builder, string model, ILogger? logger = null) =>
        builder.Use(provider => new CallerFacingChatClient(
            WithLibraryTelemetry(new ProviderFacingChatClient(provider, model), logger ?? NullLogger.Instance),
            provider, model, logger ?? NullLogger.Instance));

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
                var response = await Call(options).GetResponseAsync(cancellationToken).ConfigureAwait(false);
                return new TelemetryChatResponse(response, model);
            }
            catch (Exception error)
            {
                // Any type: Close always throws, and the caller gets this exception back.
                Close(span, error, cancellationToken);
                throw;
            }
        }

        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var span = CallSpan();
            var call = Call(options);
            try
            {
                while (await ObserveAsync(() => call.MoveNextAsync(cancellationToken)).ConfigureAwait(false))
                    yield return new TelemetryChatResponseUpdate(call.Undelivered!, model);
            }
            finally
            {
                if (call.CallerDone)
                {
                    await ObserveAsync(async () =>
                    {
                        await call.CloseAsync().ConfigureAwait(false);
                        return false;
                    }).ConfigureAwait(false);
                }
            }

            async Task<bool> ObserveAsync(Func<Task<bool>> step)
            {
                try
                {
                    return await step().ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    // Any type: Close always throws, and the caller gets this exception back.
                    Close(span, error, cancellationToken);
                    throw;
                }
            }
        }

        private static AiProviderCall Call(ChatOptions? options) => ((TelemetryChatOptions)options!).Call;

        // Taken before the provider runs: its SDK may leave a span of its own current.
        private static Activity? CallSpan() =>
            Activity.Current is { } current && current.GetTagItem(OPERATION_TAG) is not null ? current : null;

        private static void Close(Activity? span, Exception error, CancellationToken cancellationToken)
        {
            span?.RecordExceptionOutcome(error, redactDetails: true, callerToken: cancellationToken);
            throw AiProviderCallException.For(error);
        }
    }

    private sealed class CallerFacingChatClient(
        IChatClient inner, IChatClient provider, string model, ILogger logger) : DelegatingChatClient(inner)
    {
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var call = new AiProviderCall(provider, messages, options);
            try
            {
                await base.GetResponseAsync(messages, new TelemetryChatOptions(options, model, call), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (AiProviderCallException closed)
            {
                Restore(closed);
                throw;
            }
            catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException
                or StackOverflowException or AccessViolationException))
            {
                AiTelemetrySources.Report(logger, error);
            }

            return await call.GetResponseAsync(cancellationToken).ConfigureAwait(false);
        }

        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var call = new AiProviderCall(provider, messages, options);
            var observed = base
                .GetStreamingResponseAsync(messages, new TelemetryChatOptions(options, model, call), cancellationToken)
                .GetAsyncEnumerator(cancellationToken);
            var observing = true;
            try
            {
                while (await MoveNextAsync().ConfigureAwait(false))
                {
                    var update = call.Undelivered!;
                    call.Undelivered = null;
                    yield return update;
                }
            }
            finally
            {
                call.CallerDone = true;
                try
                {
                    await GuardAsync(async () =>
                    {
                        await observed.DisposeAsync().ConfigureAwait(false);
                        return false;
                    }).ConfigureAwait(false);
                }
                finally
                {
                    // Already closed unless a listener kept the telemetry client from doing it.
                    await call.CloseAsync().ConfigureAwait(false);
                }
            }

            async ValueTask<bool> MoveNextAsync()
            {
                if (observing)
                {
                    var more = await GuardAsync(observed.MoveNextAsync).ConfigureAwait(false);
                    if (observing) return more;
                }

                // Telemetry failed: first what it had read but not passed on, then the rest.
                return call.Undelivered is not null
                    || await call.MoveNextAsync(cancellationToken).ConfigureAwait(false);
            }

            async ValueTask<bool> GuardAsync(Func<ValueTask<bool>> step)
            {
                try
                {
                    return await step().ConfigureAwait(false);
                }
                catch (AiProviderCallException closed)
                {
                    Restore(closed);
                    throw;
                }
                catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException
                    or StackOverflowException or AccessViolationException))
                {
                    AiTelemetrySources.Report(logger, error);
                    observing = false;
                }

                return false;
            }
        }

        // Puts the provider's own exception, with its stack trace, back in the caller's hands.
        private static void Restore(AiProviderCallException closed) =>
            ExceptionDispatchInfo.Throw(closed.Original);
    }
}
