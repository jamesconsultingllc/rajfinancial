using System.Text.Json;
using System.Text.RegularExpressions;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Citation;

/// <summary>
/// Pure parse+shape-validation helpers for the citation decorator. Extracted
/// from <see cref="CitationValidatingChatClient"/> to keep its type fan-out
/// under the Sonar S1200 ceiling and to isolate the JSON-deserialization
/// classification (malformed-JSON vs missing-required-property) for unit
/// testing.
/// </summary>
internal static partial class CitationResponseParser
{
    private static readonly JsonSerializerOptions DeserializeOptions = new(JsonSerializerDefaults.Web);

    // Tolerates Windows (\r\n) and Unix (\n) line endings around fence boundaries —
    // model providers vary, and \r\n-wrapped JSON would otherwise fail StripCodeFence
    // and surface as MalformedJson despite a well-formed payload. IgnoreCase covers ```JSON.
    [GeneratedRegex(
        @"^\s*```(?:json)?\s*\r?\n?([\s\S]*?)\r?\n?```\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CodeFenceRegex();

    /// <summary>
    /// Strips a single leading/trailing markdown code fence if present;
    /// returns the inner payload otherwise the original text unchanged.
    /// </summary>
    public static string StripCodeFence(string text)
    {
        var match = CodeFenceRegex().Match(text);
        return match.Success ? match.Groups[1].Value : text;
    }

    /// <summary>
    /// Parses the model response payload and runs structural validation
    /// (required fields, non-empty answer/question, non-null citations).
    /// Returns <see cref="ValidationResult.Success"/> when the payload is
    /// well-formed and structurally complete; the caller (citation decorator)
    /// then runs the numeric-traceability validation. Returns a
    /// <see cref="FailureKind.MalformedJson"/> or
    /// <see cref="FailureKind.SchemaMismatch"/> failure otherwise.
    /// </summary>
    public static ValidationResult ParseAndValidateShape(string payload, out AiAnsweredQuestion? parsed)
    {
        parsed = null;

        AiAnsweredQuestion? deserialized;
        try
        {
            deserialized = JsonSerializer.Deserialize<AiAnsweredQuestion>(payload, DeserializeOptions);
        }
        catch (JsonException)
        {
            // System.Text.Json throws JsonException for BOTH syntactically
            // invalid JSON AND schema problems on required members (a
            // well-formed payload missing Answer, Question, or Citations).
            // Re-parse as raw JsonDocument to disambiguate: parse success
            // means the payload is well-formed and the original throw was
            // a missing required property (SchemaMismatch); parse failure
            // means the payload is malformed JSON.
            try
            {
                using var _ = JsonDocument.Parse(payload);
                return AiCitationValidator.SchemaMismatch("missing_required_property");
            }
            catch (JsonException)
            {
                return AiCitationValidator.MalformedJson("invalid_json");
            }
        }

        if (deserialized is null)
        {
            return AiCitationValidator.SchemaMismatch("null_payload");
        }

        // System.Text.Json's `required` enforcement only catches a property
        // that is *absent* — `"Answer": null` or `"Answer": ""` sails through.
        if (string.IsNullOrWhiteSpace(deserialized.Answer))
        {
            return AiCitationValidator.SchemaMismatch("missing_answer");
        }
        if (string.IsNullOrWhiteSpace(deserialized.Question))
        {
            return AiCitationValidator.SchemaMismatch("missing_question");
        }
        if (deserialized.Citations is null)
        {
            return AiCitationValidator.SchemaMismatch("null_citations");
        }

        parsed = deserialized;
        return ValidationResult.Success;
    }
}
