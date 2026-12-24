using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Azure;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;

namespace RajFinancial.Api.Observability;

/// <summary>
///     What spans and logs get in place of an exception (AB#1320): its type, a stable error code and
///     the stack frames, for it and every exception inside it. Never a message or anything from
///     <see cref="Exception.Data"/>, which can hold provider, prompt, tool or user text.
/// </summary>
/// <remarks>
///     The frames are read from the runtime's stack trace, not <see cref="Exception.StackTrace"/>, which
///     an exception can override with any text.
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S3871",
    Justification = "Handed to log sinks only; never thrown.")]
internal sealed partial class RedactedException : Exception
{
    private const int MAX_DEPTH = 8;
    private const int MAX_EXCEPTIONS = 20;

    private readonly string description;
    private readonly string frames;

    private RedactedException(Exception original)
        : base(Summary(original))
    {
        frames = Frames(original);
        var text = new StringBuilder();
        var remaining = MAX_EXCEPTIONS;
        Describe(text, original, 0, ref remaining);
        description = text.ToString().TrimEnd();
    }

    public override string StackTrace => frames;

    public override string ToString() => description;

    internal static RedactedException From(Exception error) => error as RedactedException ?? new(error);

    private static string Summary(Exception error)
    {
        var type = error.GetType().FullName ?? error.GetType().Name;
        var code = Code(error);
        return code is null ? type : $"{type} ({code})";
    }

    // Codes are identifiers chosen by this application or a service. Anything else is left out.
    private static string? Code(Exception error)
    {
        var code = error switch
        {
            NotFoundException notFound => notFound.ErrorCode,
            ConflictException conflict => conflict.ErrorCode,
            BusinessRuleException rule => rule.ErrorCode,
            ValidationException validation => validation.LogCode ?? validation.ErrorCode,
            PreconditionException precondition => precondition.ErrorCode,
            RequestFailedException request => $"{request.Status}_{request.ErrorCode}",
            HttpRequestException { StatusCode: { } status } => $"HTTP_{(int)status}",
            System.ClientModel.ClientResultException result => $"HTTP_{result.Status}",
            _ => null,
        };
        return code is not null && Identifier().IsMatch(code) ? code : null;
    }

    private static string Frames(Exception error) => new StackTrace(error, fNeedFileInfo: false).ToString().TrimEnd();

    private static void Describe(StringBuilder text, Exception error, int depth, ref int remaining)
    {
        if (depth >= MAX_DEPTH || remaining-- <= 0)
        {
            text.AppendLine("(more inner exceptions left out)");
            return;
        }

        if (depth > 0)
            text.Append(" ---> ");
        text.AppendLine(Summary(error));
        var trace = Frames(error);
        if (trace.Length > 0)
            text.AppendLine(trace);

        foreach (var next in Inner(error))
            Describe(text, next, depth + 1, ref remaining);
    }

    internal static IEnumerable<Exception> Inner(Exception error)
    {
        if (error is AggregateException aggregate)
            return aggregate.InnerExceptions;

        return error.InnerException is { } single ? [single] : [];
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.-]{1,80}\z")]
    private static partial Regex Identifier();
}
