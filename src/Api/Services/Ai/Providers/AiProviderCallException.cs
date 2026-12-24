namespace RajFinancial.Api.Services.Ai.Providers;

/// <summary>
/// What the provider span sees in place of a provider's exception: a message from a closed set and
/// a type name from a closed set (the span's <c>error.type</c>). It never leaves the provider
/// pipeline; <see cref="Original"/> is thrown to the caller.
/// </summary>
/// <remarks>
/// <see cref="Original"/> is deliberately not the inner exception, so nothing that formats this
/// one can include the provider's message.
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S3871",
    Justification = "Internal to the provider pipeline; callers get the original exception.")]
internal class AiProviderCallException : Exception
{
    private AiProviderCallException(Exception original, string description)
        : base(description) => Original = original;

    internal Exception Original { get; }

    internal static AiProviderCallException For(Exception original) => original switch
    {
        TimeoutException or OperationCanceledException { InnerException: TimeoutException } => new TimedOutException(original),
        OperationCanceledException => new CanceledException(original),
        HttpRequestException or System.ClientModel.ClientResultException => new RequestFailedException(original),
        _ => new AiProviderCallException(original, "The AI provider call failed."),
    };

    private sealed class RequestFailedException(Exception original)
        : AiProviderCallException(original, "The AI provider request failed.");

    private sealed class TimedOutException(Exception original)
        : AiProviderCallException(original, "The AI provider call timed out.");

    private sealed class CanceledException(Exception original)
        : AiProviderCallException(original, "The AI provider call was canceled.");
}
