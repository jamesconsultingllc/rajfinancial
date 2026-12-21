using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;

namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
///     The ASP.NET Core response an invocation is writing, as <see cref="ExceptionMiddleware" />
///     sees it before it writes an error response.
/// </summary>
/// <remarks>
///     Under <c>ConfigureFunctionsWebApplication</c>, <c>HttpRequestData.CreateResponse()</c> wraps
///     the single <see cref="HttpContext.Response" /> of the request, so the status, headers (for
///     example <c>Set-Cookie</c>) and buffered body a function set before it threw are still there
///     when the error response is built. Outside that integration (unit tests, the classic gRPC
///     model) there is no <see cref="HttpContext" /> and every call here is a no-op.
/// </remarks>
internal static class PendingHttpResponse
{
    /// <summary>
    ///     Returns <c>true</c> when the response's headers have already been sent, so no error
    ///     response can replace it.
    /// </summary>
    public static bool HasStarted(FunctionContext context) =>
        context.GetHttpContext()?.Response.HasStarted == true;

    /// <summary>
    ///     Resets the status, headers and buffered body the function left on the response.
    /// </summary>
    /// <exception cref="InvalidOperationException">The response has already started.</exception>
    public static void Clear(FunctionContext context) =>
        context.GetHttpContext()?.Response.Clear();
}
