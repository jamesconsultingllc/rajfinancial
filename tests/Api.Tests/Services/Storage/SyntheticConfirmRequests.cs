using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>Synthetic issue and claim requests that the confirm-token store tests send.</summary>
internal static class SyntheticConfirmRequests
{
    private const string TOOL_SCOPE = "example-scope";
    private const string TOOL_NAME = "example-tool";
    public const int Sha256HexLength = 64;

    private static readonly string IssuedPayloadHash = new('a', Sha256HexLength);
    private static readonly string ClaimedPayloadHash = new('b', Sha256HexLength);
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    public static Task<string> IssueAsync(IConfirmationTokenStore store) => store.IssueAsync(
        callerSubjectHash: SyntheticStoreInputs.SubjectHash,
        toolScope: TOOL_SCOPE,
        toolName: TOOL_NAME,
        payloadHashSha256: IssuedPayloadHash,
        entityId: null,
        ttl: Ttl,
        ct: CancellationToken.None);

    public static Task<ConfirmTokenClaimResult> ClaimAsync(IConfirmationTokenStore store) => store.ClaimAsync(
        SyntheticStoreInputs.RawToken,
        SyntheticStoreInputs.SubjectHash,
        ClaimedPayloadHash,
        CancellationToken.None);
}
