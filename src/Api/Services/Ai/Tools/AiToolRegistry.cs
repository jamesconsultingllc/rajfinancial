using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Telemetry;

namespace RajFinancial.Api.Services.Ai.Tools;

/// <summary>
/// Default <see cref="IAiToolRegistry"/>. Built once at DI construction from every
/// <see cref="AiToolDescriptor"/> registered with <see cref="AiToolServiceCollectionExtensions.AddAiTool"/>.
/// </summary>
/// <remarks>
/// <para>
/// At construction:
/// <list type="number">
///   <item>Rejects a name the provider would refuse (see <see cref="AiToolDescriptor.HasValidName"/>).</item>
///   <item>Validates non-empty scope/name on each descriptor (defense-in-depth — the
///   <see cref="AiToolServiceCollectionExtensions.AddAiTool"/> entry point and the
///   registry both reject null/whitespace; <see cref="AiToolDescriptor"/> itself is
///   a plain record without invariant checks).</item>
///   <item>Validates B2 safety metadata: rejects <see cref="AiToolKind.Unknown"/> and
///   <see cref="EntityScopeRequirement.Unknown"/>; enforces <see cref="AiToolKind.WritePreview"/>
///   ↔ <see cref="AiToolKind.Confirm"/> pairing; forbids <see cref="EntityScopeRequirement.None"/>
///   outside <see cref="AiToolKind.Diagnostic"/>.</item>
///   <item>For <see cref="EntityScopeRequirement.CallerOwned"/> tools, rejects (after the
///   factory runs, since the schema lives on the built <see cref="AIFunction"/>) any input
///   schema that is not closed, names an owner at any nesting level, or cannot be
///   inspected, and any method without a <see cref="VerifiedCaller"/> parameter.
///   <see cref="CallerOwnedTool"/> builds closed schemas.</item>
///   <item>Invokes each descriptor's <c>Factory</c> exactly once with the root
///   <see cref="IServiceProvider"/>. A factory returning <c>null</c> is a fatal
///   configuration bug and throws.</item>
///   <item>Wraps the resulting <see cref="AIFunction"/> in a <see cref="TelemetryAIFunction"/>
///   so per-invocation telemetry is automatic for every registered tool.</item>
///   <item>Detects duplicate <c>(scope, name)</c> pairs and throws —
///   <see cref="InvalidOperationException"/>. The chat model would silently pick one of the
///   duplicates otherwise.</item>
///   <item>Snapshots into <see cref="ImmutableArray{T}"/> + a <see cref="FrozenDictionary{TKey,TValue}"/>
///   keyed by scope. From this point forward the registry is immutable.</item>
/// </list>
/// </para>
/// </remarks>
internal sealed partial class AiToolRegistry : IAiToolRegistry
{
    private readonly ImmutableArray<AIFunction> _all;
    private readonly ImmutableArray<AIFunction> _modelVisible;
    private readonly FrozenDictionary<string, ImmutableArray<AIFunction>> _byScope;
    private readonly ILogger<AiToolRegistry> _registryLogger;

    public AiToolRegistry(
        IEnumerable<AiToolDescriptor> descriptors,
        IServiceProvider rootServices,
        IAiTelemetryRedactor redactor,
#pragma warning disable S6672 // safetyLogger / confirmLogger are intentionally typed to the wrapper classes (SafetyAIFunction / AiConfirmFunction) they're handed to inside Build*Wrapper; the categories must match those wrapper types, not the registry.
        ILogger<SafetyAIFunction> safetyLogger,
        IConfirmationTokenStore confirmTokenStore,
        ILogger<AiConfirmFunction> confirmLogger,
#pragma warning restore S6672
        ILogger<AiToolRegistry> registryLogger)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        ArgumentNullException.ThrowIfNull(rootServices);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(safetyLogger);
        ArgumentNullException.ThrowIfNull(confirmTokenStore);
        ArgumentNullException.ThrowIfNull(confirmLogger);
        ArgumentNullException.ThrowIfNull(registryLogger);
        _registryLogger = registryLogger;

