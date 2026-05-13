using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety;

/// <summary>
/// AiConfirmFunction unit tests (B2 PR-D2 — AB#669). The store is mocked;
/// inner-tool invocation is a deterministic AIFunctionFactory.Create delegate.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CollectionAttribute"/> <c>AiToolTelemetry</c> serializes meter
/// reads across this class, the synthetic end-to-end suite, and the
/// SafetyAIFunction tests because <c>AiSafetyTelemetry.Meter</c> ≡
/// <c>AiToolTelemetry.Meter</c> — parallel MeterListener subscriptions would
/// observe each other's measurements.
/// </para>
/// <para>
/// <see cref="AIFunctionArguments.Services"/> must carry a real
/// <see cref="IServiceProvider"/> with <see cref="IAiRequestContextAccessor"/>
/// registered AND its <c>Current</c> set — <c>AiSafetyArgumentReader</c>
/// is fail-loud on null.
/// </para>
/// </remarks>
[Collection("AiToolTelemetry")]
public class AiConfirmFunctionTests
{
    private const string CallerSubjectHash = "test-caller-hash-32-chars-1234567";
    private const string ToolName = "synthetic.confirm";
    private const string ToolScope = AiToolScopes.Diagnostics;
    private const string Token = "raw-token-abcdef";
    private const string PayloadHash = "deadbeefcafebabedeadbeefcafebabedeadbeefcafebabedeadbeefcafebabe";
    private const string BoundEntityId = "ent-42";

    private const string PartnerPreviewToolName = "preview.test";

    private static AIFunction MakeInner(Func<string, string>? impl = null) =>
        AIFunctionFactory.Create((string input) => (impl ?? (s => $"echo:{s}"))(input), name: ToolName);

    private static AiToolDescriptor Descriptor(EntityScopeRequirement scope, AIFunction? fn = null) =>
        new(ToolScope, ToolName, _ => fn ?? MakeInner(), AiToolKind.Confirm, scope,
            ConfirmToolName: null, PreviewPayloadType: null);

    private static AiConfirmFunction Build(
        out Mock<IConfirmationTokenStore> store,
        EntityScopeRequirement scope = EntityScopeRequirement.None,
        AIFunction? inner = null)
    {
        inner ??= MakeInner();
        store = new Mock<IConfirmationTokenStore>(MockBehavior.Strict);
        return new AiConfirmFunction(
            inner,
            Descriptor(scope, inner),
            PartnerPreviewToolName,
            store.Object,
            NullLogger<AiConfirmFunction>.Instance);
    }

    private static IServiceProvider BuildScopeServices(ClaimsPrincipal? principal = null)
    {
        principal ??= new ClaimsPrincipal(new ClaimsIdentity(authenticationType: "Test"));
        var services = new ServiceCollection();
        var accessor = new AiRequestContextAccessor();
        services.AddSingleton<IAiRequestContextAccessor>(accessor);
        var sp = services.BuildServiceProvider();
        accessor.Current = new AiRequestContext(principal, CallerSubjectHash, RequestActivity: null, RequestScope: sp);
        return sp;
    }

    private static AIFunctionArguments Args(IServiceProvider sp, string? token = Token, string? hash = PayloadHash)
    {
        var args = new AIFunctionArguments { Services = sp };
        if (token is not null) args[AiConfirmArgumentNames.ConfirmationToken] = token;
        if (hash is not null) args[AiConfirmArgumentNames.PayloadHash] = hash;
        args["input"] = "hi";
        return args;
    }

    private static ConfirmationTokenEntry MakeEntry(string? entityId = null, string? resultJson = null,
        ConfirmationTokenState state = ConfirmationTokenState.Issued,
        string? toolName = null) =>
        new()
        {
            TokenSha256 = "sha-of-token",
            CallerSubjectHash = CallerSubjectHash,
            ToolScope = ToolScope,
            ToolName = toolName ?? PartnerPreviewToolName,
            PayloadHashSha256 = PayloadHash,
            EntityId = entityId,
            State = state,
            IssuedAt = DateTimeOffset.UtcNow.AddSeconds(-1),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            ResultPayloadJson = resultJson,
        };

