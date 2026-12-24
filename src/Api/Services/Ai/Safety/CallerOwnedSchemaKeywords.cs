using System.Text.Json;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>What a schema node describes, for the caller-owned checks.</summary>
internal enum CallerOwnedNodeKind
{
    /// <summary>The node has no type.</summary>
    Untyped = 0,

    /// <summary>Text, number, boolean, null, or a fixed list of those.</summary>
    Scalar = 1,

    /// <summary>An object, possibly nullable.</summary>
    Object = 2,

    /// <summary>An array, possibly nullable.</summary>
    Array = 3,
}

/// <summary>
/// JSON-schema reading shared by <see cref="CallerOwnedSchemaInspector"/> and
/// <see cref="CallerOwnedArgumentMatcher"/>, so both read a node the same way.
/// </summary>
internal static class CallerOwnedSchemaKeywords
{
    internal const string Type = "type";
    internal const string Properties = "properties";
    internal const string Required = "required";
    internal const string AdditionalProperties = "additionalProperties";
    internal const string Items = "items";
    internal const string Enum = "enum";
    internal const string Const = "const";
    internal const string Ref = "$ref";
    internal const string Definitions = "$defs";
    internal const string ObjectType = "object";

    private const string ArrayType = "array";
    private const string NullType = "null";
    private const string LocalReferencePrefix = "#/";

    /// <summary>
    /// Reads the node's kind. Returns <c>false</c> when the type is not
    /// understood, or mixes an object or array with another type.
    /// </summary>
    internal static bool TryReadKind(JsonElement node, out CallerOwnedNodeKind kind)
    {
        kind = CallerOwnedNodeKind.Untyped;
        if (!node.TryGetProperty(Type, out var type))
        {
            return TryReadFixedValues(node, ref kind);
        }

        var names = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().ToList() : [type];
        if (names.Count == 0 || names.Exists(n => n.ValueKind != JsonValueKind.String))
        {
            return false;
        }

        // Nullability does not change the kind; only a node that is just "null" is a scalar.
        var kinds = names
            .Select(n => n.GetString()!)
            .Where(n => names.Count == 1 || n != NullType)
            .Select(ReadTypeName)
            .Distinct()
            .ToList();
        if (kinds is not [{ } single])
        {
            return false;
        }

        kind = single;
        return true;
    }

    /// <summary>
    /// Returns the target of the node's <c>$ref</c>, or <c>null</c> when it is not
    /// a pointer (<c>#/...</c>) to an existing place in the same schema.
    /// </summary>
    internal static JsonElement? Resolve(JsonElement root, JsonElement node)
    {
        if (!node.TryGetProperty(Ref, out var reference)
            || reference.ValueKind != JsonValueKind.String
            || reference.GetString() is not { } pointer
            || !pointer.StartsWith(LocalReferencePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var current = root;
        foreach (var segment in pointer[LocalReferencePrefix.Length..].Split('/'))
        {
            var name = Uri.UnescapeDataString(segment).Replace("~1", "/").Replace("~0", "~");
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
            {
                return null;
            }
        }

        return current;
    }

    private static bool TryReadFixedValues(JsonElement node, ref CallerOwnedNodeKind kind)
    {
        var values = new List<JsonElement>();
        if (node.TryGetProperty(Const, out var constant))
        {
            values.Add(constant);
        }

        if (node.TryGetProperty(Enum, out var list))
        {
            if (list.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            values.AddRange(list.EnumerateArray());
        }

        if (values.Exists(v => v.ValueKind is JsonValueKind.Object or JsonValueKind.Array))
        {
            return false;
        }

        kind = values.Count > 0 ? CallerOwnedNodeKind.Scalar : CallerOwnedNodeKind.Untyped;
        return true;
    }

    private static CallerOwnedNodeKind? ReadTypeName(string name) => name switch
    {
        ObjectType => CallerOwnedNodeKind.Object,
        ArrayType => CallerOwnedNodeKind.Array,
        "string" or "number" or "integer" or "boolean" or NullType => CallerOwnedNodeKind.Scalar,
        _ => null,
    };
}