        // Materialize once so we can do cross-descriptor validation (write/confirm pairing)
        // before invoking any factory. Factories can have side effects (resolving services),
        // so failing fast on metadata is cheaper than failing late.
        var descriptorList = descriptors.ToList();

        ValidateDescriptorMetadata(descriptorList);

        // Build (scope, confirmName) → partnerPreviewName lookup. Keying on
        // the composite tuple matches the registry's (scope, name) uniqueness
        // contract — keying on the confirm name alone would collide if two
        // scopes registered preview→confirm pairs that happened to share a
        // confirm tool name. ValidateDescriptorMetadata above ensures every
        // Confirm has exactly one referencing WritePreview within its own
        // scope (orphan check + duplicate-reference check), so this
        // dictionary is total for every Confirm-kind descriptor.
        var confirmToPartnerPreview = descriptorList
            .Where(d => d.Kind == AiToolKind.WritePreview && d.ConfirmToolName is not null)
            .ToDictionary(d => (d.Scope, d.ConfirmToolName!), d => d.Name);

        var allBuilder = ImmutableArray.CreateBuilder<AIFunction>();
        var modelVisibleBuilder = ImmutableArray.CreateBuilder<AIFunction>();
        var scopeBuilders = new Dictionary<string, ImmutableArray<AIFunction>.Builder>(StringComparer.Ordinal);
        var seen = new HashSet<(string Scope, string Name)>();

