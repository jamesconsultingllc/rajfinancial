using System.Diagnostics;
using System.Security.Claims;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Per-call snapshot of the authenticated principal made available to AI tools at
/// invocation time. Resolved as a scoped service so each AI request gets its own
/// instance, populated by <see cref="AiInvocationContextMiddleware"/> from
/// <see cref="System.Security.Claims.ClaimsPrincipal"/> claims that the auth middleware
/// has already verified.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this exists (B2 AC3, AB#649).</b>
/// <see cref="AIFunction"/> instances registered with the chat client are wrapped
/// once at host start and reused across requests. The wrapper needs the caller's
/// identity to enforce <see cref="EntityScopeRequirement"/>, but that identity is
/// per-request data. Threading <c>ClaimsPrincipal</c> through every tool method
/// would couple every tool to <c>System.Security.Claims</c>; instead we resolve a
/// scoped <see cref="IAiToolInvocationContext"/> at wrap time so the wrapper can
/// read the principal at invoke time without arg-list pollution.
/// </para>
/// <para>
/// <b>Lifetime contract.</b> Implementations MUST be registered scoped (one per AI
/// request scope). Reading any property before
/// <see cref="AiInvocationContextMiddleware"/> has populated the context throws —
/// this is a fail-loud signal that a tool was invoked outside the AI request
/// pipeline (e.g., from a background job) where entity-scope cannot be enforced.
/// </para>
/// </remarks>
internal interface IAiToolInvocationContext
{
    /// <summary>
    /// Authenticated principal for the in-flight AI request. Throws
    /// <see cref="InvalidOperationException"/> if the context has not been populated.
    /// </summary>
    ClaimsPrincipal Principal { get; }

    /// <summary>
    /// Stable HMAC-style hash of the principal's subject claim, suitable for use
    /// as a confirmation-token partition key without exposing the raw OID.
    /// </summary>
    string CallerSubjectHash { get; }

    /// <summary>The <see cref="Activity"/> active when the AI request entered the host, if any.</summary>
    Activity? RequestActivity { get; }

    /// <summary>True once <see cref="Populate"/> has been called for this scope.</summary>
    bool IsPopulated { get; }

    /// <summary>
    /// Populates the context for the current AI request scope. Called by
    /// <see cref="AiInvocationContextMiddleware"/>; calling again throws.
    /// </summary>
    void Populate(ClaimsPrincipal principal, string callerSubjectHash, Activity? requestActivity);
}
