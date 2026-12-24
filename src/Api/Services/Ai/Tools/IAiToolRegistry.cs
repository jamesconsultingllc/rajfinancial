using Microsoft.Extensions.AI;

namespace RajFinancial.Api.Services.Ai.Tools;

/// <summary>
/// Read-only registry of <see cref="AIFunction"/> tools that can be exposed to a chat
/// model via Microsoft.Extensions.AI's tool-calling middleware.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lifetime:</b> Singleton. The registry is built once from the
/// <see cref="AiToolDescriptor"/>s collected in DI; from that point forward it is an
/// immutable snapshot — there is no public <c>Register</c> or <c>Build</c> method.
/// </para>
/// <para>
/// <b>Consumers:</b> <see cref="ChatClientFactory"/> consults <see cref="IsEmpty"/> to
/// decide whether to apply <c>UseFunctionInvocation()</c> on the chat client pipeline.
/// Future per-scope chat-client factories will use <see cref="GetByScope"/> to expose only
/// the tools relevant to the calling domain.
/// </para>
/// <para>
/// <b>Telemetry:</b> Every <see cref="AIFunction"/> returned from this registry has been
/// pre-wrapped in a <c>TelemetryAIFunction</c> decorator that emits per-invocation
/// activity + counters + histograms on the <c>RajFinancial.Api.Ai</c> ActivitySource.
/// </para>
/// </remarks>
public interface IAiToolRegistry
{
    /// <summary>Returns <c>true</c> when no descriptors were registered.</summary>
    bool IsEmpty { get; }

    /// <summary>Total number of registered tools across all scopes.</summary>
    int Count { get; }

    /// <summary>All registered tools across every scope, in registration order.</summary>
    IReadOnlyList<AIFunction> GetAll();

    /// <summary>
    /// Subset of <see cref="GetAll"/> that is safe to expose to a chat model's
    /// tool-selection prompt: every tool except those classified as
    /// <c>Confirm</c> in the registry's safety metadata.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why exclude Confirm tools:</b> a Confirm tool is meaningless without
    /// a token previously minted by its partner WritePreview. Surfacing it to
    /// the model invites hallucinated token values and turns
    /// "preview-then-confirm" into "guess a token". The host dispatches Confirm
    /// invocations through the preview/confirm protocol, not through model
    /// selection.
    /// </para>
    /// <para>
    /// Read / WritePreview / Diagnostic tools all remain visible. The list is
    /// in registration order and shares the same telemetry decoration as
    /// <see cref="GetAll"/>.
    /// </para>
    /// </remarks>
    IReadOnlyList<AIFunction> GetModelVisibleTools();

    /// <summary>
    /// Tools registered under <paramref name="scope"/> in registration order.
    /// Returns an empty list for unknown (but non-blank) scopes.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown if <paramref name="scope"/> is null, empty, or whitespace.
    /// Scope is a programmer-supplied constant, so blank values indicate a wiring bug
    /// rather than a missing registration — fail fast.
    /// </exception>
    IReadOnlyList<AIFunction> GetByScope(string scope);
}
