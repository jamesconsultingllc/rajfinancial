using System.Diagnostics;
using System.Security.Claims;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Default scoped <see cref="IAiToolInvocationContext"/>. Holds a single-write snapshot
/// of the per-request principal; second writes and pre-population reads throw to make
/// misuse loud.
/// </summary>
internal sealed class AiToolInvocationContext : IAiToolInvocationContext
{
    private ClaimsPrincipal? _principal;
    private string? _callerSubjectHash;
    private Activity? _requestActivity;
    private bool _populated;

    public ClaimsPrincipal Principal =>
        _populated && _principal is not null
            ? _principal
            : throw new InvalidOperationException(
                "IAiToolInvocationContext has not been populated. AI tools must be invoked through the AI " +
                "request pipeline so AiInvocationContextMiddleware can supply the caller's principal.");

    public string CallerSubjectHash =>
        _populated && _callerSubjectHash is not null
            ? _callerSubjectHash
            : throw new InvalidOperationException(
                "IAiToolInvocationContext has not been populated.");

    public Activity? RequestActivity => _requestActivity;

    public bool IsPopulated => _populated;

    public void Populate(ClaimsPrincipal principal, string callerSubjectHash, Activity? requestActivity)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentException.ThrowIfNullOrWhiteSpace(callerSubjectHash);

        if (_populated)
        {
            throw new InvalidOperationException(
                "IAiToolInvocationContext has already been populated for this scope. " +
                "Each AI request scope must own a single context instance.");
        }

        _principal = principal;
        _callerSubjectHash = callerSubjectHash;
        _requestActivity = requestActivity;
        _populated = true;
    }
}
