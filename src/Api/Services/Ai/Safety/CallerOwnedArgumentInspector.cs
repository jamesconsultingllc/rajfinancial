using System.Collections;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Pure inspector backing <see cref="EntityScopeRequirement.CallerOwned"/>:
/// does a tool call carry an argument whose name suggests a target other than the
/// signed-in caller?
/// </summary>
/// <remarks>
/// <para>
/// Defense in depth. The boundary is that a caller-owned tool takes its owner
/// from <see cref="VerifiedCaller"/> only; a name list can never be complete.
/// The list is deliberately broad: it also refuses harmless names such as
/// <c>username_hint</c> or <c>owners_count</c>. Rename such a parameter.
/// </para>
/// <para>
/// A name is split into words after Unicode compatibility normalization (NFKC),
/// at case changes, separators and digits. It is refused when a word contains
/// a term for a person or group (owner, user, entity, household, holder, member,
/// grantee, customer, tenant, principal), or when the name holds an identity term
/// such as object id, client id or subject. The check applies at every nesting
/// level of the argument values.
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

    // Matched inside a word, which also covers plurals and joined lower-case
    // forms such as "owneruserid". Not matched across words, so "status_error" passes.
    private static readonly string[] OwnerStems = 
    [
        "owner", "user", "entity", "entities", "household", "holder", "member",
        "grantee", "customer", "tenant", "principal",
    ];

    // Matched anywhere in the joined name, so "objectId" and "object_id" both match.
    private static readonly string[] IdentityTerms = ["objectid", "clientid", "subject"];

    private static readonly string[] ObjectIdAbbreviations = ["oid", "oids"];

    /// <summary>
    /// Returns <c>true</c> when <paramref name="name"/> suggests an owner, another
    /// person or group, or a caller identity, or cannot be normalized (fail closed).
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

        // Capitals followed by lower case are ambiguous ("XMLUser", "USERid"), so read both ways.
        var words = SplitWords(normalized, StartsNewWord);
        words.AddRange(SplitWords(normalized, StartsNewWordAfterCapitals));
        var joined = string.Concat(normalized.Where(char.IsLetterOrDigit)).ToLowerInvariant();

        // The start and end of the joined name catch unusual casing such as "OwNeR".
        return words.Exists(w => ObjectIdAbbreviations.Contains(w) || OwnerStems.Any(s => w.Contains(s, StringComparison.Ordinal)))
            || OwnerStems.Any(s => joined.StartsWith(s, StringComparison.Ordinal) || joined.EndsWith(s, StringComparison.Ordinal))
            || ObjectIdAbbreviations.Contains(joined)
            || IdentityTerms.Any(t => joined.Contains(t, StringComparison.Ordinal));
    }

    private static List<string> SplitWords(string name, Func<string, int, bool> startsNewWord)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (word.Length > 0 && startsNewWord(name, i))
            {
                words.Add(word.ToString());
                word.Clear();
            }

            if (char.IsLetter(name[i]))
            {
                word.Append(char.ToLowerInvariant(name[i]));
            }
        }

        if (word.Length > 0)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    // Called only inside a word, so the previous character is a letter.
    private static bool StartsNewWord(string name, int index)
    {
        if (!char.IsLetter(name[index]))
        {
            return true;
        }

        if (!char.IsUpper(name[index]))
        {
            return false;
        }

        // "ownerUser" splits before U; "XMLUser" splits before the U that starts a word.
        return !char.IsUpper(name[index - 1])
            || (index + 1 < name.Length && char.IsLower(name[index + 1]));
    }

    // "filterOWNERid" splits before O and before i. A single capital stays with its word.
    private static bool StartsNewWordAfterCapitals(string name, int index)
    {
        if (!char.IsLetter(name[index]))
        {
            return true;
        }

        return char.IsUpper(name[index])
            ? !char.IsUpper(name[index - 1])
            : index > 1 && char.IsUpper(name[index - 1]) && char.IsUpper(name[index - 2]);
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

    internal static bool IsScalar(object value) =>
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
}
