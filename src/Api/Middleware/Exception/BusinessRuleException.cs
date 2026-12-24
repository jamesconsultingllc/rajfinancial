namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
/// Exception thrown when a business rule is violated.
/// </summary>
public class BusinessRuleException(string errorCode, string message) : System.Exception(message)
{
    public string ErrorCode { get; } = errorCode;

    /// <summary>
    /// What the client is told. It is <see cref="System.Exception.Message"/> unless an exception keeps
    /// more in its message than a client may see.
    /// </summary>
    public virtual string ClientMessage => Message;
}