using System.Security.Claims;
using System.Text.Json;
using AwesomeAssertions;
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
[Collection(AiTestCollections.ToolTelemetry)]
public class AiConfirmFunctionTests
{
    private const string CallerSubjectHash = "test-caller-hash-32-chars-1234567";
    private const string ToolName = "synthetic_confirm";
    private const string ToolScope = AiToolScopes.Diagnostics;
    private const string Token = "raw-token-abcdef";
    // PayloadHash MUST equal the server-side recomputed hash for the args
    // produced by the Args() helper (which sets a single domain key
    // "input"="hi"). AiConfirmFunction now re-canonicalizes the model-
    // presented args at confirm time and rejects on mismatch (round 6
    // payload-binding fix); a hardcoded test constant would no longer match.
    // Compute it once via the same code path the production decorator uses.
    private static readonly string PayloadHash = ConfirmPayloadHashRecomputer.ComputeCanonicalHash(BuildBaselineArgs());
    // Anti-enum surface: a well-formed-but-wrong hex hash a test can pass to
    // exercise the recompute-mismatch arm without tripping format validation.
    private const string AlternateValidHash = "deadbeefcafebabedeadbeefcafebabedeadbeefcafebabedeadbeefcafebabe";
    private const string BoundEntityId = "ent-42";

    private const string PartnerPreviewToolName = "preview_test";

    private static AIFunctionArguments BuildBaselineArgs()
    {
        var args = new AIFunctionArguments();
        args["input"] = "hi";
        return args;
    }

    private static AIFunction MakeInner(Func<string, string>? impl = null) =>
        AIFunctionFactory.Create((string input) => (impl ?? (s => $"echo:{s}"))(input), name: ToolName);

    private static AiToolDescriptor Descriptor(EntityScopeRequirement scope, AIFunction? fn = null) =>
        new(ToolScope, ToolName, _ => fn ?? MakeInner(), AiToolKind.Confirm, scope,
            ConfirmToolName: null, PreviewPayloadType: null);