    private static ClaimsPrincipal PrincipalWithEntity(string entityId) =>
        new(new ClaimsIdentity([new Claim(AiSafetyClaimTypes.EntityId, entityId)], "Test"));

    // -------------------------------------------------------------------- 1
    [Fact]
    public void JsonSchema_Augments_Inner_With_ConfirmationToken_And_PayloadHash()
    {
        var fn = Build(out _);

        var schema = fn.JsonSchema;
        var props = schema.GetProperty("properties");
        props.TryGetProperty(AiConfirmArgumentNames.ConfirmationToken, out var tokenProp).Should().BeTrue();
        tokenProp.GetProperty("type").GetString().Should().Be("string");
        props.TryGetProperty(AiConfirmArgumentNames.PayloadHash, out var hashProp).Should().BeTrue();
        hashProp.GetProperty("type").GetString().Should().Be("string");

        var required = schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToHashSet();
        required.Should().Contain(AiConfirmArgumentNames.ConfirmationToken);
        required.Should().Contain(AiConfirmArgumentNames.PayloadHash);
    }

    // -------------------------------------------------------------------- 2
    [Fact]
    public async Task Granted_NoBoundEntityId_InvokesInner_Completes_ReturnsInnerResult()
    {
        var invocations = 0;
        var inner = AIFunctionFactory.Create((string input) => { invocations++; return $"ok:{input}"; }, name: ToolName);
        var fn = Build(out var store, EntityScopeRequirement.None, inner);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.Granted(MakeEntry()));
        store.Setup(s => s.CompleteAsync(Token, CallerSubjectHash, It.IsAny<string>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);

        var result = await fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None);

