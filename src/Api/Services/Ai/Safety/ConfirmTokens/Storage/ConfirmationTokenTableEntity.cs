using Azure;
using Azure.Data.Tables;

namespace RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;

internal sealed class ConfirmationTokenTableEntity : ITableEntity
{
    public string PartitionKey { get; set; } = string.Empty;
    public string RowKey { get; set; } = string.Empty;
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }

    public int State { get; set; }
    public string CallerSubjectHash { get; set; } = string.Empty;
    public string ToolScope { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string PayloadHashSha256 { get; set; } = string.Empty;
    public DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? InFlightSince { get; set; }
    public string? EntityId { get; set; }
    public string? ResultPayloadJson { get; set; }

    public static ConfirmationTokenTableEntity FromEntry(ConfirmationTokenEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var partitionKey = entry.CallerSubjectHash.Length >= 32
            ? entry.CallerSubjectHash[..32]
            : entry.CallerSubjectHash;
        return new ConfirmationTokenTableEntity
        {
            PartitionKey = partitionKey,
            RowKey = entry.TokenSha256,
            ETag = string.IsNullOrEmpty(entry.ETag) ? default : new ETag(entry.ETag),
            State = (int)entry.State,
            CallerSubjectHash = entry.CallerSubjectHash,
            ToolScope = entry.ToolScope,
            ToolName = entry.ToolName,
            PayloadHashSha256 = entry.PayloadHashSha256,
            IssuedAt = entry.IssuedAt,
            ExpiresAt = entry.ExpiresAt,
            InFlightSince = entry.InFlightSince,
            EntityId = entry.EntityId,
            ResultPayloadJson = entry.ResultPayloadJson,
        };
    }

    public ConfirmationTokenEntry ToEntry()
    {
        return new ConfirmationTokenEntry
        {
            TokenSha256 = RowKey,
            CallerSubjectHash = CallerSubjectHash,
            ToolScope = ToolScope,
            ToolName = ToolName,
            PayloadHashSha256 = PayloadHashSha256,
            State = (ConfirmationTokenState)State,
            IssuedAt = IssuedAt,
            ExpiresAt = ExpiresAt,
            InFlightSince = InFlightSince,
            EntityId = EntityId,
            ResultPayloadJson = ResultPayloadJson,
            ETag = ETag == default ? null : ETag.ToString(),
        };
    }
}
