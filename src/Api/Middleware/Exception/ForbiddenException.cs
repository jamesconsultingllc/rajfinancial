namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
/// Exception thrown when the user lacks permission for the requested action.
/// </summary>
/// <remarks>
/// The message and any <paramref name="innerException"/> are logged but never sent: the client
/// always receives the fixed text in <see cref="ClientErrorMessages"/>.
/// </remarks>
/// <param name="message">Why access was refused, for the logs.</param>
/// <param name="innerException">The exception that caused the refusal, if any; logged, never sent.</param>
public class ForbiddenException(string message = "Access denied", System.Exception? innerException = null)
    : System.Exception(message, innerException);