    private static AiConfirmFunction Build(
        out Mock<IConfirmationTokenStore> store,
        EntityScopeRequirement scope = EntityScopeRequirement.RequiresEntityClaim,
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

    private static AIFunctionArguments Args(IServiceProvider sp, string? token = Token, string? hash = null, bool omitHash = false)
    {
        var args = new AIFunctionArguments { Services = sp };
        if (token is not null) args[AiConfirmArgumentNames.ConfirmationToken] = token;
        // Tri-state for the payload-hash arg:
        //   1. omitHash == true: drop the arg entirely (drives the missing-arg
        //      anti-enum tests).
        //   2. hash != null: pass that literal verbatim (drives boundary
        //      validation tests — empty, whitespace, malformed, etc.).
        //   3. default (hash == null, omitHash == false): populate with the
        //      server-recomputable PayloadHash (the common happy-path case).
        // Using a bool flag for "omit" instead of a string sentinel avoids
        // any string-interning ambiguity with a literal sentinel.
        if (!omitHash)
        {
            args[AiConfirmArgumentNames.PayloadHash] = hash ?? PayloadHash;
        }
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

    private static ClaimsPrincipal PrincipalWithHousehold(string householdId) =>
        new(new ClaimsIdentity([new Claim(AiSafetyClaimTypes.HouseholdId, householdId)], "Test"));

    private static ClaimsPrincipal PrincipalWithoutClaims() =>
        new(new ClaimsIdentity(authenticationType: "Test"));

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
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim, inner);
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
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim, inner);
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
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim, inner);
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
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim, inner);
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
            () => fn.InvokeAsync(Args(BuildScopeServices(), omitHash: true), CancellationToken.None).AsTask());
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
        var badDescriptor = new AiToolDescriptor(ToolScope, ToolName, _ => inner, AiToolKind.Read, EntityScopeRequirement.RequiresEntityClaim);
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
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim, inner);
        // Entry was issued by a DIFFERENT WritePreview tool than this Confirm's partner.
        var crossEntry = MakeEntry(toolName: "preview_someone_else");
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
        var crossEntry = MakeEntry(resultJson: "\"sensitive\"", toolName: "preview_someone_else");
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

    [Fact]
    public async Task PayloadHashRecomputeMismatch_AntiEnumRejection_StoreNeverCalled()
    {
        // Round 6 fix (a): the model presents a well-formed-but-WRONG hash.
        // It passes format validation (64 lowercase hex), but the server
        // re-canonicalizes the args ("input"="hi") and computes a different
        // hash. The decorator MUST reject through the anti-enum
        // WriteRequiresPreview surface BEFORE calling ClaimAsync — otherwise
        // a model could reuse a valid (token, hash) pair while mutating other
        // args to execute a different write than was previewed. Strict mock
        // ensures ClaimAsync is never called.
        var fn = Build(out var store);
        var args = Args(BuildScopeServices(), token: Token, hash: AlternateValidHash);
        // Sanity: AlternateValidHash MUST differ from the recomputed hash.
        AlternateValidHash.Should().NotBe(PayloadHash);

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(args, CancellationToken.None).AsTask());
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PayloadHashRecompute_PassesServerComputedHash_NotPresentedHash_To_ClaimAsync()
    {
        // Round 6 fix (a): when the presented hash matches the server-recomputed
        // hash, ClaimAsync MUST receive the SERVER-COMPUTED value (not the
        // attacker-controlled presented one). In practice the two are
        // byte-equal once they pass FixedTimeHashEquals — this test pins the
        // contract by asserting ClaimAsync was called with exactly the
        // canonicalizer-derived value, so any future implementation that
        // routes the presented value past the comparator will fail.
        string? observedHash = null;
        var fn = Build(out var store);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, It.IsAny<string>(), It.IsAny<CancellationToken>()))
             .Callback((string _, string _, string h, CancellationToken _) => observedHash = h)
             .ReturnsAsync(ConfirmTokenClaimResult.Granted(MakeEntry()));
        store.Setup(s => s.CompleteAsync(Token, CallerSubjectHash, It.IsAny<string>(), It.IsAny<CancellationToken>()))
             .Returns(Task.CompletedTask);

        await fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None);

        observedHash.Should().Be(PayloadHash, "ClaimAsync must receive the server-recomputed canonical hash");
    }

    [Fact]
    public async Task Granted_TokenIssuedForDifferentPartner_AwaitsAbandon_Before_Throwing()
    {
        // Round 6 fix (b): the rollback abandon on a tool-binding mismatch
        // MUST be awaited before the anti-enum exception surfaces. A
        // fire-and-forget abandon could race against a legitimate confirm
        // landing on the original partner pair: the legitimate call would
        // see the row still InFlight and surface ConfirmInFlight to a
        // well-formed caller. We pin the ordering by gating AbandonAsync
        // on a TaskCompletionSource and asserting InvokeAsync has NOT yet
        // thrown until the TCS completes.
        var abandonGate = new TaskCompletionSource();
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim);
        var crossEntry = MakeEntry(toolName: "preview_someone_else");
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
             .ReturnsAsync(ConfirmTokenClaimResult.Granted(crossEntry));
        store.Setup(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()))
             .Returns(abandonGate.Task);

        var invokeTask = fn.InvokeAsync(Args(BuildScopeServices()), CancellationToken.None).AsTask();

        // Yield once so AiConfirmFunction reaches the awaited Abandon. The
        // task MUST still be running — fire-and-forget would have already
        // surfaced the exception.
        await Task.Yield();
        invokeTask.IsCompleted.Should().BeFalse(
            "rollback abandon must be awaited before the anti-enum exception is thrown");

        abandonGate.SetResult();

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(() => invokeTask);
        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        store.Verify(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("object")]
    [InlineData("array")]
    [InlineData("number")]
    [InlineData("bool")]
    public async Task SecurityArg_NonStringShape_RejectedAsMissing_StoreNeverCalled(string shape)
    {
        // Round 10 finding: ReadStringArgument's raw.ToString() fallback would
        // stringify an attacker-controlled JsonElement of arbitrary size. The
        // strict reader (used for confirmation_token and payload_hash) must
        // treat any non-string shape as missing and funnel through the
        // anti-enum surface without calling the store and without allocating
        // a large string for logging.
        var fn = Build(out var store);
        var args = new AIFunctionArguments { Services = BuildScopeServices() };
        // Parse into a disposable JsonDocument and clone the RootElement so
        // the document can be released immediately — keeping the document
        // alive for the duration of the test would leak its pooled buffers.
        var json = shape switch
        {
            "object" => "{\"nested\":{\"deep\":\"value\"}}",
            "array" => "[1,2,3,4,5]",
            "number" => "12345",
            "bool" => "true",
            _ => throw new InvalidOperationException(),
        };
        JsonElement nonStringElement;
        using (var doc = JsonDocument.Parse(json))
        {
            nonStringElement = doc.RootElement.Clone();
        }
        // Inject the non-string shape on the SECURITY arg (token); leave the
        // other security arg valid so we isolate this rejection arm.
        args[AiConfirmArgumentNames.ConfirmationToken] = nonStringElement;
        args[AiConfirmArgumentNames.PayloadHash] = PayloadHash;
        args["input"] = "hi";

        var ex = await Assert.ThrowsAsync<AiSafetyInvariantViolationException>(
            () => fn.InvokeAsync(args, CancellationToken.None).AsTask());

        ex.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Granted_SerializesInnerResult_Using_InnerJsonSerializerOptions()
    {
        // Round 10 finding: HandleGrantedAsync must use the inner tool's
        // serializer options so the cached payload round-trips through the
        // same converter pipeline the model originally saw. Verify by
        // capturing what's passed to CompleteAsync — the inner tool returns
        // an object that AIFunctionFactory.Create canonicalizes via the
        // inner's options. Equality of the persisted JSON with a re-serialize
        // using _inner.JsonSerializerOptions is the contract.
        var entityId = BoundEntityId;
        var entry = MakeEntry(entityId: entityId);
        var inner = AIFunctionFactory.Create(
            (string input) => new { Echo = input, Length = input.Length },
            name: ToolName);
        var fn = Build(out var store, EntityScopeRequirement.RequiresEntityClaim, inner);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfirmTokenClaimResult.Granted(entry));
        string? capturedJson = null;
        store.Setup(s => s.CompleteAsync(Token, CallerSubjectHash, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((_, _, json, _) => capturedJson = json)
            .Returns(Task.CompletedTask);

        var sp = BuildScopeServices(PrincipalWithEntity(entityId));
        await fn.InvokeAsync(Args(sp), CancellationToken.None);

        capturedJson.Should().NotBeNull();
        // The persisted JSON must equal what re-serializing with the inner's
        // options would produce — if AiConfirmFunction had used a separate
        // options instance with different conventions (e.g., PascalCase), the
        // strings would diverge.
        var expected = JsonSerializer.Serialize(
            new { Echo = "hi", Length = 2 },
            inner.JsonSerializerOptions);
        capturedJson.Should().Be(expected);
    }

    [Fact]
    public async Task RequiresHouseholdClaim_Granted_PrincipalLostHousehold_RollsBack_ThrowsEntityScopeViolation()
    {
        // Round 11 finding (AB#669): a Confirm tool registered with
        // EntityScopeRequirement.RequiresHouseholdClaim previously skipped the
        // confirm-time scope re-check (because entry.EntityId was null) and
        // would execute the cached write even after the user lost their
        // household claim. AiConfirmFunction must mirror SafetyAIFunction's
        // RequiresHouseholdClaim enforcement at confirm time.
        var fn = Build(out var store, EntityScopeRequirement.RequiresHouseholdClaim);
        // Granted with NO bound entity (household-scoped tools don't bind a
        // specific entity at issue time).
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfirmTokenClaimResult.Granted(MakeEntry()));
        store.Setup(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Principal carries no household claim — simulates a household
        // revoked between preview and confirm.
        var sp = BuildScopeServices(PrincipalWithoutClaims());
        Func<Task> act = () => fn.InvokeAsync(Args(sp), CancellationToken.None).AsTask();

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
        // Best-effort rollback must run so the InFlight row is released.
        store.Verify(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()), Times.Once);
        // CompleteAsync must NOT run — the write is rejected before serialization.
        store.Verify(
            s => s.CompleteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RequiresHouseholdClaim_AlreadyCompleted_PrincipalLostHousehold_DoesNotReturnCached()
    {
        // Idempotent-replay arm of the same finding: even if the row is
        // AlreadyCompleted (a previous confirm succeeded), serving the cached
        // payload to a caller who has since lost their household claim would
        // leak a write whose authorization changed. Withhold the cached
        // payload and surface EntityScopeViolation (no rollback — the row
        // is already terminal).
        var fn = Build(out var store, EntityScopeRequirement.RequiresHouseholdClaim);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfirmTokenClaimResult.AlreadyCompleted(MakeEntry(resultJson: "\"sensitive\"")));

        var sp = BuildScopeServices(PrincipalWithoutClaims());
        Func<Task> act = () => fn.InvokeAsync(Args(sp), CancellationToken.None).AsTask();

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
        // No rollback for AlreadyCompleted — the row is already terminal.
        store.Verify(
            s => s.AbandonAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RequiresHouseholdClaim_Granted_PrincipalHasHousehold_InvokesInner()
    {
        // Positive baseline: principal still carries a household claim —
        // confirm-time re-check passes, inner runs, payload is persisted.
        var fn = Build(out var store, EntityScopeRequirement.RequiresHouseholdClaim);
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfirmTokenClaimResult.Granted(MakeEntry()));
        store.Setup(s => s.CompleteAsync(Token, CallerSubjectHash, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var sp = BuildScopeServices(PrincipalWithHousehold("hh-1"));
        var result = await fn.InvokeAsync(Args(sp), CancellationToken.None);

        result.Should().NotBeNull();
        store.Verify(
            s => s.CompleteAsync(Token, CallerSubjectHash, It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
        store.Verify(
            s => s.AbandonAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ClaimAsync_Cancelled_BestEffortAbandonRunsBeforeRethrow()
    {
        // Round 12 finding: a cancellation during ClaimAsync could leave the
        // row stuck InFlight if the store transitioned the row before being
        // interrupted. AiConfirmFunction must best-effort Abandon (with an
        // unbound CancellationToken) before rethrowing the OCE.
        var fn = Build(out var store);
        using var cts = new CancellationTokenSource();
        store.Setup(s => s.ClaimAsync(Token, CallerSubjectHash, PayloadHash, It.IsAny<CancellationToken>()))
            .Callback(() => cts.Cancel())
            .ThrowsAsync(new OperationCanceledException());
        store.Setup(s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var sp = BuildScopeServices(PrincipalWithEntity(BoundEntityId));
        Func<Task> act = () => fn.InvokeAsync(Args(sp), cts.Token).AsTask();

        await act.Should().ThrowAsync<OperationCanceledException>();
        // The abandon must run even though the request token is cancelled —
        // the implementation must pass a non-cancelled token to AbandonAsync.
        store.Verify(
            s => s.AbandonAsync(Token, CallerSubjectHash, It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
