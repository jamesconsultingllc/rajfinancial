using System.Collections;
using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Pure inspector backing <see cref="EntityScopeRequirement.CallerOwned"/>:
/// does a tool call (or a tool's input schema) carry an argument that names a
/// target other than the signed-in caller?
/// </summary>
/// <remarks>
/// <para>
/// A caller-owned tool derives its target from the authenticated caller only,
/// so any argument named like an entity id, household id, owner or user is
/// rejected. Names are compared after Unicode compatibility normalization
/// (NFKC), case folding and removal of every non-letter, non-digit character, so
/// <c>entity_id</c>, <c>EntityId</c>, <c>ENTITY-ID</c> and <c>entity.id</c> all
/// match. The check applies at every nesting level of the argument values.
/// </para>
/// <para>
/// Fail closed: a value shape the inspector does not recognise, a name it cannot
/// normalize, nesting deeper than <see cref="MaxDepth"/> or more than
/// <see cref="MaxNodes"/> visited nodes all count as a rejection. The returned
/// reason is a fixed code; argument names and values never leave this class.
/// </para>
/// </remarks>
internal static class CallerOwnedArgumentInspector
{
    /// <summary>Deepest nesting level inspected before the call is rejected.</summary>
    internal const int MaxDepth = 32;

    /// <summary>Most values or schema nodes visited before the call is rejected.</summary>
    internal const int MaxNodes = 4096;

    private const string SchemaPropertiesKeyword = "properties";

    private static readonly FrozenSet<string> ForbiddenNormalizedNames = new[]
    {
        "entityid",
        "householdid",
        "owner",
        "ownerid",
        "user",
        "userid",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Returns <c>true</c> when <paramref name="name"/> names an entity id,
    /// household id, owner or user under any casing or separator, or cannot be
    /// normalized (fail closed).
    /// </summary>
    internal static bool IsForbiddenName(string? name)
    {
        if (name is null)
        {
            return true;
        }

        string normalized;
        try
        {
            normalized = name.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            return true;
        }

        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized.Where(char.IsLetterOrDigit))
        {
            sb.Append(char.ToLowerInvariant(c));
        }

        return ForbiddenNormalizedNames.Contains(sb.ToString());
    }

    /// <summary>
    /// Inspects every argument name and nested value. Returns <c>null</c> when
    /// the call is clean, otherwise
    /// <see cref="AiSafetyTelemetry.ErrorTypeCallerOwnedForbiddenArgument"/> or
    /// <see cref="AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable"/>.
    /// </summary>
    internal static string? InspectArguments(IEnumerable<KeyValuePair<string, object?>>? arguments)
    {
        if (arguments is null)
        {
            return AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable;
        }

        var budget = MaxNodes;
        return InspectStringKeyedPairs(arguments, depth: 0, ref budget);
    }

    /// <summary>
    /// Inspects a tool input JSON schema for any declared property whose name
    /// is forbidden on a caller-owned tool, at any nesting level. Returns
    /// <c>null</c> when clean, otherwise
    /// <see cref="AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOwnerArgument"/> or
    /// <see cref="AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable"/>.
    /// </summary>
    internal static string? InspectSchema(JsonElement schema)
    {
        var budget = MaxNodes;
        return InspectSchemaNode(schema, depth: 0, ref budget);
    }

    private static string? InspectStringKeyedPairs(
        IEnumerable<KeyValuePair<string, object?>> pairs,
        int depth,
        ref int budget)
    {
        foreach (var (key, value) in pairs)
        {
            var reason = InspectNamedValue(key, value, depth, ref budget);
            if (reason is not null)
            {
                return reason;
            }
        }

        return null;
    }

    private static string? InspectNamedValue(string? name, object? value, int depth, ref int budget)
    {
        if (IsForbiddenName(name))
        {
            return AiSafetyTelemetry.ErrorTypeCallerOwnedForbiddenArgument;
        }

        return InspectValue(value, depth + 1, ref budget);
    }

