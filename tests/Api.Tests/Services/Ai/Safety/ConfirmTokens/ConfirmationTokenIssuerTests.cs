using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.ConfirmTokens;

/// <summary>
/// Unit tests for <see cref="ConfirmationTokenIssuer"/> (B2 PR-D1 — AB#657).
/// Covers descriptor invariants, payload-shape rejection, hash parity with
/// <see cref="PreviewPayloadCanonicalizer"/>, TTL → ExpiresAt math, and
/// store interaction (caller hash + entity binding flow through unchanged).
/// </summary>
public class ConfirmationTokenIssuerTests
{
    private const string CallerHash = "caller-subject-hash-43-chars-base64url-padded-x";

    private sealed record TransferPayload(string FromAccount, string ToAccount, decimal Amount);

    [Fact]
    public async Task IssueAsync_HappyPath_ReturnsEnvelopeWithCanonicalHashAndPersistsRow()
    {
        var (issuer, store, time, descriptor) = Build();
        var payload = new TransferPayload("acct-A", "acct-B", 100m);

        var preview = await issuer.IssueAsync(descriptor, payload, CallerHash, entityId: "hh-1", CancellationToken.None);

        var expectedHash = PreviewPayloadCanonicalizer.Sha256Hex(
            JsonSerializer.SerializeToElement(payload, typeof(TransferPayload), new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        preview.PayloadHashSha256.Should().Be(expectedHash);
        preview.ConfirmToolScope.Should().Be(descriptor.Scope);
        preview.ConfirmToolName.Should().Be(descriptor.ConfirmToolName);
        preview.IssuedAt.Should().Be(time.GetUtcNow());
        preview.ExpiresAt.Should().Be(time.GetUtcNow() + TimeSpan.FromMinutes(5));
        preview.ConfirmationToken.Should().NotBeNullOrWhiteSpace();
        preview.Payload.GetProperty("fromAccount").GetString().Should().Be("acct-A");

        store.LastCall.Should().NotBeNull();
        store.LastCall!.CallerSubjectHash.Should().Be(CallerHash);
        store.LastCall.ToolScope.Should().Be(descriptor.Scope);
        store.LastCall.ToolName.Should().Be(descriptor.Name);
        store.LastCall.PayloadHashSha256.Should().Be(expectedHash);
        store.LastCall.EntityId.Should().Be("hh-1");
        store.LastCall.Ttl.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task IssueAsync_RejectsNonWritePreviewKind()
    {
        var (issuer, _, _, _) = Build();
        var bad = new AiToolDescriptor(
            "diag", "diag_read", _ => AIFunctionFactory.Create(() => "x", name: "diag_read"),
            AiToolKind.Read, EntityScopeRequirement.None);

        var act = async () => await issuer.IssueAsync(bad, new TransferPayload("a", "b", 1m), CallerHash, null, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*non-WritePreview*");
    }

    [Fact]
    public async Task IssueAsync_RejectsNullPreviewPayloadType()
    {
        var (issuer, _, _, _) = Build();
        var bad = new AiToolDescriptor(
            "money", "money_transfer_preview", _ => AIFunctionFactory.Create(() => "x", name: "money_transfer_preview"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresHouseholdClaim,
            ConfirmToolName: "money_transfer_confirm",
            PreviewPayloadType: null);

        var act = async () => await issuer.IssueAsync(bad, new TransferPayload("a", "b", 1m), CallerHash, null, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*null PreviewPayloadType*");
    }

    [Fact]
    public async Task IssueAsync_RejectsNullConfirmToolName()
    {
        var (issuer, _, _, _) = Build();
        var bad = new AiToolDescriptor(
            "money", "money_transfer_preview", _ => AIFunctionFactory.Create(() => "x", name: "money_transfer_preview"),
            AiToolKind.WritePreview, EntityScopeRequirement.RequiresHouseholdClaim,
            ConfirmToolName: null,
            PreviewPayloadType: typeof(TransferPayload));

        var act = async () => await issuer.IssueAsync(bad, new TransferPayload("a", "b", 1m), CallerHash, null, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*ConfirmToolName*");
    }

    [Fact]
    public async Task IssueAsync_RejectsNullPayload()
    {
        var (issuer, _, _, descriptor) = Build();

        var act = async () => await issuer.IssueAsync(descriptor, rawPayload: null, CallerHash, null, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*null payload*");
    }

    [Fact]
    public async Task IssueAsync_AcceptsAlreadySerializedJsonElement()
    {
        var (issuer, store, _, descriptor) = Build();
        var payload = new TransferPayload("acct-A", "acct-B", 100m);
        var element = JsonSerializer.SerializeToElement(payload, typeof(TransferPayload), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        var preview = await issuer.IssueAsync(descriptor, element, CallerHash, null, CancellationToken.None);

        var expectedHash = PreviewPayloadCanonicalizer.Sha256Hex(element);
        preview.PayloadHashSha256.Should().Be(expectedHash);
        store.LastCall!.PayloadHashSha256.Should().Be(expectedHash);
    }

    [Fact]
    public async Task IssueAsync_RejectsRawPayloadOfWrongType()
    {
        // JsonElement payloads bypass the runtime type check (see
        // ConfirmationTokenIssuer comments) because the SDK has already
        // serialized them; only the non-JsonElement path validates assignability.
        var (issuer, _, _, descriptor) = Build();

        var act = async () => await issuer.IssueAsync(descriptor, rawPayload: "not-a-transfer", CallerHash, null, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not assignable to the declared*");
    }

    [Fact]
    public async Task IssueAsync_RejectsJsonElementWithUndefinedValueKind()
    {
        var (issuer, _, _, descriptor) = Build();

        var act = async () => await issuer.IssueAsync(descriptor, rawPayload: default(JsonElement), CallerHash, null, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*ValueKind=Undefined*");
    }

    [Fact]
    public async Task IssueAsync_ClonesJsonElementSoEnvelopeOutlivesSourceDocument()
    {
        // JsonElement values can be tied to the lifetime of their backing
        // JsonDocument; the issuer must Clone() so the AiPreview envelope
        // remains valid after the inner tool's invocation scope disposes
        // its document. We simulate that by disposing the source doc and
        // verifying the returned Payload still reads.
        var (issuer, _, _, descriptor) = Build();
        var doc = JsonDocument.Parse("""{"fromAccount":"x","toAccount":"y","amount":1}""");
        var preview = await issuer.IssueAsync(descriptor, doc.RootElement, CallerHash, null, CancellationToken.None);
        doc.Dispose();

        preview.Payload.GetProperty("fromAccount").GetString().Should().Be("x");
    }

    [Fact]
    public async Task IssueAsync_RejectsBlankCallerSubjectHash()
    {
        var (issuer, _, _, descriptor) = Build();

        var act = async () => await issuer.IssueAsync(descriptor, new TransferPayload("a", "b", 1m), "  ", null, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task IssueAsync_UsesConfiguredTtlForExpiry()
    {
        var customTtl = TimeSpan.FromMinutes(7);
        var (issuer, store, time, descriptor) = Build(ttl: customTtl);

        var preview = await issuer.IssueAsync(descriptor, new TransferPayload("a", "b", 1m), CallerHash, null, CancellationToken.None);

        preview.ExpiresAt.Should().Be(time.GetUtcNow() + customTtl);
        store.LastCall!.Ttl.Should().Be(customTtl);
    }

    private static (ConfirmationTokenIssuer issuer, RecordingStore store, FakeTimeProvider time, AiToolDescriptor descriptor) Build(
        TimeSpan? ttl = null)
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-15T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var aiOptions = new AiOptions
        {
            Safety = { ConfirmTokenTtl = ttl ?? TimeSpan.FromMinutes(5) },
        };
        var store = new RecordingStore();
        var issuer = new ConfirmationTokenIssuer(
            store, new TestOptionsMonitor(aiOptions), time, NullLogger<ConfirmationTokenIssuer>.Instance);

        var descriptor = new AiToolDescriptor(
            "money",
            "money_transfer_preview",
            _ => AIFunctionFactory.Create(() => "x", name: "money_transfer_preview"),
            AiToolKind.WritePreview,
            EntityScopeRequirement.RequiresHouseholdClaim,
            ConfirmToolName: "money_transfer_confirm",
            PreviewPayloadType: typeof(TransferPayload));

        return (issuer, store, time, descriptor);
    }

    private sealed record IssueCall(
        string CallerSubjectHash,
        string ToolScope,
        string ToolName,
        string PayloadHashSha256,
        string? EntityId,
        TimeSpan Ttl);

    private sealed class RecordingStore : IConfirmationTokenStore
    {
        public IssueCall? LastCall { get; private set; }

        public Task<string> IssueAsync(
            string callerSubjectHash,
            string toolScope,
            string toolName,
            string payloadHashSha256,
            string? entityId,
            TimeSpan ttl,
            CancellationToken ct)
        {
            LastCall = new IssueCall(callerSubjectHash, toolScope, toolName, payloadHashSha256, entityId, ttl);
            return Task.FromResult($"tok-{Guid.NewGuid():N}");
        }

        public Task<ConfirmTokenClaimResult> ClaimAsync(
            string rawToken,
            string callerSubjectHash,
            string presentedPayloadHashSha256,
            CancellationToken ct) => throw new NotSupportedException("Not exercised in issuer tests.");

        public Task CompleteAsync(
            string rawToken,
            string callerSubjectHash,
            string resultPayloadJson,
            CancellationToken ct) => throw new NotSupportedException("Not exercised in issuer tests.");

        public Task AbandonAsync(
            string rawToken,
            string callerSubjectHash,
            CancellationToken ct) => throw new NotSupportedException("Not exercised in issuer tests.");

        public Task<long> CleanupExpiredAsync(DateTimeOffset olderThan, CancellationToken ct) =>
            throw new NotSupportedException("Not exercised in issuer tests.");
    }

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class TestOptionsMonitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue { get; } = value;
        public AiOptions Get(string? name) => CurrentValue;
        public IDisposable OnChange(Action<AiOptions, string?> listener) => new Noop();
        private sealed class Noop : IDisposable { public void Dispose() { } }
    }
}
