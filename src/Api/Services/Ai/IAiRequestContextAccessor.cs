using System.Diagnostics;
using System.Security.Claims;

namespace RajFinancial.Api.Services.Ai;

/// <summary>
/// Per-request snapshot of the authenticated AI caller, made available to both
/// AI tools (via <see cref="Microsoft.Extensions.AI.AIFunctionArguments"/>.Services)
/// and AI <see cref="Microsoft.Extensions.AI.IChatClient"/> decorators (via direct
/// resolution from the singleton accessor).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a singleton accessor (B2 v5 design).</b> The chat client and its
/// <c>FunctionInvokingChatClient</c> pipeline are constructed ONCE at host start.
/// Every <see cref="Microsoft.Extensions.AI.IChatClient"/> decorator (citation,
/// audit, redaction, …) is therefore shared across requests. Per-request data
/// — the principal — must reach those shared instances through some kind of
/// ambient channel; the canonical pattern is an <see cref="AsyncLocal{T}"/>-backed
/// accessor (mirroring <c>IHttpContextAccessor</c>).
/// </para>
/// <para>
/// <b>Single source of truth for two access paths.</b>
/// </para>
/// <list type="bullet">
///   <item>
///     <description>
///       Tools (e.g., <c>SafetyAIFunction</c>) resolve
///       <see cref="IAiRequestContextAccessor"/> via
///       <c>args.Services.GetRequiredService&lt;IAiRequestContextAccessor&gt;()</c>.
///       That requires <c>args.Services</c> to be the request scope, which is
///       wired by a <c>FunctionInvoker</c> hook installed in
///       <c>ChatClientFactory</c> (the hook reads
///       <see cref="AiRequestContext.RequestScope"/> from this accessor).
///     </description>
///   </item>
///   <item>
///     <description>
///       Decorators have no <c>AIFunctionArguments</c>; they hold the singleton
///       accessor in a constructor field and read <see cref="Current"/> directly.
///     </description>
///   </item>
/// </list>
/// <para>
/// Both paths read identical state because both ultimately come from the same
/// <see cref="AiRequestContext"/> set by <c>AiRequestContextMiddleware</c>.
/// </para>
/// <para>
/// <b>Lifetime contract.</b> Implementations MUST be registered as singletons.
/// The middleware is responsible for setting <see cref="Current"/> on entry
/// and clearing it on exit (in a <c>try/finally</c>). Reading <see cref="Current"/>
/// outside an AI request returns <see langword="null"/>; tools/decorators that
/// require a populated context MUST throw on null rather than silently no-op,
/// to make missing middleware fail loud.
/// </para>
/// </remarks>
internal interface IAiRequestContextAccessor
{
    /// <summary>
    /// The current AI request context, or <see langword="null"/> if no AI request
    /// is in flight on this <see cref="System.Threading.ExecutionContext"/>.
    /// </summary>
    AiRequestContext? Current { get; set; }
}

/// <summary>
/// Per-request snapshot consumed by AI tools and decorators.
/// </summary>
/// <param name="Principal">Authenticated caller principal (post-auth middleware).</param>
/// <param name="CallerSubjectHash">
/// Stable SHA-256 (base64url) hash of the principal's subject (Entra OID).
/// Computed by <c>CallerSubjectHasher</c>; used as a privacy/redaction boundary —
/// NOT an authentication boundary.
/// </param>
/// <param name="RequestActivity">
/// The <see cref="Activity"/> that was current when the AI request entered the host,
/// captured for downstream telemetry correlation. May be <see langword="null"/> when
/// the host runs without OpenTelemetry sampling.
/// </param>
/// <param name="RequestScope">
/// The per-invocation request <see cref="IServiceProvider"/> (Functions
/// <c>FunctionContext.InstanceServices</c>). The <c>FunctionInvoker</c> hook in
/// <c>ChatClientFactory</c> assigns this to <c>AIFunctionArguments.Services</c> so
/// tools can resolve scoped services (incl. this same accessor) via DI.
/// </param>
internal sealed record AiRequestContext(
    ClaimsPrincipal Principal,
    string CallerSubjectHash,
    Activity? RequestActivity,
    IServiceProvider RequestScope);
