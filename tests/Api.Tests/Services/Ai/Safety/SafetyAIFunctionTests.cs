using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety;

[Collection(AiTestCollections.ToolTelemetry)]
public class SafetyAIFunctionTests
{
    private const string CallerSubjectHash = "test-caller-hash-32-chars-1234567";

    private static AIFunction MakeEcho(string name = "tool_echo") =>
        AIFunctionFactory.Create((string input) => $"echo:{input}", name: name);

    private static AiToolDescriptor Descriptor(EntityScopeRequirement scope, AIFunction fn) =>
        new(AiToolScopes.Diagnostics, fn.Name, _ => fn, AiToolKind.Read, scope);

    private static SafetyAIFunction Wrap(EntityScopeRequirement scope, AIFunction? inner = null)
    {
        inner ??= MakeEcho();
        return new SafetyAIFunction(inner, Descriptor(scope, inner), NullLogger<SafetyAIFunction>.Instance);
    }

    private static IServiceProvider BuildScopeServices(ClaimsPrincipal principal)
    {
        // Mirror the production wire-up: a single per-request IServiceProvider
        // backs BOTH `args.Services` (passed to the AIFunction) and the
        // `AiRequestContext.RequestScope` field. Two independent providers
        // would mask wiring bugs because tools resolving from one would never
        // observe a desync with the other. Caller is responsible for disposal.
        var services = new ServiceCollection();
        var accessor = new AiRequestContextAccessor();
        services.AddSingleton<IAiRequestContextAccessor>(accessor);
        var sp = services.BuildServiceProvider();
        accessor.Current = new AiRequestContext(
            principal,
            CallerSubjectHash,
            RequestActivity: null,
            RequestScope: sp);
        return sp;
    }

    private static AIFunctionArguments ArgsWith(IServiceProvider? services, params (string key, object? value)[] kv)
    {
        var args = new AIFunctionArguments();
        foreach (var (k, v) in kv) args[k] = v;
        if (services is not null) args.Services = services;
        return args;
    }

    [Fact]
    public async Task None_scope_passes_through_without_resolving_context()
    {
        var fn = Wrap(EntityScopeRequirement.None);
        // No Services flowed — None must short-circuit before touching context.
        var args = ArgsWith(services: null, ("input", "hi"));

        var result = await fn.InvokeAsync(args, CancellationToken.None);

        result?.ToString().Should().Be("echo:hi");
    }

