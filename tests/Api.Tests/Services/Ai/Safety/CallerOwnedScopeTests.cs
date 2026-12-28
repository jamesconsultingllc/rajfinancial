using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Telemetry;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Services.Auth;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety;

/// <summary>
/// <see cref="EntityScopeRequirement.CallerOwned"/> enforcement in
/// <see cref="SafetyAIFunction"/>, <see cref="AiConfirmFunction"/> and
/// <see cref="AiToolRegistry"/>. Every tool here is registered in the test only.
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public partial class CallerOwnedScopeTests
{
    private const string ToolName = "synthetic_caller_owned";
    private const string PreviewName = "synthetic_caller_owned_preview";
    private const string ConfirmName = "synthetic_caller_owned_confirm";
    private const string Scope = AiToolScopes.Diagnostics;
    private const string CallerA = "8a7f1d0e-2c3b-4f5a-9e8d-1b2c3d4e5f60";
    private const string CallerB = "0f9e8d7c-6b5a-4c3d-8e2f-1a0b9c8d7e6f";

    // ------------------------------------------------------------------
    // Fixtures
    // ------------------------------------------------------------------

    private sealed class CallCounter
    {
        public int Calls;
    }

    private static AIFunction MakeEcho(CallCounter counter, string name = ToolName) =>
        CallerOwnedTool.Create(
            (VerifiedCaller caller, string input) =>
            {
                counter.Calls++;
                return $"echo:{input}";
            },
            name);

    private static SafetyAIFunction WrapRead(CallCounter counter) => Wrap(MakeEcho(counter));

    private static SafetyAIFunction Wrap(AIFunction inner, ILogger<SafetyAIFunction>? logger = null)
    {
        var descriptor = new AiToolDescriptor(Scope, inner.Name, _ => inner, AiToolKind.Read, EntityScopeRequirement.CallerOwned);
        return new SafetyAIFunction(inner, descriptor, logger ?? NullLogger<SafetyAIFunction>.Instance);
    }

    private static ClaimsPrincipal Principal(
        string? objectId = CallerA,
        bool authenticated = true,
        string claimType = JwtClaimNames.Oid)
    {
        var claims = new List<Claim>();
        if (objectId is not null)
        {
            claims.Add(new Claim(claimType, objectId));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticated ? "Test" : null));
    }

    private static string HashOf(string objectId) => CallerSubjectHasher.Hash(objectId);

    private static IServiceProvider Services(ClaimsPrincipal principal, string callerSubjectHash, IConfirmationTokenStore? store = null)
    {
        var services = new ServiceCollection();
        var accessor = new AiRequestContextAccessor();
        services.AddSingleton<IAiRequestContextAccessor>(accessor);
        if (store is not null)
        {
            services.AddSingleton(store);
        }
        var sp = services.BuildServiceProvider();
        accessor.Current = new AiRequestContext(principal, callerSubjectHash, RequestActivity: null, RequestScope: sp);
        return sp;
    }

    private static IServiceProvider ServicesWithoutCaller()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAiRequestContextAccessor>(new AiRequestContextAccessor());
        return services.BuildServiceProvider();
    }

    private static AIFunctionArguments Args(IServiceProvider sp, params (string Key, object? Value)[] values)
    {
        var args = new AIFunctionArguments { Services = sp };
        args["input"] = "hi";
        foreach (var (key, value) in values)
        {
            args[key] = value;
        }
        return args;
    }

    private static async Task<AiSafetyInvariantViolationException> ShouldRejectScope(Func<Task> act)
    {
        var ex = await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
        return ex.Which;
    }

    // ------------------------------------------------------------------
    // SafetyAIFunction: identity
    // ------------------------------------------------------------------

    [Fact]
    public async Task Allowed_call_from_authenticated_caller_invokes_tool()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);

        var result = await fn.InvokeAsync(Args(Services(Principal(), HashOf(CallerA))));

        result?.ToString().Should().Be("echo:hi");
        counter.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Allowed_call_accepts_long_form_object_id_claim()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);
        var principal = Principal(claimType: JwtClaimNames.ObjectIdLongForm);

        var result = await fn.InvokeAsync(Args(Services(principal, HashOf(CallerA))));

        result?.ToString().Should().Be("echo:hi");
    }

    [Fact]
    public async Task Allowed_call_accepts_matching_long_and_short_object_id_claims()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtClaimNames.ObjectIdLongForm, CallerA), new Claim(JwtClaimNames.Oid, CallerA)], "Test"));

        var result = await fn.InvokeAsync(Args(Services(principal, HashOf(CallerA))));

        result?.ToString().Should().Be("echo:hi");
    }

    [Fact]
    public async Task No_caller_context_fails_closed_without_invoking_tool()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);

        var act = async () => await fn.InvokeAsync(Args(ServicesWithoutCaller()));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*IAiRequestContextAccessor.Current is null*");
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Missing_services_fails_closed_without_invoking_tool()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);
        var args = new AIFunctionArguments { ["input"] = "hi" };

        var act = async () => await fn.InvokeAsync(args);

        await act.Should().ThrowAsync<InvalidOperationException>();
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Unauthenticated_principal_is_rejected()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);

        var ex = await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(authenticated: false), HashOf(CallerA)))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerNotAuthenticated);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    public static TheoryData<string?> MalformedObjectIds => new()
    {
        null,
        "",
        "   ",
        "not-a-guid",
        "00000000-0000-0000-0000-000000000000",
        "8a7f1d0e-2c3b-4f5a-9e8d-1b2c3d4e5f6",
        "8a7f1d0e2c3b4f5a9e8d1b2c3d4e5f60",
        "{8a7f1d0e-2c3b-4f5a-9e8d-1b2c3d4e5f60}",
        "(8a7f1d0e-2c3b-4f5a-9e8d-1b2c3d4e5f60)",
        "{0x8a7f1d0e,0x2c3b,0x4f5a,{0x9e,0x8d,0x1b,0x2c,0x3d,0x4e,0x5f,0x60}}",
        " 8a7f1d0e-2c3b-4f5a-9e8d-1b2c3d4e5f60 ",
        "8A7F1D0E-2C3B-4F5A-9E8D-1B2C3D4E5F60",
        "8a7f1d0e-2c3b-4f5a-9e8d-1b2c3d4e5F60",
    };

    [Theory]
    [MemberData(nameof(MalformedObjectIds))]
    public async Task Malformed_object_id_is_rejected(string? objectId)
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);

        var ex = await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(
                Principal(objectId),
                string.IsNullOrWhiteSpace(objectId) ? "any-hash" : HashOf(objectId)))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerObjectIdInvalid);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Conflicting_object_id_claims_are_rejected()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtClaimNames.ObjectIdLongForm, CallerA), new Claim(JwtClaimNames.Oid, CallerB)], "Test"));

        var ex = await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(principal, HashOf(CallerA)))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerObjectIdInvalid);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Object_id_not_matching_request_caller_hash_is_rejected()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);

        var ex = await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(CallerA), HashOf(CallerB)))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerSubjectMismatch);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    // ------------------------------------------------------------------
    // SafetyAIFunction: arguments
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("entity_id")]
    [InlineData("household_id")]
    [InlineData("owner")]
    [InlineData("owner_id")]
    [InlineData("user")]
    [InlineData("user_id")]
    [InlineData("EntityId")]
    [InlineData("ENTITY_ID")]
    [InlineData("entityID")]
    [InlineData("Household-Id")]
    [InlineData("householdId")]
    [InlineData("OWNER")]
    [InlineData("Owner")]
    [InlineData("OwnerId")]
    [InlineData("USER")]
    [InlineData("userId")]
    [InlineData("User.Id")]
    [InlineData(" user ")]
    [InlineData("ｕｓｅｒ")]
    [InlineData("ownerUserId")]
    [InlineData("OwnerUserID")]
    [InlineData("owneruserid")]
    [InlineData("objectId")]
    [InlineData("username_hint")]
    public async Task Top_level_owner_argument_is_rejected(string argumentName)
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);

        var ex = await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), (argumentName, CallerA))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedForbiddenArgument);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        ex.Message.Should().NotContain(CallerA, "argument values never appear in the error");
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Owner_argument_with_null_value_is_still_rejected()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);

        await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("user_id", null))).AsTask());
        counter.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData("""{"filter":{"UserId":"x"}}""")]
    [InlineData("""{"filter":{"meta":[{"category":"cash"},{"Owner":"x"}]}}""")]
    [InlineData("""{"filter":[[{"household_id":"x"}]]}""")]
    [InlineData("""{"filter":{"ENTITY_ID":null}}""")]
    public async Task Nested_owner_argument_in_json_is_rejected(string json)
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);
        using var doc = JsonDocument.Parse(json);
        var filter = doc.RootElement.GetProperty("filter").Clone();

        var ex = await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("filter", filter))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedForbiddenArgument);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Nested_owner_argument_in_dictionary_is_rejected()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);
        var nested = new Dictionary<string, object?>
        {
            ["page"] = 1,
            ["criteria"] = new List<object?> { new Dictionary<string, string> { ["EntityId"] = "x" } },
        };

        await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("filter", nested))).AsTask());
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Nested_owner_argument_in_json_node_is_rejected()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);
        var node = new JsonObject { ["meta"] = new JsonObject { ["user"] = "x" } };

        await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("filter", node))).AsTask());
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Benign_nested_arguments_are_allowed()
    {
        var counter = new CallCounter();
        var inner = CallerOwnedTool.Create(
            (string input, BenignQuery filter, int[] pages) =>
            {
                counter.Calls++;
                return $"echo:{input}:{filter.Tags.Length}:{filter.Range?.Max}:{pages.Length}";
            },
            ToolName);
        var fn = Wrap(inner);
        using var doc = JsonDocument.Parse("""{"category":"cash","tags":["a","b"],"range":{"min":1,"max":2.5,"open":true}}""");
        var asDictionary = new Dictionary<string, object?>
        {
            ["category"] = "cash",
            ["tags"] = new List<object?> { "a", "b" },
            ["range"] = new Dictionary<string, object?> { ["min"] = 1, ["max"] = 2.5m, ["open"] = true },
        };
        object[] shapes = [doc.RootElement.Clone(), JsonNode.Parse(doc.RootElement.GetRawText())!, asDictionary];

        foreach (var shape in shapes)
        {
            var result = await fn.InvokeAsync(Args(
                Services(Principal(), HashOf(CallerA)), ("filter", shape), ("pages", new[] { 1, 2 })));

            result?.ToString().Should().Be("echo:hi:2:2.5:2");
        }

        counter.Calls.Should().Be(shapes.Length);
    }

    [Fact]
    public async Task Uncheckable_argument_value_fails_closed()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);

        var ex = await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("filter", new { UserId = "x" }))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Argument_nesting_beyond_limit_fails_closed()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);
        var json = string.Concat(Enumerable.Repeat("[", CallerOwnedArgumentInspector.MaxDepth + 2))
            + string.Concat(Enumerable.Repeat("]", CallerOwnedArgumentInspector.MaxDepth + 2));
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 256 });

        var ex = await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("filter", doc.RootElement.Clone()))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Argument_node_budget_exhaustion_fails_closed()
    {
        var counter = new CallCounter();
        var fn = WrapRead(counter);
        var many = Enumerable.Range(0, CallerOwnedArgumentInspector.MaxNodes + 1).Cast<object?>().ToList();

        var ex = await ShouldRejectScope(() =>
            fn.InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("filter", many))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData("entity_id", true)]
    [InlineData("Entity-ID", true)]
    [InlineData("household.id", true)]
    [InlineData("OwNeR", true)]
    [InlineData("USER_ID", true)]
    [InlineData("input", false)]
    [InlineData("entity", true)]
    [InlineData("entities", true)]
    [InlineData("household", true)]
    [InlineData("Households", true)]
    [InlineData("username", true)]
    [InlineData("username_hint", true)]
    [InlineData("owners", true)]
    [InlineData("owners_count", true)]
    [InlineData("ownerUserId", true)]
    [InlineData("OwnerUserID", true)]
    [InlineData("OWNERUSERID", true)]
    [InlineData("owneruserid", true)]
    [InlineData("owner1id", true)]
    [InlineData("filterownerid", true)]
    [InlineData("newUser2", true)]
    [InlineData("targetEntity", true)]
    [InlineData("oid", true)]
    [InlineData("callerOid", true)]
    [InlineData("objectId", true)]
    [InlineData("objectid", true)]
    [InlineData("caller_object_ids", true)]
    [InlineData("subject", true)]
    [InlineData("subjectId", true)]
    [InlineData("clientId", true)]
    [InlineData("clientid", true)]
    [InlineData("ｏｗｎｅｒUserId", true)]
    [InlineData("filterOWNERid", true)]
    [InlineData("accountUSERid", true)]
    [InlineData("my_USERid", true)]
    [InlineData("callerOIDvalue", true)]
    [InlineData("holder", true)]
    [InlineData("accountHolder", true)]
    [InlineData("members", true)]
    [InlineData("memberId", true)]
    [InlineData("granteeId", true)]
    [InlineData("customer_ids", true)]
    [InlineData("tenant", true)]
    [InlineData("tenantId", true)]
    [InlineData("principal", true)]
    [InlineData("PRINCIPALid", true)]
    [InlineData("asset_ref", false)]
    [InlineData("assetRef", false)]
    [InlineData("includeDisposed", false)]
    [InlineData("assetType", false)]
    [InlineData("page_size", false)]
    [InlineData("reference", false)]
    [InlineData("status_error", false)]
    [InlineData("down_error", false)]
    [InlineData("void", false)]
    [InlineData("android", false)]
    [InlineData("include_disposed", false)]
    [InlineData("confirmation_token", false)]
    [InlineData("payload_hash", false)]
    [InlineData("amount", false)]
    public void IsForbiddenName_matches_words_and_joined_forms(string name, bool expected)
    {
        CallerOwnedArgumentInspector.IsForbiddenName(name).Should().Be(expected);
    }

    [Fact]
    public void IsForbiddenName_fails_closed_on_null_and_unnormalizable_names()
    {
        CallerOwnedArgumentInspector.IsForbiddenName(null).Should().BeTrue();
        CallerOwnedArgumentInspector.IsForbiddenName("bad\uD800name").Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // AiConfirmFunction
    // ------------------------------------------------------------------

    private static AIFunctionArguments ConfirmArgs(IServiceProvider sp, string token, string? payloadHash = null)
    {
        var args = new AIFunctionArguments { Services = sp };
        args["input"] = "hi";
        args[AiConfirmArgumentNames.ConfirmationToken] = token;
        args[AiConfirmArgumentNames.PayloadHash] = payloadHash ?? BaselinePayloadHash();
        return args;
    }

    private static string BaselinePayloadHash()
    {
        var baseline = new AIFunctionArguments { ["input"] = "hi" };
        return ConfirmPayloadHashRecomputer.ComputeCanonicalHash(baseline);
    }

    private static AiConfirmFunction BuildConfirm(IConfirmationTokenStore store, CallCounter counter) =>
        BuildConfirm(store, MakeEcho(counter, ConfirmName));

    private static AiConfirmFunction BuildConfirm(
        IConfirmationTokenStore store, AIFunction inner, ILogger<AiConfirmFunction>? logger = null)
    {
        var descriptor = new AiToolDescriptor(Scope, ConfirmName, _ => inner, AiToolKind.Confirm, EntityScopeRequirement.CallerOwned);
        return new AiConfirmFunction(inner, descriptor, PreviewName, store, logger ?? NullLogger<AiConfirmFunction>.Instance);
    }

    private static ConfirmationTokenEntry Entry(string callerHash, string? entityId = null) => new()
    {
        TokenSha256 = new string('a', 64),
        CallerSubjectHash = callerHash,
        ToolScope = Scope,
        ToolName = PreviewName,
        PayloadHashSha256 = BaselinePayloadHash(),
        EntityId = entityId,
        State = ConfirmationTokenState.InFlight,
        IssuedAt = DateTimeOffset.UtcNow,
        ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
    };

    private static InMemoryConfirmationTokenStore RealStore() =>
        new(TimeProvider.System, new StaticOptionsMonitor(new AiOptions
        {
            Safety =
            {
                Confirm =
                {
                    InFlightGrace = TimeSpan.FromSeconds(30),
                    Storage = { Type = AiConfirmTokenStorageType.InMemory },
                },
            },
        }));

    [Fact]
    public async Task Confirm_token_issued_to_one_caller_cannot_be_used_by_another()
    {
        var store = RealStore();
        var counter = new CallCounter();
        var confirm = BuildConfirm(store, counter);
        var token = await store.IssueAsync(
            HashOf(CallerA), Scope, PreviewName, BaselinePayloadHash(), entityId: null, TimeSpan.FromMinutes(5), CancellationToken.None);

        var asOtherCaller = async () => await confirm.InvokeAsync(ConfirmArgs(Services(Principal(CallerB), HashOf(CallerB)), token));

        var ex = await asOtherCaller.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        ex.Which.ErrorCode.Should().Be(AiSafetyErrorCodes.WriteRequiresPreview);
        ex.Which.ReasonCode.Should().BeNull("another caller's token looks like an unknown one");
        counter.Calls.Should().Be(0);

        // The rightful caller can still redeem the untouched token.
        var result = await confirm.InvokeAsync(ConfirmArgs(Services(Principal(CallerA), HashOf(CallerA)), token));
        result?.ToString().Should().Be("echo:hi");
        counter.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Confirm_with_owner_argument_is_rejected_before_claim()
    {
        var store = new Mock<IConfirmationTokenStore>(MockBehavior.Strict);
        var counter = new CallCounter();
        var confirm = BuildConfirm(store.Object, counter);
        var args = ConfirmArgs(Services(Principal(), HashOf(CallerA)), "tok");
        args["UserId"] = CallerB;

        var ex = await ShouldRejectScope(() => confirm.InvokeAsync(args).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedForbiddenArgument);
        store.VerifyNoOtherCalls();
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Confirm_from_unauthenticated_caller_is_rejected_before_claim()
    {
        var store = new Mock<IConfirmationTokenStore>(MockBehavior.Strict);
        var counter = new CallCounter();
        var confirm = BuildConfirm(store.Object, counter);

        var ex = await ShouldRejectScope(() =>
            confirm.InvokeAsync(ConfirmArgs(Services(Principal(authenticated: false), HashOf(CallerA)), "tok")).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerNotAuthenticated);
        store.VerifyNoOtherCalls();
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Confirm_with_malformed_object_id_is_rejected_before_claim()
    {
        var store = new Mock<IConfirmationTokenStore>(MockBehavior.Strict);
        var counter = new CallCounter();
        var confirm = BuildConfirm(store.Object, counter);

        var ex = await ShouldRejectScope(() =>
            confirm.InvokeAsync(ConfirmArgs(Services(Principal("not-a-guid"), HashOf("not-a-guid")), "tok")).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerObjectIdInvalid);
        store.VerifyNoOtherCalls();
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Confirm_granted_for_a_different_caller_hash_is_rejected_and_abandoned()
    {
        // Defence in depth: even if a store returned Granted for a row bound to
        // another caller, the confirm-time re-check refuses and rolls back.
        var store = new Mock<IConfirmationTokenStore>(MockBehavior.Strict);
        store.Setup(s => s.ClaimAsync("tok", HashOf(CallerA), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfirmTokenClaimResult.Granted(Entry(HashOf(CallerB))));
        store.Setup(s => s.AbandonAsync("tok", HashOf(CallerA), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var counter = new CallCounter();
        var confirm = BuildConfirm(store.Object, counter);

        var ex = await ShouldRejectScope(() =>
            confirm.InvokeAsync(ConfirmArgs(Services(Principal(), HashOf(CallerA)), "tok")).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerSubjectMismatch);
        store.Verify(s => s.AbandonAsync("tok", HashOf(CallerA), It.IsAny<CancellationToken>()), Times.Once);
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Confirm_granted_with_bound_entity_is_rejected_and_abandoned()
    {
        var store = new Mock<IConfirmationTokenStore>(MockBehavior.Strict);
        store.Setup(s => s.ClaimAsync("tok", HashOf(CallerA), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfirmTokenClaimResult.Granted(Entry(HashOf(CallerA), entityId: "ent-42")));
        store.Setup(s => s.AbandonAsync("tok", HashOf(CallerA), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var counter = new CallCounter();
        var confirm = BuildConfirm(store.Object, counter);

        var ex = await ShouldRejectScope(() =>
            confirm.InvokeAsync(ConfirmArgs(Services(Principal(), HashOf(CallerA)), "tok")).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedEntityBound);
        store.Verify(s => s.AbandonAsync("tok", HashOf(CallerA), It.IsAny<CancellationToken>()), Times.Once);
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Confirm_granted_for_same_caller_invokes_inner_tool()
    {
        var store = new Mock<IConfirmationTokenStore>(MockBehavior.Strict);
        store.Setup(s => s.ClaimAsync("tok", HashOf(CallerA), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfirmTokenClaimResult.Granted(Entry(HashOf(CallerA))));
        store.Setup(s => s.CompleteAsync("tok", HashOf(CallerA), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var counter = new CallCounter();
        var confirm = BuildConfirm(store.Object, counter);

        var result = await confirm.InvokeAsync(ConfirmArgs(Services(Principal(), HashOf(CallerA)), "tok"));

        result?.ToString().Should().Be("echo:hi");
        counter.Calls.Should().Be(1);
    }

    // ------------------------------------------------------------------
    // AiToolRegistry
    // ------------------------------------------------------------------

    public sealed record OwnerFilter(string Category, string OwnerId);

    public sealed record BenignFilter(string Category, int Page);

    public sealed record BenignRange(int Min, decimal Max, bool Open);

    public sealed record BenignQuery(string Category, string[] Tags, BenignRange? Range = null);

    private static AiToolRegistry BuildRegistry(params AiToolDescriptor[] descriptors) =>
        new(descriptors,
            new ServiceCollection().BuildServiceProvider(),
            new DefaultAiTelemetryRedactor(Options.Create(new AiTelemetryRedactorOptions
            {
                MerchantHashSecret = new string('x', 32),
                HmacPrefixLength = 12,
            })),
            NullLogger<SafetyAIFunction>.Instance,
            Mock.Of<IConfirmationTokenStore>(),
            NullLogger<AiConfirmFunction>.Instance,
            NullLogger<AiToolRegistry>.Instance);

    private static AiToolDescriptor CallerOwnedRead(AIFunction fn) =>
        new(Scope, fn.Name, _ => fn, AiToolKind.Read, EntityScopeRequirement.CallerOwned);

    [Fact]
    public void Registry_accepts_caller_owned_tool_with_clean_schema()
    {
        var fn = CallerOwnedTool.Create((VerifiedCaller caller, BenignFilter filter, string input) => "ok", ToolName);

        var registry = BuildRegistry(CallerOwnedRead(fn));

        registry.Count.Should().Be(1);
        registry.GetAll().Single().Should().BeOfType<TelemetryAIFunction>()
            .Which.Inner.Should().BeOfType<SafetyAIFunction>()
            .Which.Descriptor.EntityScope.Should().Be(EntityScopeRequirement.CallerOwned);
    }

    [Theory]
    [InlineData("user_id")]
    [InlineData("userId")]
    [InlineData("entityId")]
    [InlineData("householdId")]
    [InlineData("owner")]
    [InlineData("ownerUserId")]
    [InlineData("owneruserid")]
    public void Registry_rejects_caller_owned_tool_whose_schema_declares_owner_argument(string parameterName)
    {
        using var schemaDoc = JsonDocument.Parse(
            """{"type":"object","properties":{"input":{"type":"string"},""" + JsonSerializer.Serialize(parameterName)
            + """:{"type":"string"}},"additionalProperties":false}""");
        var fn = new SchemaOnlyFunction(ToolName, schemaDoc.RootElement.Clone());

        FluentActions.Invoking(() => BuildRegistry(CallerOwnedRead(fn)))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*EntityScope=CallerOwned*caller_owned_schema_owner_argument*");
    }

    [Fact]
    public void Registry_rejects_caller_owned_tool_whose_nested_schema_declares_owner_argument()
    {
        var fn = CallerOwnedTool.Create((VerifiedCaller caller, OwnerFilter filter) => "ok", ToolName);

        FluentActions.Invoking(() => BuildRegistry(CallerOwnedRead(fn)))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*caller_owned_schema_owner_argument*");
    }

    [Fact]
    public void Registry_rejects_caller_owned_tool_whose_schema_is_too_deep_to_inspect()
    {
        var deep = string.Concat(Enumerable.Repeat("""{"type":"array","items":""", CallerOwnedArgumentInspector.MaxDepth + 2))
            + """{"type":"string"}""" + new string('}', CallerOwnedArgumentInspector.MaxDepth + 2);
        deep = """{"type":"object","properties":{"deep":""" + deep + """},"additionalProperties":false}""";
        using var schemaDoc = JsonDocument.Parse(deep, new JsonDocumentOptions { MaxDepth = 256 });
        var fn = new SchemaOnlyFunction(ToolName, schemaDoc.RootElement.Clone());

        FluentActions.Invoking(() => BuildRegistry(CallerOwnedRead(fn)))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*caller_owned_schema_uncheckable*");
    }

    [Fact]
    public void Registry_does_not_apply_owner_schema_rule_to_other_scopes()
    {
        var fn = AIFunctionFactory.Create((string entity_id, string input) => "ok", name: ToolName);
        var descriptor = new AiToolDescriptor(Scope, ToolName, _ => fn, AiToolKind.Read, EntityScopeRequirement.RequiresEntityClaim);

        BuildRegistry(descriptor).Count.Should().Be(1);
    }

    [Fact]
    public void Registry_accepts_caller_owned_preview_confirm_pair()
    {
        var preview = CallerOwnedTool.Create((VerifiedCaller caller, string input) => "preview", PreviewName);
        var confirm = CallerOwnedTool.Create((VerifiedCaller caller, string input) => "done", ConfirmName);

        var registry = BuildRegistry(
            new AiToolDescriptor(Scope, PreviewName, _ => preview, AiToolKind.WritePreview, EntityScopeRequirement.CallerOwned,
                ConfirmToolName: ConfirmName, PreviewPayloadType: typeof(object)),
            new AiToolDescriptor(Scope, ConfirmName, _ => confirm, AiToolKind.Confirm, EntityScopeRequirement.CallerOwned));

        registry.Count.Should().Be(2);
    }

    [Theory]
    [InlineData((int)EntityScopeRequirement.CallerOwned, (int)EntityScopeRequirement.RequiresEntityClaim)]
    [InlineData((int)EntityScopeRequirement.CallerOwned, (int)EntityScopeRequirement.RequiresHouseholdClaim)]
    [InlineData((int)EntityScopeRequirement.RequiresEntityClaim, (int)EntityScopeRequirement.CallerOwned)]
    [InlineData((int)EntityScopeRequirement.RequiresHouseholdClaim, (int)EntityScopeRequirement.CallerOwned)]
    public void Registry_rejects_preview_confirm_pair_with_unequal_scopes(int previewScopeValue, int confirmScopeValue)
    {
        var previewScope = (EntityScopeRequirement)previewScopeValue;
        var confirmScope = (EntityScopeRequirement)confirmScopeValue;
        var preview = AIFunctionFactory.Create((string input) => "preview", name: PreviewName);
        var confirm = AIFunctionFactory.Create((string input) => "done", name: ConfirmName);

        FluentActions.Invoking(() => BuildRegistry(
                new AiToolDescriptor(Scope, PreviewName, _ => preview, AiToolKind.WritePreview, previewScope,
                    ConfirmToolName: ConfirmName, PreviewPayloadType: typeof(object)),
                new AiToolDescriptor(Scope, ConfirmName, _ => confirm, AiToolKind.Confirm, confirmScope)))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*MUST declare the same EntityScope*");
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private sealed class SchemaOnlyFunction(string name, JsonElement schema) : AIFunction
    {
        public override string Name => name;
        public override JsonElement JsonSchema => schema;

        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
            ValueTask.FromResult<object?>("ok");
    }

    private sealed class StaticOptionsMonitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue { get; } = value;
        public AiOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<AiOptions, string?> listener) => null;
    }
}