        invocations.Should().Be(1);
        result?.ToString().Should().Be("ok:hi");
        store.Verify(s => s.CompleteAsync(Token, CallerSubjectHash,
            It.Is<string>(j => j.Contains("ok:hi")), It.IsAny<CancellationToken>()), Times.Once);
    }

    // -------------------------------------------------------------------- 3
    [Fact]
    public async Task Granted_BoundEntityId_PrincipalHasClaim_InvokesInner()
    {
        var invoked = false;
        var inner = AIFunctionFactory.Create((string input) => { invoked = true; return "ok"; }, name: ToolName);
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim, inner);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.Granted(MakeEntry(entityId: BoundEntityId)));
        store.Setup(s => s.CompleteAsync(Token, CallerSubjectHash, It.IsAny<string>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);

        await fn.InvokeAsync(Args(BuildScopeServices(PrincipalWithEntity(BoundEntityId))), CancellationToken.None);

        invoked.Should().BeTrue();
    }

    // -------------------------------------------------------------------- 4
    [Fact]
    public async Task Granted_BoundEntityId_PrincipalLacksClaim_Throws_EntityScopeViolation()
    {
        var invoked = false;
        var inner = AIFunctionFactory.Create((string input) => { invoked = true; return "ok"; }, name: ToolName);
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim, inner);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.Granted(MakeEntry(entityId: BoundEntityId)));
        store.Setup(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);

        Func<Task> act = () => fn.InvokeAsync(Args(BuildScopeServices(PrincipalWithEntity("other-ent"))), CancellationToken.None).AsTask();

        (await act.Should().ThrowAsync<AiSafetyInvariantViolationException>())
            .Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
        invoked.Should().BeFalse();
        // Granted-path entity-scope failure must best-effort abandon the InFlight row
        // so subsequent retries surface the real authorization error, not ConfirmInFlight.
        store.Verify(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(s => s.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // -------------------------------------------------------------------- 5
    [Fact]
    public async Task Granted_InnerThrows_AbandonAsync_Called_OriginalRethrown()
    {
        var inner = AIFunctionFactory.Create((Func<string, string>)((string input) => throw new InvalidOperationException("inner-fail")), name: ToolName);
        var fn = Build(out var store, EntityScopeRequirement.None, inner);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.Granted(MakeEntry()));
        store.Setup(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);

        Func<Task> act = () => fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*inner-fail*");
        store.Verify(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(s => s.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // -------------------------------------------------------------------- 6
    [Fact]
    public async Task Granted_InnerCanceled_DoesNotAbandon_OcRethrown()
    {
        var inner = AIFunctionFactory.Create((Func<string, string>)((string input) => throw new OperationCanceledException()), name: ToolName);
        var fn = Build(out var store, EntityScopeRequirement.None, inner);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.Granted(MakeEntry()));

        Func<Task> act = () => fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None).AsTask();

        await act.Should().ThrowAsync<OperationCanceledException>();
        store.Verify(s => s.AbandonAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // -------------------------------------------------------------------- 7
    [Fact]
    public async Task AlreadyCompleted_NoBoundEntityId_DoesNotInvokeInner_ReturnsCachedJsonElement()
    {
        var invoked = false;
        var inner = AIFunctionFactory.Create((string input) => { invoked = true; return "fresh"; }, name: ToolName);
        var fn = Build(out var store, EntityScopeRequirement.None, inner);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.AlreadyCompleted(MakeEntry(resultJson: "\"cached\"")));

        var result = await fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None);

        invoked.Should().BeFalse();
        result.Should().BeOfType<JsonElement>();
        ((JsonElement)result!).GetString().Should().Be("cached");
    }

    // -------------------------------------------------------------------- 8
    [Fact]
    public async Task AlreadyCompleted_BoundEntityId_PrincipalLacksClaim_Throws_DoesNotReturnCached()
    {
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.AlreadyCompleted(MakeEntry(entityId: BoundEntityId, resultJson: "\"sensitive\"")));

        Func<Task> act = () => fn.InvokeAsync(Args(BuildScopeServices(PrincipalWithEntity("other"))), CancellationToken.None).AsTask();

        (await act.Should().ThrowAsync<AiSafetyInvariantViolationException>())
            .Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
    }

    // -------------------------------------------------------------------- 9
    [Fact]
    public async Task Expired_Throws_TokenExpired()
    {
        var fn = Build(out var store);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.Expired());

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.ConfirmTokenExpired);
    }

    // ------------------------------------------------------------------- 10
    private static async Task<AiSafetyInvariantViolationException> ExpectAntiEnum(AiConfirmFunction fn) =>
        await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None).AsTask());

    [Fact]
    public async Task NotFound_Throws_WriteRequiresPreview()
    {
        var fn = Build(out var store);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.NotFound());
        var ex = await ExpectAntiEnum(fn);
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
    }

    // ------------------------------------------------------------------- 11/12
    [Fact]
    public async Task NotFound_CallerMismatch_HashMismatch_Have_Identical_Code_And_Message()
    {
        async Task<AiSafetyInvariantViolationException> MakeAndCatchAsync(ConfirmTokenClaimResult outcome)
        {
            var fn = Build(out var store);
            store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
                 .ReturnsAsync(outcome);
            return await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
                () => fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None).AsTask());
        }
        var a = await MakeAndCatchAsync(ConfirmTokenClaimResult.NotFound());
        var b = await MakeAndCatchAsync(ConfirmTokenClaimResult.CallerMismatch());
        var c = await MakeAndCatchAsync(ConfirmTokenClaimResult.HashMismatch());

        a.ErrorCode.Should().Be(b.ErrorCode).And.Be(c.ErrorCode).And.Be(AiSafetyErrorCodes.WriteRequiresPreview);
        a.Message.Should().Be(b.Message).And.Be(c.Message);
    }

    // ------------------------------------------------------------------- 13
    [Fact]
    public async Task InFlight_Throws_ConfirmInFlight()
    {
        var fn = Build(out var store);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.InFlightResult());

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.ConfirmInFlight);
    }

    // ------------------------------------------------------------------- 14
    [Fact]
    public async Task ExecutionIncomplete_Throws_ConfirmExecutionIncomplete()
    {
        var fn = Build(out var store);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.ExecutionIncomplete());

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.ConfirmExecutionIncomplete);
    }

    // ------------------------------------------------------------------- 15
    [Fact]
    public async Task MissingConfirmationToken_Throws_WriteRequiresPreview_StoreNotCalled()
    {
        var fn = Build(out var store);
        // No setups — Strict store will throw if called.

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(Args(BuildScopeServices(), token: null), CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        store.Verify(s => s.ClaimAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ------------------------------------------------------------------- 16
    [Fact]
    public async Task EmptyConfirmationToken_TreatedAsMissing()
    {
        var fn = Build(out _);
        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(Args(BuildScopeServices(), token: "   "), CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
    }

    // ------------------------------------------------------------------- 17
    [Fact]
    public async Task MissingPayloadHash_Throws_WriteRequiresPreview()
    {
        var fn = Build(out _);
        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(Args(BuildScopeServices(), hash: null), CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
    }

    // ------------------------------------------------------------------- 18
    [Fact]
    public async Task UnknownOutcome_Throws_InvalidOperationException()
    {
        var fn = Build(out var store);
        // Construct a defaulted result via reflection-free path: use `Unknown` outcome.
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(new ConfirmTokenClaimResult { Outcome = ConfirmTokenClaimKind.Unknown });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None).AsTask());
    }

    // --- defensive: invalid descriptor kind -------------------------------
    [Fact]
    public void Constructor_Throws_For_NonConfirm_Descriptor()
    {
        var inner = MakeInner();
        var badDescriptor = new AiToolDescriptor(ToolScope, ToolName, _ => inner, AiToolKind.Read, EntityScopeRequirement.None);
        var store = Mock.Of<IConfirmationTokenStore>();

        Action act = () => new AiConfirmFunction(inner, badDescriptor, PartnerPreviewToolName, store, NullLogger<AiConfirmFunction>.Instance);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Kind=Read*");
    }

    // --- round 3: cross-tool replay (tool-name binding) -------------------
    [Fact]
    public async Task Granted_TokenIssuedForDifferentPartner_AntiEnumRejection_AbandonsRow()
    {
        var invoked = false;
        var inner = AIFunctionFactory.Create((string input) => { invoked = true; return "ok"; }, name: ToolName);
        var fn = Build(out var store, EntityScopeRequirement.None, inner);
        // Entry was issued by a DIFFERENT WritePreview tool than this Confirm's partner.
        var crossEntry = MakeEntry(toolName: "preview.someone_else");
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.Granted(crossEntry));
        store.Setup(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);

        var ex = await ExpectAntiEnum(fn);
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        invoked.Should().BeFalse();
        // Inner never ran, but the row is now InFlight — must be best-effort abandoned.
        store.Verify(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()), Times.Once);
        store.Verify(s => s.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AlreadyCompleted_TokenIssuedForDifferentPartner_AntiEnumRejection_NoAbandon_NoCachedPayload()
    {
        var fn = Build(out var store);
        var crossEntry = MakeEntry(resultJson: "\"sensitive\"", toolName: "preview.someone_else");
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.AlreadyCompleted(crossEntry));

        var ex = await ExpectAntiEnum(fn);
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        // AlreadyCompleted: no in-flight state to clean up; do NOT abandon (would mutate a Completed row).
        store.Verify(s => s.AbandonAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // --- round 3: malformed payload-hash format ---------------------------
    [Theory]
    [InlineData("")]                                                              // empty
    [InlineData("not-hex-not-hex-not-hex-not-hex-not-hex-not-hex-not-hex-not!hex")] // wrong chars (64 len, invalid)
    [InlineData("DEADBEEFCAFEBABEDEADBEEFCAFEBABEDEADBEEFCAFEBABEDEADBEEFCAFEBABE")] // uppercase
    [InlineData("deadbeef")]                                                       // too short
    [InlineData("deadbeefcafebabedeadbeefcafebabedeadbeefcafebabedeadbeefcafebabeXX")] // too long
    public async Task MalformedPayloadHash_AntiEnumRejection_StoreNeverCalled(string malformed)
    {
        var fn = Build(out var store);
        // Strict mock — any unconfigured call fails the test.

        var args = Args(BuildScopeServices(), token: Token, hash: malformed);
        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(args, CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        store.VerifyNoOtherCalls();
    }
}