    [Fact]
    public async Task Entity_claim_match_allows_invocation()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(AiSafetyClaimTypes.EntityId, "ent-42")],
            authenticationType: "Test"));
        var fn = Wrap(EntityScopeRequirement.RequiresEntityClaim);
        var args = ArgsWith(BuildScopeServices(principal),
            (AiSafetyClaimTypes.EntityIdArgument, "ent-42"),
            ("input", "hi"));

        var result = await fn.InvokeAsync(args, CancellationToken.None);

        result?.ToString().Should().Be("echo:hi");
    }

    [Fact]
    public async Task Missing_entity_id_argument_is_rejected()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(AiSafetyClaimTypes.EntityId, "ent-42")], "Test"));
        var fn = Wrap(EntityScopeRequirement.RequiresEntityClaim);
        var args = ArgsWith(BuildScopeServices(principal), ("input", "hi"));

        var act = async () => await fn.InvokeAsync(args, CancellationToken.None);

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
    }

    [Fact]
    public async Task Wrong_entity_claim_is_rejected()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(AiSafetyClaimTypes.EntityId, "ent-OTHER")], "Test"));
        var fn = Wrap(EntityScopeRequirement.RequiresEntityClaim);
        var args = ArgsWith(BuildScopeServices(principal),
            (AiSafetyClaimTypes.EntityIdArgument, "ent-42"));

        var act = async () => await fn.InvokeAsync(args, CancellationToken.None);

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
    }

    [Fact]
    public async Task Household_claim_present_allows_invocation()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(AiSafetyClaimTypes.HouseholdId, "hh-1")], "Test"));
        var fn = Wrap(EntityScopeRequirement.RequiresHouseholdClaim);
        var args = ArgsWith(BuildScopeServices(principal), ("input", "hi"));

        var result = await fn.InvokeAsync(args, CancellationToken.None);

        result?.ToString().Should().Be("echo:hi");
    }

    [Fact]
    public async Task Missing_household_claim_is_rejected()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([], "Test"));
        var fn = Wrap(EntityScopeRequirement.RequiresHouseholdClaim);
        var args = ArgsWith(BuildScopeServices(principal), ("input", "hi"));

        var act = async () => await fn.InvokeAsync(args, CancellationToken.None);

        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
    }

    [Fact]
    public async Task Null_arguments_services_is_fail_loud_when_scope_required()
    {
        var fn = Wrap(EntityScopeRequirement.RequiresHouseholdClaim);
        var args = ArgsWith(services: null, ("input", "hi"));

        var act = async () => await fn.InvokeAsync(args, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*AIFunctionArguments.Services is null*");
    }

    [Fact]
    public void Forwards_inner_metadata()
    {
        var inner = MakeEcho("tool_diag");
        var fn = Wrap(EntityScopeRequirement.None, inner);

        fn.Name.Should().Be(inner.Name);
        fn.Description.Should().Be(inner.Description);
        fn.UnderlyingMethod.Should().BeSameAs(inner.UnderlyingMethod);
    }

    public sealed record TransferPreviewPayload(string FromAccount, string ToAccount, decimal Amount);

    [Fact]
    public async Task WritePreview_tool_wraps_raw_payload_into_AiPreview_envelope()
    {
        var rawPayload = new TransferPreviewPayload("a", "b", 25m);
        var inner = AIFunctionFactory.Create(
            (string ignored) => rawPayload,
            name: "money_transfer_preview");

        var descriptor = new AiToolDescriptor(
            "money",
            inner.Name,
            _ => inner,
            AiToolKind.WritePreview,
            EntityScopeRequirement.RequiresHouseholdClaim,
            ConfirmToolName: "money_transfer_confirm",
            PreviewPayloadType: typeof(TransferPreviewPayload));

        var safety = new SafetyAIFunction(inner, descriptor, NullLogger<SafetyAIFunction>.Instance);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(AiSafetyClaimTypes.HouseholdId, "hh-1")], "Test"));
        var sp = BuildScopeServicesWithIssuer(principal);
        var args = ArgsWith(sp, ("ignored", "x"));

        using var emptyDoc = System.Text.Json.JsonDocument.Parse("{}");
        var sentinel = new AiPreview
        {
            ConfirmationToken = "tok-sentinel",
            Payload = emptyDoc.RootElement.Clone(),
            PayloadHashSha256 = "deadbeef",
            IssuedAt = DateTimeOffset.Parse("2026-01-15T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            ExpiresAt = DateTimeOffset.Parse("2026-01-15T10:05:00Z", System.Globalization.CultureInfo.InvariantCulture),
            ConfirmToolScope = "money",
            ConfirmToolName = "money_transfer_confirm",
        };
        var fakeIssuer = sp.GetRequiredService<FakeIssuer>();
        fakeIssuer.NextResult = sentinel;

        var result = await safety.InvokeAsync(args, CancellationToken.None);

        result.Should().BeSameAs(sentinel);
        fakeIssuer.LastDescriptor.Should().BeSameAs(descriptor);
        fakeIssuer.LastRawPayload.Should().NotBeNull();
        fakeIssuer.LastCallerHash.Should().Be(CallerSubjectHash);
    }

    [Fact]
    public async Task NonWritePreview_tool_returns_inner_result_unchanged_and_does_not_resolve_issuer()
    {
        var fn = Wrap(EntityScopeRequirement.None);
        var sp = BuildScopeServicesWithIssuer(new ClaimsPrincipal(new ClaimsIdentity()));
        var args = ArgsWith(sp, ("input", "hi"));

        var result = await fn.InvokeAsync(args, CancellationToken.None);

        result?.ToString().Should().Be("echo:hi");
        sp.GetRequiredService<FakeIssuer>().Calls.Should().Be(0);
    }

    private static IServiceProvider BuildScopeServicesWithIssuer(ClaimsPrincipal principal)
    {
        var services = new ServiceCollection();
        var accessor = new AiRequestContextAccessor();
        services.AddSingleton<IAiRequestContextAccessor>(accessor);
        var issuer = new FakeIssuer();
        services.AddSingleton(issuer);
        services.AddSingleton<RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenIssuer>(issuer);
        var sp = services.BuildServiceProvider();
        accessor.Current = new AiRequestContext(
            principal,
            CallerSubjectHash,
            RequestActivity: null,
            RequestScope: sp);
        return sp;
    }

    private sealed class FakeIssuer : RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.IConfirmationTokenIssuer
    {
        public AiPreview? NextResult { get; set; }
        public AiToolDescriptor? LastDescriptor { get; private set; }
        public object? LastRawPayload { get; private set; }
        public string? LastCallerHash { get; private set; }
        public string? LastEntityId { get; private set; }
        public int Calls { get; private set; }

        public Task<AiPreview> IssueAsync(
            AiToolDescriptor previewDescriptor,
            object? rawPayload,
            string callerSubjectHash,
            string? entityId,
            CancellationToken ct)
        {
            Calls++;
            LastDescriptor = previewDescriptor;
            LastRawPayload = rawPayload;
            LastCallerHash = callerSubjectHash;
            LastEntityId = entityId;
            return Task.FromResult(NextResult ?? throw new InvalidOperationException("NextResult not set."));
        }
    }
}