    private static string? InspectValue(object? value, int depth, ref int budget)
    {
        if (--budget < 0 || depth > MaxDepth)
        {
            return AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable;
        }

        return value switch
        {
            null => null,
            _ when IsScalar(value) => null,
            JsonElement element => InspectJsonElement(element, depth, ref budget),
            JsonNode node => InspectJsonNode(node, depth, ref budget),
            IEnumerable<KeyValuePair<string, object?>> pairs => InspectStringKeyedPairs(pairs, depth, ref budget),
            IDictionary dictionary => InspectDictionary(dictionary, depth, ref budget),
            IEnumerable sequence => InspectSequence(sequence, depth, ref budget),
            _ => AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable,
        };
    }

    private static bool IsScalar(object value) =>
        value is string or decimal or Guid or DateTime or DateTimeOffset or TimeSpan or DateOnly or TimeOnly or Enum
        || value.GetType().IsPrimitive;

    private static string? InspectDictionary(IDictionary dictionary, int depth, ref int budget)
    {
        foreach (DictionaryEntry entry in dictionary)
        {
            string? reason = entry.Key switch
            {
                string name => InspectNamedValue(name, entry.Value, depth, ref budget),
                _ when IsScalar(entry.Key) => InspectValue(entry.Value, depth + 1, ref budget),
                _ => AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable,
            };
            if (reason is not null)
            {
                return reason;
            }
        }

        return null;
    }

    private static string? InspectSequence(IEnumerable sequence, int depth, ref int budget)
    {
        foreach (var item in sequence)
        {
            var reason = InspectValue(item, depth + 1, ref budget);
            if (reason is not null)
            {
                return reason;
            }
        }

        return null;
    }

    private static string? InspectJsonElement(JsonElement element, int depth, ref int budget)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var reason = InspectNamedValue(property.Name, property.Value, depth, ref budget);
                    if (reason is not null)
                    {
                        return reason;
                    }
                }
                return null;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    var reason = InspectValue(item, depth + 1, ref budget);
                    if (reason is not null)
                    {
                        return reason;
                    }
                }
                return null;

            default:
                return null;
        }
    }

    private static string? InspectJsonNode(JsonNode node, int depth, ref int budget)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, child) in obj)
                {
                    var reason = InspectNamedValue(name, child, depth, ref budget);
                    if (reason is not null)
                    {
                        return reason;
                    }
                }
                return null;

            case JsonArray array:
                return InspectSequence(array, depth, ref budget);

            case JsonValue scalar when IsScalarJsonKind(scalar.GetValueKind()):
                return null;

            default:
                return AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable;
        }
    }

    private static bool IsScalarJsonKind(JsonValueKind kind) =>
        kind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True
            or JsonValueKind.False or JsonValueKind.Null;

    private static string? InspectSchemaNode(JsonElement node, int depth, ref int budget)
    {
        if (--budget < 0 || depth > MaxDepth)
        {
            return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaUncheckable;
        }

        return node.ValueKind switch
        {
            JsonValueKind.Object => InspectSchemaObject(node, depth, ref budget),
            JsonValueKind.Array => InspectSchemaArray(node, depth, ref budget),
            _ => null,
        };
    }

    private static string? InspectSchemaObject(JsonElement node, int depth, ref int budget)
    {
        foreach (var keyword in node.EnumerateObject())
        {
            if (string.Equals(keyword.Name, SchemaPropertiesKeyword, StringComparison.Ordinal)
                && keyword.Value.ValueKind == JsonValueKind.Object
                && keyword.Value.EnumerateObject().Any(p => IsForbiddenName(p.Name)))
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOwnerArgument;
            }

            var reason = InspectSchemaNode(keyword.Value, depth + 1, ref budget);
            if (reason is not null)
            {
                return reason;
            }
        }

        return null;
    }

    private static string? InspectSchemaArray(JsonElement node, int depth, ref int budget)
    {
        foreach (var item in node.EnumerateArray())
        {
            var reason = InspectSchemaNode(item, depth + 1, ref budget);
            if (reason is not null)
            {
                return reason;
            }
        }

        return null;
    }
}
