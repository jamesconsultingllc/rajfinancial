using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Sole producer of <see cref="AiPreview"/> envelopes for write-preview AI
/// tools (B2 PR-D1 / AC4 — AB#657). Wraps a tool's structured payload, hashes
/// its canonical bytes, persists a confirmation-token row, and returns the
/// envelope with the freshly issued bearer token.
/// </summary>
/// <remarks>
/// <para>
/// Single source of truth for the canonicalize → hash → persist flow.
/// <c>SafetyAIFunction</c> is the only caller; <c>AiConfirmFunction</c>'s
/// claim path uses the same <see cref="PreviewPayloadCanonicalizer"/> so
/// hash parity is guaranteed.
/// </para>
/// </remarks>
internal sealed partial class ConfirmationTokenIssuer : IConfirmationTokenIssuer
{
    private static readonly JsonSerializerOptions SerializeOptions = new(JsonSerializerDefaults.Web);

    private readonly IConfirmationTokenStore _store;
    private readonly IOptionsMonitor<AiOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ConfirmationTokenIssuer> _logger;

    public ConfirmationTokenIssuer(
        IConfirmationTokenStore store,
        IOptionsMonitor<AiOptions> options,
        TimeProvider timeProvider,
        ILogger<ConfirmationTokenIssuer> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<AiPreview> IssueAsync(
        AiToolDescriptor previewDescriptor,
        object? rawPayload,
        string callerSubjectHash,
        string? entityId,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(previewDescriptor);
        ArgumentException.ThrowIfNullOrWhiteSpace(callerSubjectHash);

        ValidateDescriptor(previewDescriptor);
        var payloadType = previewDescriptor.PreviewPayloadType!;
        var confirmToolName = previewDescriptor.ConfirmToolName!;

        // Normalize empty/whitespace entityId to null so storage represents
        // "no bound entity" with a single canonical value. AiConfirmFunction's
        // re-check treats whitespace as unbound too — keeping both sides
        // aligned prevents an empty-string entityId from sneaking through
        // and forcing a confirm-time entity-recheck against a meaningless id.
        if (string.IsNullOrWhiteSpace(entityId))
        {
            entityId = null;
        }

        if (rawPayload is null)
        {
            throw new InvalidOperationException(
                $"WritePreview tool '{previewDescriptor.Name}' returned a null payload. " +
                "Preview tools must always return a non-null structured payload.");
        }

        using var span = AiSafetyTelemetry.StartSpan(_logger, AiSafetyTelemetry.SpanIssueToken, out var activity);
        activity?.SetTag(AiSafetyTelemetry.TagToolName, previewDescriptor.Name);
        activity?.SetTag(AiSafetyTelemetry.TagToolScope, previewDescriptor.Scope);

        // Inner WritePreview tools resolved via AIFunctionFactory.Create return
        // a JsonElement (the SDK serializes the delegate's return value). Tests
        // and direct callers may also pass a raw POCO. Canonicalize both into
        // a JsonElement that matches what the SDK would serialize, so the
        // payload-hash issued here matches what AiConfirmFunction sees later.
        // For the non-JsonElement path we additionally validate the runtime
        // type matches the registered PreviewPayloadType — this surfaces a
        // clean InvalidOperationException naming the descriptor + types
        // rather than letting JsonSerializer throw a less actionable
        // serialization error from deep inside System.Text.Json.
        JsonElement payloadElement;
        if (rawPayload is JsonElement je)
        {
            // JsonElement instances can be backed by a JsonDocument that is
            // owned by the SDK / inner tool's invocation scope. Once that
            // scope's document is disposed, accessing the element throws
            // ObjectDisposedException. Clone() returns a self-contained,
            // disposal-independent JsonElement we can safely hash, store on
            // the AiPreview envelope, and serialize at any later point.
            if (je.ValueKind == JsonValueKind.Undefined)
            {
                throw new InvalidOperationException(
                    $"WritePreview tool '{previewDescriptor.Name}' returned a JsonElement with " +
                    "ValueKind=Undefined. Preview tools must return a structured JSON payload.");
            }
            payloadElement = je.Clone();
        }
        else
        {
            if (!payloadType.IsInstanceOfType(rawPayload))
            {
                throw new InvalidOperationException(
                    $"WritePreview tool '{previewDescriptor.Name}' returned a payload of type " +
                    $"'{rawPayload.GetType().FullName}', which is not assignable to the declared " +
                    $"PreviewPayloadType '{payloadType.FullName}'.");
            }
            payloadElement = JsonSerializer.SerializeToElement(rawPayload, payloadType, SerializeOptions);
        }
        var payloadHash = PreviewPayloadCanonicalizer.Sha256Hex(payloadElement);

        var ttl = _options.CurrentValue.Safety.ConfirmTokenTtl;
        var issuedAt = _timeProvider.GetUtcNow();
        var expiresAt = issuedAt + ttl;

        var rawToken = await _store.IssueAsync(
            callerSubjectHash,
            previewDescriptor.Scope,
            previewDescriptor.Name,
            payloadHash,
            entityId,
            ttl,
            ct).ConfigureAwait(false);

        LogConfirmTokenIssued(
            previewDescriptor.Name,
            previewDescriptor.Scope,
            callerSubjectHash,
            payloadHash);

        return new AiPreview
        {
            ConfirmationToken = rawToken,
            Payload = payloadElement,
            PayloadHashSha256 = payloadHash,
            IssuedAt = issuedAt,
            ExpiresAt = expiresAt,
            ConfirmToolScope = previewDescriptor.Scope,
            ConfirmToolName = confirmToolName,
        };
    }

    private static void ValidateDescriptor(AiToolDescriptor descriptor)
    {
        if (descriptor.Kind != AiToolKind.WritePreview)
        {
            throw new InvalidOperationException(
                $"ConfirmationTokenIssuer.IssueAsync called with non-WritePreview tool " +
                $"'{descriptor.Name}' (Kind={descriptor.Kind}). Registry validation should " +
                "have prevented this.");
        }

        if (descriptor.PreviewPayloadType is null)
        {
            throw new InvalidOperationException(
                $"WritePreview tool '{descriptor.Name}' has null PreviewPayloadType. " +
                "Registry validation should have rejected this descriptor at startup.");
        }

        if (string.IsNullOrWhiteSpace(descriptor.ConfirmToolName))
        {
            throw new InvalidOperationException(
                $"WritePreview tool '{descriptor.Name}' has null/empty ConfirmToolName. " +
                "Registry validation should have rejected this descriptor at startup.");
        }
    }
}
