using System.Diagnostics;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// <see cref="AIFunction"/> decorator that enforces per-tool AI safety invariants
/// (B2 / AB#649): entity-scope authorization (AC3) and bypass-attempt logging (AC8).
/// </summary>
/// <remarks>
/// <para>
/// Composition order is locked by AGENTS.md observability rules and v3 Patch 6:
/// <c>TelemetryAIFunction(SafetyAIFunction(rawFunction))</c>. Telemetry is the
/// outermost wrapper so safety-invariant rejections surface as tool invocations
/// with <c>error</c> outcomes in the AI tool metric.
/// </para>
/// <para>
/// Per-call request context is resolved lazily from
/// <see cref="IAiRequestContextAccessor"/> on every invocation. The accessor is
/// resolved via <c>args.Services</c>, which the <c>FunctionInvoker</c> hook in
/// <c>ChatClientFactory</c> wires to the request scope. Failure to populate
/// either is fail-loud.
/// </para>
/// </remarks>
internal sealed partial class SafetyAIFunction : AIFunction
{
    private readonly AIFunction _inner;
    private readonly AiToolDescriptor _descriptor;
    private readonly ILogger<SafetyAIFunction> _logger;

    internal SafetyAIFunction(
        AIFunction inner,
        AiToolDescriptor descriptor,
        ILogger<SafetyAIFunction> logger)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(logger);
        _inner = inner;
        _descriptor = descriptor;
        _logger = logger;
    }

    /// <summary>The wrapped tool. Exposed for tests + diagnostics.</summary>
    internal AIFunction Inner => _inner;

    /// <summary>The descriptor that produced this tool.</summary>
    internal AiToolDescriptor Descriptor => _descriptor;

    public override string Name => _inner.Name;
    public override string Description => _inner.Description;
    public override JsonElement JsonSchema => _inner.JsonSchema;
    public override JsonElement? ReturnJsonSchema => _inner.ReturnJsonSchema;
    public override JsonSerializerOptions JsonSerializerOptions => _inner.JsonSerializerOptions;
    public override MethodInfo? UnderlyingMethod => _inner.UnderlyingMethod;
    public override IReadOnlyDictionary<string, object?> AdditionalProperties => _inner.AdditionalProperties;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var requestContext = (_descriptor.EntityScope, _descriptor.Kind) switch
        {
            (EntityScopeRequirement.None, AiToolKind.WritePreview) => ResolveRequestContext(arguments),
            (EntityScopeRequirement.None, _) => null,
            _ => EnforceEntityScope(arguments),
        };

        var rawResult = await _inner.InvokeAsync(arguments, cancellationToken).ConfigureAwait(false);

        if (_descriptor.Kind != AiToolKind.WritePreview)
        {
            return rawResult;
        }

        var ctx = requestContext ?? ResolveRequestContext(arguments);
        var issuer = arguments.Services!.GetRequiredService<IConfirmationTokenIssuer>();
        var entityId = ReadStringArgument(arguments, AiSafetyClaimTypes.EntityIdArgument);

        return await issuer.IssueAsync(
            _descriptor,
            rawResult,
            ctx.CallerSubjectHash,
            entityId,
            cancellationToken).ConfigureAwait(false);
    }

    private AiRequestContext EnforceEntityScope(AIFunctionArguments arguments)
    {
        var ctx = ResolveRequestContext(arguments);
        var principal = ctx.Principal;

        switch (_descriptor.EntityScope)
        {
            case EntityScopeRequirement.RequiresEntityClaim:
                EnforceEntityClaim(arguments, principal, ctx.CallerSubjectHash);
                break;
            case EntityScopeRequirement.RequiresHouseholdClaim:
                EnforceHouseholdClaim(principal, ctx.CallerSubjectHash);
                break;
            case EntityScopeRequirement.None:
            case EntityScopeRequirement.Unknown:
            default:
                throw new InvalidOperationException(
                    $"Tool '{_inner.Name}' has invalid EntityScope '{_descriptor.EntityScope}'. " +
                    "Registry validation should have rejected this descriptor at startup.");
        }

        return ctx;
    }

    private void EnforceEntityClaim(AIFunctionArguments arguments, ClaimsPrincipal principal, string callerSubjectHash)
    {
        var requestedEntityId = ReadStringArgument(arguments, AiSafetyClaimTypes.EntityIdArgument);
        if (string.IsNullOrWhiteSpace(requestedEntityId))
        {
            RejectScope(callerSubjectHash, "missing_entity_id_argument");
        }

        var hasMatchingClaim = principal
            .FindAll(AiSafetyClaimTypes.EntityId)
            .Any(c => string.Equals(c.Value, requestedEntityId, StringComparison.Ordinal));

        if (!hasMatchingClaim)
        {
            RejectScope(callerSubjectHash, "entity_claim_mismatch");
        }
    }

    private void EnforceHouseholdClaim(ClaimsPrincipal principal, string callerSubjectHash)
    {
        var hasHousehold = principal
            .FindAll(AiSafetyClaimTypes.HouseholdId)
            .Any(c => !string.IsNullOrWhiteSpace(c.Value));

        if (!hasHousehold)
        {
            RejectScope(callerSubjectHash, "missing_household_claim");
        }
    }

    private void RejectScope(string callerSubjectHash, string reason)
    {
        EmitBypassTelemetry(reason);
        LogEntityScopeViolation(_inner.Name, _descriptor.Scope, _descriptor.EntityScope.ToString(), callerSubjectHash, reason);
        throw new AiSafetyInvariantViolationException(
            AiSafetyErrorCodes.EntityScopeViolation,
            $"Tool '{_inner.Name}' rejected: {reason}.");
    }

    private void EmitBypassTelemetry(string reason)
    {
        var tags = new TagList
        {
            { AiSafetyTelemetry.TagSafetyInvariant, AiSafetyTelemetry.InvariantEntityScope },
            { AiSafetyTelemetry.TagToolName, _inner.Name },
            { AiSafetyTelemetry.TagToolScope, _descriptor.Scope },
            { AiSafetyTelemetry.TagErrorType, reason },
        };
        AiSafetyTelemetry.EntityScopeBlocked.Add(1, tags);
        AiSafetyTelemetry.BypassAttempt.Add(1, tags);
    }

    private AiRequestContext ResolveRequestContext(AIFunctionArguments arguments)
    {
        var services = arguments.Services
            ?? throw new InvalidOperationException(
                $"AIFunctionArguments.Services is null for tool '{_inner.Name}' " +
                $"(scope='{_descriptor.Scope}'). ChatClientFactory's FunctionInvoker " +
                "hook must populate it from the request scope. This usually " +
                "means the tool was invoked outside the AI request pipeline.");

        var accessor = services.GetRequiredService<IAiRequestContextAccessor>();
        return accessor.Current
            ?? throw new InvalidOperationException(
                $"IAiRequestContextAccessor.Current is null for tool '{_inner.Name}' " +
                $"(scope='{_descriptor.Scope}'). Either AiRequestContextMiddleware " +
                "didn't run before tool invocation, OR it ran but published a null " +
                "snapshot because no authenticated principal was attached to the " +
                "request (anonymous call, missing oid claim, etc.). Tool execution " +
                "requires an authenticated AI request context.");
    }

    private static string? ReadStringArgument(AIFunctionArguments arguments, string key)
    {
        if (!arguments.TryGetValue(key, out var raw) || raw is null)
        {
            return null;
        }

        return raw switch
        {
            string s => s,
            JsonElement je when je.ValueKind == JsonValueKind.String => je.GetString(),
            _ => raw.ToString(),
        };
    }
}
