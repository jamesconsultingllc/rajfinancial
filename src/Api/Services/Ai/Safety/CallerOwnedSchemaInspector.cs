using System.Text.Json;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Pure inspector for the input schema of an
/// <see cref="EntityScopeRequirement.CallerOwned"/> tool. Runs once, when the
/// registry is built.
/// </summary>
/// <remarks>
/// <para>
/// Only closed schemas pass: the root is an object, every object sets
/// <c>additionalProperties: false</c>, and every node has a known type. Together
/// with <see cref="CallerOwnedArgumentMatcher"/> this means a call can carry only
/// arguments that were inspected here.
/// </para>
/// <para>
/// The accepted keywords are a list of what <see cref="CallerOwnedTool"/>
/// produces. Anything else, for example <c>patternProperties</c> or
/// <c>anyOf</c>, is refused as uncheckable.
/// </para>
/// </remarks>
internal static class CallerOwnedSchemaInspector
{
    // Keywords with no effect on which argument names a call can carry.
    private static readonly HashSet<string> AnnotationKeywords = new(StringComparer.Ordinal)
    {
        "$schema", "$comment", "title", "description", "default", "deprecated", "examples",
    };

    private static readonly HashSet<string> ScalarConstraintKeywords = new(StringComparer.Ordinal)
    {
        "format", "pattern", "minLength", "maxLength", "minimum", "maximum", "exclusiveMinimum",
        "exclusiveMaximum", "multipleOf", "minItems", "maxItems", "uniqueItems",
    };

    /// <summary>
    /// Returns <c>null</c> when <paramref name="schema"/> is closed and names no
    /// owner, otherwise one of the fixed
    /// <c>AiSafetyTelemetry.ErrorTypeCallerOwnedSchema*</c> reason codes.
    /// </summary>
    internal static string? Inspect(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
        }

        var reason = new Walk(schema).InspectNode(schema, depth: 0);
        if (reason is not null)
        {
            return reason;
        }

        return schema.TryGetProperty(CallerOwnedSchemaKeywords.Type, out var type)
            && type.ValueKind == JsonValueKind.String
            && type.ValueEquals(CallerOwnedSchemaKeywords.ObjectType)
                ? null
                : AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
    }

    private sealed class Walk(JsonElement root)
    {
        private readonly HashSet<string> _visitedReferences = new(StringComparer.Ordinal);
        private int _budget = CallerOwnedArgumentInspector.MaxNodes;

        internal string? InspectNode(JsonElement node, int depth)
        {
            if (--_budget < 0 || depth > CallerOwnedArgumentInspector.MaxDepth)
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
            }

            if (node.ValueKind == JsonValueKind.True)
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOpen;
            }

            if (node.ValueKind != JsonValueKind.Object)
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
            }

            return InspectNames(node)
                ?? InspectDefinitions(node, depth)
                ?? (node.TryGetProperty(CallerOwnedSchemaKeywords.Ref, out _)
                    ? InspectReference(node, depth)
                    : InspectTypedNode(node, depth));
        }

        private static string? InspectNames(JsonElement node)
        {
            var hasProperties = node.TryGetProperty(CallerOwnedSchemaKeywords.Properties, out var properties);
            if (hasProperties && properties.ValueKind != JsonValueKind.Object)
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
            }

            if (hasProperties && properties.EnumerateObject().Any(p => CallerOwnedArgumentInspector.IsForbiddenName(p.Name)))
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOwnerArgument;
            }

            if (!node.TryGetProperty(CallerOwnedSchemaKeywords.Required, out var required))
            {
                return null;
            }

            if (required.ValueKind != JsonValueKind.Array
                || required.EnumerateArray().Any(n => n.ValueKind != JsonValueKind.String))
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
            }

            var names = required.EnumerateArray().Select(n => n.GetString()!).ToList();
            if (names.Exists(CallerOwnedArgumentInspector.IsForbiddenName))
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOwnerArgument;
            }

            return names.TrueForAll(n => hasProperties && properties.TryGetProperty(n, out _))
                ? null
                : AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
        }

        private string? InspectDefinitions(JsonElement node, int depth) =>
            node.TryGetProperty(CallerOwnedSchemaKeywords.Definitions, out var definitions)
                ? InspectMembers(definitions, depth)
                : null;

        private string? InspectReference(JsonElement node, int depth)
        {
            if (node.EnumerateObject().Any(k =>
                    !AnnotationKeywords.Contains(k.Name)
                    && k.Name is not (CallerOwnedSchemaKeywords.Ref or CallerOwnedSchemaKeywords.Definitions))
                || CallerOwnedSchemaKeywords.Resolve(root, node) is not { ValueKind: JsonValueKind.Object } target
                || target.TryGetProperty(CallerOwnedSchemaKeywords.Ref, out _))
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
            }

            // The target may be outside every inspected position, so inspect it
            // here too. Recursive types refer back to a visited target.
            var pointer = node.GetProperty(CallerOwnedSchemaKeywords.Ref).GetString()!;
            return _visitedReferences.Add(pointer) ? InspectNode(target, depth + 1) : null;
        }

        private string? InspectTypedNode(JsonElement node, int depth)
        {
            if (!CallerOwnedSchemaKeywords.TryReadKind(node, out var kind))
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
            }

            if (node.EnumerateObject().Any(k => !IsKnownKeyword(k.Name, kind)))
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
            }

            switch (kind)
            {
                case CallerOwnedNodeKind.Object:
                    if (!node.TryGetProperty(CallerOwnedSchemaKeywords.AdditionalProperties, out var additional)
                        || additional.ValueKind != JsonValueKind.False)
                    {
                        return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOpen;
                    }

                    return node.TryGetProperty(CallerOwnedSchemaKeywords.Properties, out var properties)
                        ? InspectMembers(properties, depth)
                        : null;

                case CallerOwnedNodeKind.Array:
                    return node.TryGetProperty(CallerOwnedSchemaKeywords.Items, out var items)
                        ? InspectNode(items, depth + 1)
                        : AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOpen;

                case CallerOwnedNodeKind.Scalar:
                    return null;

                default:
                    return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOpen;
            }
        }

        private string? InspectMembers(JsonElement members, int depth)
        {
            if (members.ValueKind != JsonValueKind.Object)
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
            }

            foreach (var member in members.EnumerateObject())
            {
                var reason = InspectNode(member.Value, depth + 1);
                if (reason is not null)
                {
                    return reason;
                }
            }

            return null;
        }

        private static bool IsKnownKeyword(string keyword, CallerOwnedNodeKind kind) =>
            AnnotationKeywords.Contains(keyword)
            || ScalarConstraintKeywords.Contains(keyword)
            || keyword switch
            {
                CallerOwnedSchemaKeywords.Type or CallerOwnedSchemaKeywords.Definitions => true,
                CallerOwnedSchemaKeywords.Enum or CallerOwnedSchemaKeywords.Const => kind == CallerOwnedNodeKind.Scalar,
                CallerOwnedSchemaKeywords.Items => kind == CallerOwnedNodeKind.Array,
                CallerOwnedSchemaKeywords.Properties
                    or CallerOwnedSchemaKeywords.Required
                    or CallerOwnedSchemaKeywords.AdditionalProperties => kind == CallerOwnedNodeKind.Object,
                _ => false,
            };
    }
}
