using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Checks at run time that the arguments of an
/// <see cref="EntityScopeRequirement.CallerOwned"/> call have the shape the tool's
/// schema declares.
/// </summary>
/// <remarks>
/// The argument binder parses text into an object when the parameter is one, so
/// a name check on the raw values could miss a name that the tool then receives.
/// This check refuses arguments the schema does not declare, text where the
/// schema declares an object or array, and text that is itself a JSON object or
/// array. Sequences that are not materialized are refused, because they can
/// yield different items to the check and to the tool.
/// </remarks>
internal static class CallerOwnedArgumentMatcher
{
    // Lenient on purpose: anything a permissive parser would accept counts as JSON.
    private static readonly JsonDocumentOptions EmbeddedJsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = int.MaxValue,
    };

    /// <summary>
    /// Returns <c>null</c> when <paramref name="arguments"/> match
    /// <paramref name="schema"/>, otherwise one of the fixed
    /// <c>AiSafetyTelemetry.ErrorTypeCallerOwnedArgument*</c> reason codes.
    /// </summary>
    internal static string? Match(IEnumerable<KeyValuePair<string, object?>>? arguments, JsonElement schema) =>
        arguments is null || schema.ValueKind != JsonValueKind.Object
            ? AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable
            : new Walk(schema).MatchMembers(arguments, schema, depth: 0);

    private sealed class Walk(JsonElement root)
    {
        private int _budget = CallerOwnedArgumentInspector.MaxNodes;

        internal string? MatchMembers(IEnumerable<KeyValuePair<string, object?>> members, JsonElement node, int depth)
        {
            var declared = node.TryGetProperty(CallerOwnedSchemaKeywords.Properties, out var properties)
                && properties.ValueKind == JsonValueKind.Object;
            foreach (var (name, value) in members)
            {
                if (!declared || !properties.TryGetProperty(name, out var memberNode))
                {
                    return AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUndeclared;
                }

                var reason = MatchValue(value, memberNode, depth + 1);
                if (reason is not null)
                {
                    return reason;
                }
            }

            return null;
        }

        private string? MatchValue(object? value, JsonElement node, int depth)
        {
            if (--_budget < 0
                || depth > CallerOwnedArgumentInspector.MaxDepth
                || ResolveNode(node) is not { } resolved
                || !CallerOwnedSchemaKeywords.TryReadKind(resolved, out var kind)
                || kind == CallerOwnedNodeKind.Untyped)
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable;
            }

            switch (ToPlainValue(value))
            {
                case null:
                    return null;
                case string text:
                    return MatchText(text, kind);
                case var scalar when CallerOwnedArgumentInspector.IsScalar(scalar):
                    return kind == CallerOwnedNodeKind.Scalar ? null : AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch;
                case List<KeyValuePair<string, object?>> members:
                    return kind == CallerOwnedNodeKind.Object
                        ? MatchMembers(members, resolved, depth)
                        : AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch;
                case List<object?> items:
                    return kind == CallerOwnedNodeKind.Array
                        ? MatchItems(items, resolved, depth)
                        : AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch;
                default:
                    return AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable;
            }
        }

        private string? MatchItems(List<object?> items, JsonElement node, int depth)
        {
            if (!node.TryGetProperty(CallerOwnedSchemaKeywords.Items, out var itemNode))
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable;
            }

            foreach (var item in items)
            {
                var reason = MatchValue(item, itemNode, depth + 1);
                if (reason is not null)
                {
                    return reason;
                }
            }

            return null;
        }

        private JsonElement? ResolveNode(JsonElement node)
        {
            JsonElement? resolved = node.ValueKind == JsonValueKind.Object
                && node.TryGetProperty(CallerOwnedSchemaKeywords.Ref, out _)
                    ? CallerOwnedSchemaKeywords.Resolve(root, node)
                    : node;
            return resolved is { ValueKind: JsonValueKind.Object } ? resolved : null;
        }

        private static string? MatchText(string text, CallerOwnedNodeKind kind)
        {
            if (kind != CallerOwnedNodeKind.Scalar)
            {
                return AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch;
            }

            return IsJsonObjectOrArray(text) ? AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentEmbeddedJson : null;
        }

        /// <summary>
        /// Reduces every supported representation (JSON element, JSON node, .NET
        /// collection) to null, a scalar, a list of named members or a list of items,
        /// one level at a time. Duplicate member names are kept, so each is checked.
        /// Any other value is returned unchanged.
        /// </summary>
        private static object? ToPlainValue(object? value) => value switch
        {
            JsonElement element => FromElement(element),
            JsonObject obj => ToMembers(obj.Select(p => KeyValuePair.Create(p.Key, (object?)p.Value))),
            JsonArray array => array.Cast<object?>().ToList(),
            JsonValue scalar => FromElement(JsonSerializer.SerializeToElement(scalar)),
            IDictionary dictionary when dictionary.Keys.Cast<object>().All(k => k is string) =>
                ToMembers(dictionary.Keys.Cast<string>().Select(k => KeyValuePair.Create(k, dictionary[k]))),
            IDictionary => value,
            IReadOnlyDictionary<string, object?> dictionary => ToMembers(dictionary),
            ICollection collection => collection.Cast<object?>().ToList(),
            _ => value,
        };

        private static bool IsJsonObjectOrArray(string text)
        {
            if (!text.Contains('{') && !text.Contains('['))
            {
                return false;
            }

            try
            {
                using var document = JsonDocument.Parse(text, EmbeddedJsonOptions);
                return document.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array;
            }
            catch (JsonException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                // Not valid UTF-16, so it cannot be read either way: refuse.
                return true;
            }
        }

        private static object? FromElement(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.String => element.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => 0, // The kind is what matters here, not the amount.
            JsonValueKind.Array => element.EnumerateArray().Select(e => (object?)e).ToList(),
            JsonValueKind.Object => ToMembers(element.EnumerateObject().Select(p => KeyValuePair.Create(p.Name, (object?)p.Value))),
            _ => element,
        };

        private static List<KeyValuePair<string, object?>> ToMembers(IEnumerable<KeyValuePair<string, object?>> members) => [.. members];
    }
}