        foreach (var descriptor in descriptorList)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.Scope);
            ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.Name);

            if (!seen.Add((descriptor.Scope, descriptor.Name)))
            {
                throw new InvalidOperationException(
                    $"Duplicate AI tool registration: scope='{descriptor.Scope}', name='{descriptor.Name}'.");
            }

            var raw = descriptor.Factory(rootServices)
                ?? throw new InvalidOperationException(
                    $"AI tool factory returned null for scope='{descriptor.Scope}', name='{descriptor.Name}'.");

            // Defensive: factory must produce a tool whose Name matches the descriptor.
            // Mismatch would cause the model to select a tool by one name and the host to
            // dispatch by another — silent breakage. Easier to throw at boot.
            if (!string.Equals(raw.Name, descriptor.Name, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"AI tool factory produced AIFunction.Name='{raw.Name}' but was registered as '{descriptor.Name}'.");
            }

            if (descriptor.EntityScope == EntityScopeRequirement.CallerOwned)
            {
                ValidateCallerOwnedSchema(descriptor, raw);
            }

            // Composition order locked by AGENTS.md observability rules: telemetry is the
            // OUTERMOST wrapper so safety-invariant rejections surface as tool invocations
            // with `error` outcomes in the AI tool metric. Inner-to-outer:
            //   raw → SafetyAIFunction → TelemetryAIFunction  (Read / WritePreview / Diagnostic)
            //   raw → AiConfirmFunction → TelemetryAIFunction (Confirm)
            //
            // Confirm tools take a sibling decorator (AiConfirmFunction) instead of
            // SafetyAIFunction. SafetyAIFunction invokes the inner BEFORE running any
            // safety invariant, which would defeat AC4/AC5 — Confirm execution MUST
            // be gated by ClaimAsync first. SafetyAIFunction also reads
            // AiSafetyClaimTypes.EntityIdArgument from the args dict, which Confirm
            // tools never carry (the bound entity is on the token entry).
            AIFunction guarded = BuildGuardedFunction(descriptor, raw, confirmToPartnerPreview, confirmTokenStore, safetyLogger, confirmLogger);
            var wrapped = new TelemetryAIFunction(guarded, redactor, descriptor.Scope);
            allBuilder.Add(wrapped);

            // Confirm-kind tools are dispatched by the host through the
            // preview/confirm protocol; surfacing them to the model would
            // invite hallucinated token values. They stay in `_all` (and in
            // their scope bucket) for host-side dispatch but are filtered out
            // of the model-visible list.
            if (descriptor.Kind != AiToolKind.Confirm)
            {
                modelVisibleBuilder.Add(wrapped);
            }

            if (!scopeBuilders.TryGetValue(descriptor.Scope, out var scopeList))
            {
                scopeList = ImmutableArray.CreateBuilder<AIFunction>();
                scopeBuilders[descriptor.Scope] = scopeList;
            }
            scopeList.Add(wrapped);
        }

        _all = allBuilder.ToImmutable();
        _modelVisible = modelVisibleBuilder.ToImmutable();
        _byScope = scopeBuilders.ToFrozenDictionary(
            kv => kv.Key,
            kv => kv.Value.ToImmutable(),
            StringComparer.Ordinal);
    }

    /// <summary>
    /// Cross-descriptor B2 safety validation. Runs before any factory is invoked so
    /// metadata bugs surface at boot with a clear remediation message instead of leaking
    /// into the chat-client pipeline as silent permissive behavior.
    /// </summary>
    private static AIFunction BuildGuardedFunction(
        AiToolDescriptor descriptor,
        AIFunction raw,
        IReadOnlyDictionary<(string Scope, string ConfirmName), string> confirmToPartnerPreview,
        IConfirmationTokenStore confirmTokenStore,
        ILogger<SafetyAIFunction> safetyLogger,
        ILogger<AiConfirmFunction> confirmLogger)
    {
        if (descriptor.Kind != AiToolKind.Confirm)
        {
            return new SafetyAIFunction(raw, descriptor, safetyLogger);
        }

        if (!confirmToPartnerPreview.TryGetValue((descriptor.Scope, descriptor.Name), out var partnerPreviewName))
        {
            // Defensive: validation pass should have caught this, but a
            // future change to ValidateDescriptorMetadata that drops the
            // pairing check shouldn't silently produce a Confirm tool with
            // no partner.
            throw new InvalidOperationException(
                $"Confirm tool '{descriptor.Scope}/{descriptor.Name}' has no registered WritePreview partner. " +
                "Every Confirm tool must be referenced by exactly one WritePreview's ConfirmToolName within the same scope.");
        }
        return new AiConfirmFunction(raw, descriptor, partnerPreviewName, confirmTokenStore, confirmLogger);
    }

    private void ValidateDescriptorMetadata(IReadOnlyList<AiToolDescriptor> descriptors)
    {
        // Key by (scope, name) — the registry's true uniqueness constraint. Keying by
        // Name alone would silently pair a WritePreview against a Confirm tool in a
        // different scope when the same name is reused across scopes.
        var byScopedName = new Dictionary<(string Scope, string Name), AiToolDescriptor>();

        foreach (var descriptor in descriptors)
        {
            ValidateSingleDescriptor(descriptor);
            // Detect duplicate (scope, name) registrations up-front so a duplicate fails as
            // "Duplicate AI tool registration" before any pairing/Kind logic runs against
            // the first-win entry. Without this, two descriptors that share a (scope, name)
            // but differ in Kind could surface as a misleading pairing error (e.g.,
            // "expected Kind=Confirm") because TryAdd would silently keep the first one.
            if (!byScopedName.TryAdd((descriptor.Scope, descriptor.Name), descriptor))
            {
                LogRegistrationViolationAndThrow(
                    AiSafetyTelemetry.InvariantRegistrationUniqueness,
                    AiSafetyTelemetry.ErrorTypeDuplicateRegistration,
                    descriptor.Scope,
                    descriptor.Name,
                    $"Duplicate AI tool registration: scope='{descriptor.Scope}', name='{descriptor.Name}'.");
            }
        }

        foreach (var descriptor in descriptors)
        {
            if (descriptor.Kind == AiToolKind.WritePreview)
            {
                ValidateWritePreviewPair(descriptor, byScopedName);
            }
        }

        // Final pairing invariant: each Confirm tool must be referenced by
        // EXACTLY ONE WritePreview's ConfirmToolName within its scope.
        // Validation above ensures every WritePreview's ConfirmToolName
        // resolves to a Confirm in the same scope, but it does NOT prevent
        // two WritePreview descriptors from naming the same Confirm. Without
        // this check, AiToolRegistry.Build's confirmToPartnerPreview
        // ToDictionary would throw a generic "duplicate key" exception at
        // startup with no actionable context. Catch it here with a precise
        // remediation message.
        var previewsByConfirm = descriptors
            .Where(d => d.Kind == AiToolKind.WritePreview && d.ConfirmToolName is not null)
            .GroupBy(d => (d.Scope, d.ConfirmToolName!))
            .ToList();
        EnsureNoDoubleReferencedConfirms(previewsByConfirm);
        EnsureNoOrphanConfirms(descriptors, previewsByConfirm);
    }

    /// <summary>
    /// AC8 cat 5 sub-check: rejects multiple WritePreview descriptors that
    /// reference the same Confirm tool within a scope. Emits one telemetry
    /// event per offending WritePreview before throwing a single aggregate
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    private void EnsureNoDoubleReferencedConfirms(
        IReadOnlyList<IGrouping<(string Scope, string), AiToolDescriptor>> previewsByConfirm)
    {
        var doubleReferenced = previewsByConfirm.Where(g => g.Count() > 1).ToList();
        if (doubleReferenced.Count == 0)
        {
            return;
        }
        foreach (var group in doubleReferenced)
        {
            foreach (var preview in group)
            {
                RecordRegistrationViolation(
                    AiSafetyTelemetry.InvariantRegistrationPairing,
                    AiSafetyTelemetry.ErrorTypeConfirmDoubleReferenced,
                    preview.Scope,
                    preview.Name);
            }
        }
        var first = doubleReferenced[0];
        var competingPreviews = string.Join(", ", first.Select(d => $"'{d.Name}'"));
        throw new InvalidOperationException(
            $"Multiple WritePreview tools in scope '{first.Key.Scope}' reference the same " +
            $"ConfirmToolName='{first.Key.Item2}': {competingPreviews}. " +
            "Each Confirm tool must be referenced by exactly one WritePreview within its scope.");
    }

    /// <summary>
    /// AC8 cat 5 sub-check: rejects Kind=Confirm descriptors that no
    /// WritePreview references inside the same scope. Emits one telemetry
    /// event per orphan Confirm before throwing a single aggregate
    /// <see cref="InvalidOperationException"/>. Failing here keeps the
    /// "fail fast on metadata before touching factories" contract — without
    /// this pass an orphan Confirm would only surface later in
    /// <c>BuildGuardedFunction</c> AFTER the descriptor's factory has run.
    /// </summary>
    private void EnsureNoOrphanConfirms(
        IReadOnlyList<AiToolDescriptor> descriptors,
        IReadOnlyList<IGrouping<(string Scope, string), AiToolDescriptor>> previewsByConfirm)
    {
        // Materialize partner pairs as a HashSet keyed on (scope, confirmName)
        // for O(1) lookup; previewsByConfirm groups are already de-duplicated,
        // so set membership reflects "at least one reference".
        var referencedConfirms = previewsByConfirm
            .Select(g => (g.Key.Scope, ConfirmName: g.Key.Item2))
            .ToHashSet();
        var orphanConfirms = descriptors
            .Where(d => d.Kind == AiToolKind.Confirm
                        && !referencedConfirms.Contains((d.Scope, d.Name)))
            .ToList();
        if (orphanConfirms.Count == 0)
        {
            return;
        }
        foreach (var orphan in orphanConfirms)
        {
            RecordRegistrationViolation(
                AiSafetyTelemetry.InvariantRegistrationPairing,
                AiSafetyTelemetry.ErrorTypeOrphanConfirm,
                orphan.Scope,
                orphan.Name);
        }
        var orphans = string.Join(", ", orphanConfirms.Select(d => $"'{d.Scope}/{d.Name}'"));
        throw new InvalidOperationException(
            $"Orphan Confirm tool(s) found with no referencing WritePreview in the same scope: {orphans}. " +
            "Every Confirm tool must be referenced by exactly one WritePreview's ConfirmToolName within its scope.");
    }

    private void ValidateSingleDescriptor(AiToolDescriptor descriptor)
    {
        // Validate the most basic invariants FIRST so error messages point at
        // the root cause. Kind/Scope/pairing validation below assumes Name and
        // Scope are non-empty; without these checks, a malformed descriptor
        // would surface as a confusing pairing or duplicate-key error instead
        // of "Name is missing".
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.Scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.Name);

        if (!descriptor.HasValidName)
        {
            LogRegistrationViolationAndThrow(
                AiSafetyTelemetry.InvariantRegistrationMetadata,
                AiSafetyTelemetry.ErrorTypeToolNameInvalid,
                descriptor.Scope,
                descriptor.Name,
                $"AI tool '{descriptor.Name}' has an invalid name: a tool name must be 1 to 64 letters, digits, " +
                "underscores or dashes, or the provider refuses the request.");
        }

        if (descriptor.Kind == AiToolKind.Unknown)
        {
            LogRegistrationViolationAndThrow(
                AiSafetyTelemetry.InvariantRegistrationMetadata,
                AiSafetyTelemetry.ErrorTypeKindUnknown,
                descriptor.Scope,
                descriptor.Name,
                $"AI tool '{descriptor.Name}' has Kind=Unknown. Set Kind explicitly to one of " +
                $"{nameof(AiToolKind.Read)}, {nameof(AiToolKind.WritePreview)}, " +
                $"{nameof(AiToolKind.Confirm)}, or {nameof(AiToolKind.Diagnostic)}.");
        }

        if (descriptor.EntityScope == EntityScopeRequirement.Unknown)
        {
            LogRegistrationViolationAndThrow(
                AiSafetyTelemetry.InvariantRegistrationMetadata,
                AiSafetyTelemetry.ErrorTypeEntityScopeUnknown,
                descriptor.Scope,
                descriptor.Name,
                $"AI tool '{descriptor.Name}' has EntityScope=Unknown. Set EntityScope explicitly to one of " +
                $"{nameof(EntityScopeRequirement.None)} (Diagnostic only), " +
                $"{nameof(EntityScopeRequirement.RequiresEntityClaim)}, " +
                $"{nameof(EntityScopeRequirement.RequiresHouseholdClaim)}, or " +
                $"{nameof(EntityScopeRequirement.CallerOwned)}.");
        }

        if (descriptor.EntityScope == EntityScopeRequirement.None
            && descriptor.Kind != AiToolKind.Diagnostic)
        {
            LogRegistrationViolationAndThrow(
                AiSafetyTelemetry.InvariantEntityScope,
                AiSafetyTelemetry.ErrorTypeEntityScopeNoneOnNonDiagnostic,
                descriptor.Scope,
                descriptor.Name,
                $"AI tool '{descriptor.Name}' has EntityScope=None but Kind={descriptor.Kind}. " +
                $"EntityScope=None is permitted only for Kind=Diagnostic.");
        }

        ValidateKindSpecificMetadata(descriptor);
    }

    private void ValidateKindSpecificMetadata(AiToolDescriptor descriptor)
    {
        if (descriptor.Kind == AiToolKind.WritePreview)
        {
            if (string.IsNullOrWhiteSpace(descriptor.ConfirmToolName))
            {
                LogRegistrationViolationAndThrow(
                    AiSafetyTelemetry.InvariantRegistrationPairing,
                    AiSafetyTelemetry.ErrorTypeWritePreviewMissingConfirmName,
                    descriptor.Scope,
                    descriptor.Name,
                    $"AI tool '{descriptor.Name}' is Kind=WritePreview but has no ConfirmToolName. " +
                    $"WritePreview tools must declare a partner Confirm tool.");
            }
            if (descriptor.PreviewPayloadType is null)
            {
                LogRegistrationViolationAndThrow(
                    AiSafetyTelemetry.InvariantRegistrationPairing,
                    AiSafetyTelemetry.ErrorTypeWritePreviewMissingPayloadType,
                    descriptor.Scope,
                    descriptor.Name,
                    $"AI tool '{descriptor.Name}' is Kind=WritePreview but has no PreviewPayloadType. " +
                    $"WritePreview tools must declare the structured payload type returned in the preview.");
            }
            return;
        }

        if (descriptor.ConfirmToolName is not null)
        {
            LogRegistrationViolationAndThrow(
                AiSafetyTelemetry.InvariantRegistrationPairing,
                AiSafetyTelemetry.ErrorTypeConfirmNameOnNonWritePreview,
                descriptor.Scope,
                descriptor.Name,
                $"AI tool '{descriptor.Name}' has Kind={descriptor.Kind} but specifies ConfirmToolName. " +
                $"ConfirmToolName is only valid on Kind=WritePreview.");
        }
        if (descriptor.PreviewPayloadType is not null)
        {
            LogRegistrationViolationAndThrow(
                AiSafetyTelemetry.InvariantRegistrationPairing,
                AiSafetyTelemetry.ErrorTypePayloadTypeOnNonWritePreview,
                descriptor.Scope,
                descriptor.Name,
                $"AI tool '{descriptor.Name}' has Kind={descriptor.Kind} but specifies PreviewPayloadType. " +
                $"PreviewPayloadType is only valid on Kind=WritePreview.");
        }
    }

    /// <summary>
    /// A caller-owned tool must never let the model name its target, so its input
    /// schema must be closed and may not declare a property named like an owner,
    /// user, entity or household (any casing, any nesting). A schema the inspector
    /// cannot fully walk is also rejected. Runtime enforcement in <see cref="SafetyAIFunction"/> /
    /// <see cref="AiConfirmFunction"/> still applies; this check surfaces the
    /// mistake at startup instead of on the first call. The method behind the tool
    /// must also take a <see cref="VerifiedCaller"/>: a tool that ignores the caller
    /// cannot limit itself to the caller's records.
    /// </summary>
    private void ValidateCallerOwnedSchema(AiToolDescriptor descriptor, AIFunction raw)
    {
        var reason = CallerOwnedSchemaInspector.Inspect(raw.JsonSchema)
            ?? (raw.UnderlyingMethod?.GetParameters().Any(p => p.ParameterType == typeof(VerifiedCaller)) == true
                ? null
                : AiSafetyTelemetry.ErrorTypeCallerOwnedCallerParameterMissing);
        if (reason is null)
        {
            return;
        }

        LogRegistrationViolationAndThrow(
            AiSafetyTelemetry.InvariantEntityScope,
            reason,
            descriptor.Scope,
            descriptor.Name,
            $"AI tool '{descriptor.Name}' has EntityScope={nameof(EntityScopeRequirement.CallerOwned)} but its input " +
            "schema names an owner or another person, is not closed, or could not be inspected, or its method " +
            $"takes no {nameof(VerifiedCaller)} " +
            $"({reason}). Build the tool with {nameof(CallerOwnedTool)}.{nameof(CallerOwnedTool.Create)}, use typed " +
            $"parameters, and take the owner from {nameof(VerifiedCaller)} only.");
    }

    private void ValidateWritePreviewPair(
        AiToolDescriptor descriptor,
        IReadOnlyDictionary<(string Scope, string Name), AiToolDescriptor> byScopedName)
    {
        // Confirm tool MUST live in the same scope as its WritePreview partner. This
        // closes the cross-scope ambiguity where two scopes register the same Confirm
        // name and pair-resolution silently picks the wrong one.
        if (!byScopedName.TryGetValue((descriptor.Scope, descriptor.ConfirmToolName!), out var confirmDescriptor))
        {
            LogRegistrationViolationAndThrow(
                AiSafetyTelemetry.InvariantRegistrationPairing,
                AiSafetyTelemetry.ErrorTypeConfirmNotRegistered,
                descriptor.Scope,
                descriptor.Name,
                $"AI tool '{descriptor.Name}' (Scope='{descriptor.Scope}', Kind=WritePreview) references " +
                $"ConfirmToolName='{descriptor.ConfirmToolName}', but no tool by that name is registered " +
                $"in the same scope. Confirm tools must be registered in the same scope as their WritePreview partner.");
        }

        if (confirmDescriptor!.Kind != AiToolKind.Confirm)
        {
            LogRegistrationViolationAndThrow(
                AiSafetyTelemetry.InvariantRegistrationPairing,
                AiSafetyTelemetry.ErrorTypeReferencedKindMismatch,
                descriptor.Scope,
                descriptor.Name,
                $"AI tool '{descriptor.Name}' (Kind=WritePreview) references ConfirmToolName='{descriptor.ConfirmToolName}', " +
                $"but that tool has Kind={confirmDescriptor.Kind} (expected Kind=Confirm).");
        }

        // Confirm tool's EntityScope MUST match its WritePreview partner. A weaker
        // scope on Confirm would let the model bypass the preview tool's authorization
        // by jumping straight to confirm with a token that escaped the partner's
        // entity-scope check. Fail fast at registry build with an actionable message.
        if (confirmDescriptor.EntityScope != descriptor.EntityScope)
        {
            LogRegistrationViolationAndThrow(
                AiSafetyTelemetry.InvariantEntityScope,
                AiSafetyTelemetry.ErrorTypeConfirmScopeMismatch,
                descriptor.Scope,
                descriptor.Name,
                $"AI tool '{descriptor.Name}' (Kind=WritePreview, EntityScope={descriptor.EntityScope}) references " +
                $"ConfirmToolName='{descriptor.ConfirmToolName}', but that tool has " +
                $"EntityScope={confirmDescriptor.EntityScope}. Confirm tools MUST declare the same EntityScope " +
                $"as their WritePreview partner so the pair's authorization contract is consistent.");
        }
    }

    public bool IsEmpty => _all.IsEmpty;

    public int Count => _all.Length;

    public IReadOnlyList<AIFunction> GetAll() => _all;

    public IReadOnlyList<AIFunction> GetModelVisibleTools() => _modelVisible;

    public IReadOnlyList<AIFunction> GetByScope(string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        return _byScope.TryGetValue(scope, out var list) ? list : ImmutableArray<AIFunction>.Empty;
    }

    /// <summary>
    /// AC8 cat 5: emit one structured Warning log + one
    /// <c>ai.safety.registration_violation.count</c> increment for a registry
    /// metadata-validation failure, then throw <see cref="InvalidOperationException"/>
    /// with the human-readable detail message. Preserves the existing fail-fast
    /// boot contract while making the violation observable from
    /// metrics/dashboards/alerts without parsing the host's unhandled-exception text.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private void LogRegistrationViolationAndThrow(
        string safetyInvariant,
        string errorType,
        string toolScope,
        string toolName,
        string detail)
    {
        RecordRegistrationViolation(safetyInvariant, errorType, toolScope, toolName);
        throw new InvalidOperationException(detail);
    }

    /// <summary>
    /// AC8 cat 5: emit one structured Warning log + one
    /// <c>ai.safety.registration_violation.count</c> increment WITHOUT throwing.
    /// Used by aggregate validators (double-referenced Confirm, orphan Confirm)
    /// that need to emit one observable event per offending tool before failing
    /// the boot with a single aggregate <see cref="InvalidOperationException"/>.
    /// </summary>
    private void RecordRegistrationViolation(
        string safetyInvariant,
        string errorType,
        string toolScope,
        string toolName)
    {
        var tags = new TagList
        {
            { AiSafetyTelemetry.TagSafetyInvariant, safetyInvariant },
            { AiSafetyTelemetry.TagErrorType, errorType },
            { AiSafetyTelemetry.TagToolScope, toolScope },
            { AiSafetyTelemetry.TagToolName, toolName },
        };
        AiSafetyTelemetry.RegistrationViolation.Add(1, tags);
        LogRegistrationViolation(safetyInvariant, errorType, toolScope, toolName);
    }
}
