using Microsoft.Extensions.Logging;
namespace RajFinancial.Api.Observability;

/// <summary>
///     Stands between every <see cref="ILogger"/> in the worker and the log sinks, so an exception
///     reaches them only as a <see cref="RedactedException"/> (AB#1320). This covers library logs
///     too, which can format an exception's text into their own message values.
/// </summary>
/// <remarks>
///     A sink that maps the exception object itself, as the Azure Monitor exporter does, sees the
///     wrapper's type, no stack frames and one problem ID for all of them. The original type and the
///     redacted stack text are therefore also added as the <c>exception.type</c> and
///     <c>exception.stacktrace</c> values (ADR 0003).
///     <para>
///     Only entries that carry an exception, as the exception argument or as a value, are rewritten.
///     Text copied out of an exception into an entry without it cannot be recognised here.
///     </para>
/// </remarks>
internal sealed class RedactingLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    private const string REDACTED = "[redacted]";
    private const string TYPE_KEY = "exception.type";
    private const string STACK_TRACE_KEY = "exception.stacktrace";

    // A shorter message can also be an ordinary word, so the whole value goes instead.
    private const int MIN_REPLACEABLE_LENGTH = 8;

    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

    public ILogger CreateLogger(string categoryName) => new RedactingLogger(inner.CreateLogger(categoryName));

    public void Dispose() => inner.Dispose();

    private sealed class RedactingLogger(ILogger inner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!inner.IsEnabled(logLevel))
                return;

            var values = state as IReadOnlyList<KeyValuePair<string, object?>>;
            var errors = new List<Exception>();
            if (exception is not null)
                errors.Add(exception);
            if (values is not null)
                errors.AddRange(values.Select(v => v.Value).OfType<Exception>());

            if (errors.Count == 0)
            {
                inner.Log(logLevel, eventId, state, exception, formatter);
                return;
            }

            var texts = Texts(errors);
            // The template is scrubbed too: an interpolated message puts the text there.
            var safeValues = values?.Select(v => KeyValuePair.Create(v.Key, Scrub(v.Value, texts))).ToList() ?? [];
            var message = Scrub(formatter(state, exception), texts);
            var redacted = exception is null ? null : RedactedException.From(exception);
            if (redacted is not null)
            {
                safeValues.Add(new(TYPE_KEY, exception!.GetType().FullName));
                safeValues.Add(new(STACK_TRACE_KEY, redacted.ToString()));
            }

            inner.Log<IReadOnlyList<KeyValuePair<string, object?>>>(logLevel, eventId,
                new RedactedState(safeValues, message), redacted,
                static (state, _) => state.ToString()!);
        }

        // Every text an entry could have copied from these exceptions, longest first.
        private static List<string> Texts(List<Exception> errors)
        {
            var texts = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Queue<Exception>(errors);
            for (var seen = 0; seen < 50 && pending.TryDequeue(out var error); seen++)
            {
                texts.Add(error.ToString());
                texts.Add(error.Message);
                texts.Add(LogText.Sanitize(error.Message));
                foreach (var next in RedactedException.Inner(error))
                    pending.Enqueue(next);
            }

            texts.Remove(string.Empty);
            return [.. texts.OrderByDescending(text => text.Length)];
        }

        private static object? Scrub(object? value, List<string> texts) => value switch
        {
            Exception error => RedactedException.From(error),
            string text => Scrub(text, texts),
            _ => value,
        };

        private static string Scrub(string value, List<string> texts)
        {
            foreach (var text in texts.Where(text => value.Contains(text, StringComparison.Ordinal)))
            {
                if (text.Length < MIN_REPLACEABLE_LENGTH)
                    return REDACTED;

                value = value.Replace(text, REDACTED, StringComparison.Ordinal);
            }

            return value;
        }
    }

    private sealed class RedactedState(List<KeyValuePair<string, object?>> values, string message)
        : IReadOnlyList<KeyValuePair<string, object?>>
    {
        public int Count => values.Count;

        public KeyValuePair<string, object?> this[int index] => values[index];

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => values.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public override string ToString() => message;
    }
}
