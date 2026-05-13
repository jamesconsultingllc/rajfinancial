using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Shared argument-extraction helpers used by AI safety decorators
/// (<c>SafetyAIFunction</c>, <c>AiConfirmFunction</c>).
/// </summary>
/// <remarks>
/// <para>
/// Extracted so the two decorators share IDENTICAL semantics for
/// <see cref="ResolveRequestContext"/> (fail-loud on missing
/// <see cref="AIFunctionArguments.Services"/> or null
/// <see cref="IAiRequestContextAccessor.Current"/>) and
/// <see cref="ReadStringArgument"/> (lenient JsonElement/string/object
/// coercion). Without this extraction, future drift between the two
/// decorators' lookups would silently produce divergent error messages
/// and divergent rejection behavior.
/// </para>
/// <para>
/// Pure helper — no logger, no descriptor field, no per-call state. Each
/// method takes the tool name + scope it needs for error messages directly.
/// </para>
/// </remarks>
internal static class AiSafetyArgumentReader
{
    /// <summary>
    /// Resolves the per-request <see cref="AiRequestContext"/> from
    /// <see cref="AIFunctionArguments.Services"/>. Throws
    /// <see cref="InvalidOperationException"/> when services are not flowed
    /// (the FunctionInvoker hook in <c>ChatClientFactory</c> didn't fire,
    /// usually meaning the tool was invoked outside the AI pipeline) or when
    /// the accessor's snapshot is null (the AI request-context middleware
    /// didn't populate it, or no authenticated principal was on the request).
    /// </summary>
    internal static AiRequestContext ResolveRequestContext(
        AIFunctionArguments arguments,
        string toolName,
        string toolScope)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var services = arguments.Services
            ?? throw new InvalidOperationException(
                $"AIFunctionArguments.Services is null for tool '{toolName}' " +
                $"(scope='{toolScope}'). ChatClientFactory's FunctionInvoker " +
                "hook must populate it from the request scope. This usually " +
                "means the tool was invoked outside the AI request pipeline.");

        var accessor = services.GetRequiredService<IAiRequestContextAccessor>();
        return accessor.Current
            ?? throw new InvalidOperationException(
                $"IAiRequestContextAccessor.Current is null for tool '{toolName}' " +
                $"(scope='{toolScope}'). Either AiRequestContextMiddleware " +
                "didn't run before tool invocation, OR it ran but published a null " +
                "snapshot because no authenticated principal was attached to the " +
                "request (anonymous call, missing oid claim, etc.). Tool execution " +
                "requires an authenticated AI request context.");
    }

    /// <summary>
    /// Reads a string-shaped tool argument value from
    /// <see cref="AIFunctionArguments"/>. Returns <c>null</c> when absent or
    /// the raw value is null. Coerces <see cref="JsonElement"/>
    /// (<see cref="JsonValueKind.String"/>) to its inner string and falls
    /// back to <see cref="object.ToString"/> for other boxed shapes (rare in
    /// practice — the SDK delivers JSON-derived primitives).
    /// </summary>
    internal static string? ReadStringArgument(AIFunctionArguments arguments, string key)
    {
        ArgumentNullException.ThrowIfNull(arguments);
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

    /// <summary>
    /// Reads a string-shaped tool argument value from
    /// <see cref="AIFunctionArguments"/> using STRICT shape acceptance —
    /// only an actual <see cref="string"/> or a <see cref="JsonElement"/>
    /// with <see cref="JsonValueKind.String"/> is returned. Any other shape
    /// (object, array, number, bool, null literal) is treated as missing
    /// and returns <c>null</c>. Use this for security-critical args
    /// (<c>confirmation_token</c>, <c>payload_hash</c>) so the model can't
    /// force <c>JsonElement.ToString()</c> stringification of an arbitrarily
    /// large nested JSON tree as a memory/DoS vector.
    /// </summary>
    internal static string? ReadStringArgumentStrict(AIFunctionArguments arguments, string key)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!arguments.TryGetValue(key, out var raw) || raw is null)
        {
            return null;
        }

        return raw switch
        {
            string s => s,
            JsonElement je when je.ValueKind == JsonValueKind.String => je.GetString(),
            // Any other shape (object/array/number/bool/JsonElement non-string) →
            // treat as missing. Caller funnels through the anti-enum surface.
            _ => null,
        };
    }
}
