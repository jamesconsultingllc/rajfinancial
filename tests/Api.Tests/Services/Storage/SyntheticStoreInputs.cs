namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>Synthetic, non-sensitive caller inputs shared by the Table store tests.</summary>
internal static class SyntheticStoreInputs
{
    public const string UserHash = "user-hash";

    // The form of a production subject hash (64 lowercase hex characters), so the confirm store's partition key is
    // its first 32 characters, as in production. Not derived from any real subject.
    public const string SubjectHash = SubjectHashPartition + "fedcba9876543210fedcba9876543210";

    // The first half of SubjectHash: the partition the confirm store should derive from it. The second half differs,
    // so a partition taken from any other part of the hash does not match.
    public const string SubjectHashPartition = "0123456789abcdef0123456789abcdef";
    public const string RawToken = "raw-token";
}
