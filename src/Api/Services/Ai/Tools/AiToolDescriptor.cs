using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Ai.Safety;

namespace RajFinancial.Api.Services.Ai.Tools;

/// <summary>
/// DI-time descriptor for a single AI tool. Domain modules register descriptors via
/// <c>services.AddAiTool(...)</c>; <see cref="AiToolRegistry"/> resolves every descriptor
/// exactly once at construction time and holds the resulting <see cref="AIFunction"/>
/// instances in an immutable snapshot.
/// </summary>
/// <param name="Scope">Domain scope (use a <see cref="AiToolScopes"/> constant). Non-empty.</param>
/// <param name="Name">Globally unique tool name. Non-empty. Lowercased dotted form recommended (e.g., <c>assets.summary</c>).</param>
/// <param name="Factory">
/// Factory invoked once at registry construction with the <i>root</i>
/// <see cref="IServiceProvider"/>. The factory must NOT capture request-scoped services
/// directly; instead, the returned <see cref="AIFunction"/> delegate should resolve scoped
/// services per-invocation via <see cref="ServiceProviderServiceExtensions.CreateScope"/>
/// (or accept an <see cref="IServiceProvider"/> on <see cref="AIFunctionArguments.Services"/>
/// and call <c>CreateScope()</c> there).
/// </param>
/// <param name="Kind">
/// Tool intent classification. Drives B2 host-level safety enforcement. Default
/// <see cref="AiToolKind.Unknown"/> is rejected by registry validation.
/// </param>
/// <param name="EntityScope">
/// Entity-scope requirement enforced per-invocation by <c>SafetyAIFunction</c>. Default
/// <see cref="EntityScopeRequirement.Unknown"/> is rejected by registry validation.
/// </param>
/// <param name="ConfirmToolName">
/// REQUIRED on <see cref="AiToolKind.WritePreview"/>; names the matching
/// <see cref="AiToolKind.Confirm"/> tool. Must be <c>null</c> on all other kinds.
/// </param>
/// <param name="PreviewPayloadType">
/// REQUIRED on <see cref="AiToolKind.WritePreview"/>; the canonical structured payload
/// type returned in the preview. Must be <c>null</c> on all other kinds.
/// </param>
internal sealed record AiToolDescriptor(
    string Scope,
    string Name,
    Func<IServiceProvider, AIFunction> Factory,
    AiToolKind Kind,
    EntityScopeRequirement EntityScope,
    string? ConfirmToolName = null,
    Type? PreviewPayloadType = null);
