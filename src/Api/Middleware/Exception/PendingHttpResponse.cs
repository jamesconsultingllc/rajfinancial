using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;

namespace RajFinancial.Api.Middleware.Exception;

/// <summary>
///     The ASP.NET Core response an invocation is writing, as <see cref="ExceptionMiddleware" />
///     sees it before it writes an error response.
/// </summary>
/// <remarks>
///     <para>
///     Under <c>ConfigureFunctionsWebApplication</c>, <c>HttpRequestData.CreateResponse()</c> wraps
///     the single <see cref="HttpContext.Response" /> of the request, so the status and headers
///     (for example <c>Set-Cookie</c>) a function set before it threw are still there when the
///     error response is built, and <see cref="Clear" /> removes them. A body byte cannot be
///     cleared: under Kestrel the first body write sends the headers and starts the response,
///     after which <see cref="HasStarted" /> is <c>true</c> and the error is rethrown instead.
///     Outside that integration (unit tests, the classic gRPC model) there is no
///     <see cref="HttpContext" /> and every call here is a no-op.
///     </para>
///     <para>
///     <see cref="Clear" /> removes every header, including any that other middleware set before
///     the function ran. Middleware that must put a header on every response, error responses
///     included (for example security or correlation headers), has to add it in
///     <c>HttpResponse.OnStarting</c>, which runs after the error response is built.
///     </para>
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
    ///     The status of a response that has started, which can no longer change; otherwise
    ///     <c>null</c>.
    /// </summary>
    public static int? StartedStatusCode(FunctionContext context) =>
        HasStarted(context) ? context.GetHttpContext()?.Response.StatusCode : null;

    /// <summary>
    ///     Resets the status and removes every header on the response. Under Kestrel nothing of the
    ///     body can be left, since the first body byte starts the response.
    /// </summary>
    /// <exception cref="InvalidOperationException">The response has already started.</exception>
    public static void Clear(FunctionContext context) =>
        context.GetHttpContext()?.Response.Clear();
}
