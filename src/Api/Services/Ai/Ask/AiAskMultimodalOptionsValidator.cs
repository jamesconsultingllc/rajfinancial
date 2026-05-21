using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace RajFinancial.Api.Services.Ai.Ask;

/// <summary>
/// Validates <see cref="AiAskMultimodalOptions"/>. All limits must be positive; the total
/// limit must not be smaller than a single per-attachment limit (otherwise no single
/// max-sized attachment could ever be accepted); the allow-list must be non-empty so a
/// misconfigured environment cannot silently accept arbitrary MIME types. (AB#688)
/// </summary>
internal sealed class AiAskMultimodalOptionsValidator : IValidateOptions<AiAskMultimodalOptions>
{
    public ValidateOptionsResult Validate(string? name, AiAskMultimodalOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.MaxAttachmentBytes <= 0)
        {
            failures.Add($"{AiAskMultimodalOptions.SectionName}:MaxAttachmentBytes must be positive.");
        }

        if (options.MaxTotalBytes <= 0)
        {
            failures.Add($"{AiAskMultimodalOptions.SectionName}:MaxTotalBytes must be positive.");
        }

        if (options.MaxAttachmentBytes > 0 && options.MaxTotalBytes > 0
            && options.MaxTotalBytes < options.MaxAttachmentBytes)
        {
            failures.Add(
                $"{AiAskMultimodalOptions.SectionName}:MaxTotalBytes ({options.MaxTotalBytes}) must be >= " +
                $"MaxAttachmentBytes ({options.MaxAttachmentBytes}); otherwise no single max-sized " +
                "attachment could ever be accepted.");
        }

        if (options.MaxAttachmentCount <= 0)
        {
            failures.Add($"{AiAskMultimodalOptions.SectionName}:MaxAttachmentCount must be positive.");
        }

        if (options.AllowedMediaTypes is null || options.AllowedMediaTypes.Count == 0)
        {
            failures.Add(
                $"{AiAskMultimodalOptions.SectionName}:AllowedMediaTypes must contain at least one " +
                "entry; an empty allow-list would either reject all requests or — if mishandled — " +
                "accept arbitrary MIME types.");
        }
        else
        {
            for (var i = 0; i < options.AllowedMediaTypes.Count; i++)
            {
                var entry = options.AllowedMediaTypes[i];
                if (string.IsNullOrWhiteSpace(entry)
                    || !MediaTypeHeaderValue.TryParse(entry, out var parsed)
                    || parsed is null
                    || string.IsNullOrEmpty(parsed.Type.ToString())
                    || string.IsNullOrEmpty(parsed.SubType.ToString())
                    || parsed.Parameters.Count > 0
                    || parsed.MatchesAllTypes
                    || parsed.MatchesAllSubTypes)
                {
                    failures.Add(
                        $"{AiAskMultimodalOptions.SectionName}:AllowedMediaTypes[{i}] " +
                        $"('{entry}') must be a bare '<type>/<subtype>' media type with no " +
                        "parameters and no wildcards (the parser uses exact-match comparison).");
                }
            }
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
