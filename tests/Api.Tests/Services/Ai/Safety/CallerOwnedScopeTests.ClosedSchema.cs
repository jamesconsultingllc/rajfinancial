using System.Security.Claims;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Moq;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Auth;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety;

/// <summary>
/// Closed-schema, argument-matching and verified-caller rules for
/// <see cref="EntityScopeRequirement.CallerOwned"/>.
/// </summary>
public partial class CallerOwnedScopeTests
{
    public sealed record TreeNode(string Label, TreeNode[]? Children = null);

    public enum SampleKind
    {
        First,
        Second,
    }

    private static AIFunction WhoAmI() =>
        CallerOwnedTool.Create((VerifiedCaller caller) => caller.ObjectId.ToString(), ToolName);

    // ------------------------------------------------------------------
    // Identity
    // ------------------------------------------------------------------

    [Fact]
    public async Task Object_id_on_an_unauthenticated_identity_is_not_used()
    {
        var counter = new CallCounter();
        var principal = new ClaimsPrincipal(
        [
            new ClaimsIdentity([new Claim("name", "x")], "Test"),
            new ClaimsIdentity([new Claim(JwtClaimNames.Oid, CallerA)]),
        ]);

        var ex = await ShouldRejectScope(() =>
            WrapRead(counter).InvokeAsync(Args(Services(principal, HashOf(CallerA)))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerObjectIdInvalid);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Tool_receives_the_verified_caller()
    {
        var fn = Wrap(WhoAmI());
        var args = new AIFunctionArguments { Services = Services(Principal(), HashOf(CallerA)) };

        var result = await fn.InvokeAsync(args);

        result?.ToString().Should().Be(CallerA);
    }

    [Fact]
    public async Task Administrator_with_entity_and_household_claims_is_still_only_themselves()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(JwtClaimNames.Oid, CallerA),
            new Claim(ClaimTypes.Role, "Administrator"),
            new Claim("roles", "Administrator"),
            new Claim(AiSafetyClaimTypes.EntityId, CallerB),
            new Claim(AiSafetyClaimTypes.HouseholdId, CallerB),
        ], "Test"));
        var args = new AIFunctionArguments { Services = Services(principal, HashOf(CallerA)) };

        var result = await Wrap(WhoAmI()).InvokeAsync(args);

        result?.ToString().Should().Be(CallerA);
    }

    [Fact]
    public async Task Tool_without_a_verified_caller_fails()
    {
        var args = new AIFunctionArguments { Services = Services(Principal(), HashOf(CallerA)) };

        var act = async () => await WhoAmI().InvokeAsync(args);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*No verified caller*");
    }

    [Fact]
    public async Task Model_cannot_supply_the_verified_caller_parameter()
    {
        var args = new AIFunctionArguments
        {
            Services = Services(Principal(), HashOf(CallerA)),
            ["caller"] = new Dictionary<string, object?> { ["value"] = CallerB },
        };

        var ex = await ShouldRejectScope(() => Wrap(WhoAmI()).InvokeAsync(args).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUndeclared);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
    }

    [Fact]
    public async Task Confirm_tool_receives_the_verified_caller()
    {
        var store = RealStore();
        var inner = CallerOwnedTool.Create(
            (VerifiedCaller caller, string input) => caller.ObjectId.ToString(), ConfirmName);
        var confirm = BuildConfirm(store, inner);
        var token = await IssueToCallerA(store);

        var result = await confirm.InvokeAsync(ConfirmArgs(Services(Principal(), HashOf(CallerA)), token));

        result?.ToString().Should().Be(CallerA);
    }

    // ------------------------------------------------------------------
    // Arguments compared with the schema
    // ------------------------------------------------------------------

    [Fact]
    public async Task Factory_binder_turns_a_raw_string_into_an_object_and_the_scope_refuses_it()
    {
        const string raw = """{"OwnerId":"x"}""";
        Dictionary<string, string>? received = null;
        var inner = AIFunctionFactory.Create(
            (Dictionary<string, string> filter) =>
            {
                received = filter;
                return "ok";
            },
            name: ToolName);

        // Why the check exists: the binder parses the text, so the tool sees a
        // dictionary where a value-only inspection sees a plain string.
        await inner.InvokeAsync(new AIFunctionArguments { ["filter"] = raw });
        received.Should().ContainKey("OwnerId");
        received = null;

        var args = new AIFunctionArguments { Services = Services(Principal(), HashOf(CallerA)), ["filter"] = raw };
        var ex = await ShouldRejectScope(() => Wrap(inner).InvokeAsync(args).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        received.Should().BeNull();
    }

    [Fact]
    public async Task Raw_string_for_a_typed_object_parameter_is_refused()
    {
        var calls = 0;
        var inner = CallerOwnedTool.Create((BenignFilter filter) => ++calls, ToolName);
        const string raw = """{"category":"cash","page":1}""";

        // The builder uses the same binder, which accepts the text on its own.
        await inner.InvokeAsync(new AIFunctionArguments { ["filter"] = raw });
        calls.Should().Be(1);

        var args = new AIFunctionArguments { Services = Services(Principal(), HashOf(CallerA)), ["filter"] = raw };
        var ex = await ShouldRejectScope(() => Wrap(inner).InvokeAsync(args).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        calls.Should().Be(1);
    }

    [Fact]
    public async Task Undeclared_top_level_argument_is_refused()
    {
        var counter = new CallCounter();

        var ex = await ShouldRejectScope(() =>
            WrapRead(counter).InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("extra", 1))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUndeclared);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData("""{"category":"a","page":1,"extra":2}""", AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUndeclared)]
    [InlineData("""{"Category":"a","page":1}""", AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUndeclared)]
    [InlineData("""{"category":{"a":1},"page":1}""", AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch)]
    [InlineData("""{"category":["a"],"page":1}""", AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch)]
    [InlineData("""{"category":" {\"ownerId\":\"x\"} ","page":1}""", AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentEmbeddedJson)]
    [InlineData("""{"category":"a","page":1,"ownerUserId":"x"}""", AiSafetyTelemetry.ErrorTypeCallerOwnedForbiddenArgument)]
    [InlineData("""["a"]""", AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch)]
    [InlineData("7", AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentTypeMismatch)]
    public async Task Nested_value_that_does_not_match_the_schema_is_refused(string json, string reason)
    {
        var fn = Wrap(CallerOwnedTool.Create((BenignFilter filter) => "ok", ToolName));
        using var doc = JsonDocument.Parse(json);
        var args = new AIFunctionArguments
        {
            Services = Services(Principal(), HashOf(CallerA)),
            ["filter"] = doc.RootElement.Clone(),
        };

        var ex = await ShouldRejectScope(() => fn.InvokeAsync(args).AsTask());

        ex.ReasonCode.Should().Be(reason);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
    }

    [Theory]
    [InlineData("""{"a":1}""")]
    [InlineData("""[1,2]""")]
    [InlineData(" \n{}")]
    [InlineData("[]")]
    [InlineData("""/* c */ {"a":1,}""")]
    public async Task Text_holding_a_json_object_or_array_is_refused(string text)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(text));
        foreach (object value in new object[] { text, doc.RootElement.Clone() })
        {
            var counter = new CallCounter();

            var ex = await ShouldRejectScope(() =>
                WrapRead(counter).InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("input", value))).AsTask());

            ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentEmbeddedJson);
            ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
            counter.Calls.Should().Be(0);
        }
    }

    [Fact]
    public async Task Text_holding_very_deep_json_is_refused()
    {
        var text = new string('[', 500) + new string(']', 500);

        var ex = await ShouldRejectScope(() =>
            WrapRead(new CallCounter()).InvokeAsync(Args(Services(Principal(), HashOf(CallerA)), ("input", text))).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentEmbeddedJson);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("")]
    [InlineData("[draft] savings")]
    [InlineData("{not json")]
    [InlineData("42")]
    public async Task Ordinary_text_is_allowed(string text)
    {
        var counter = new CallCounter();

        var result = await WrapRead(counter).InvokeAsync(
            Args(Services(Principal(), HashOf(CallerA)), ("input", text)));

        result?.ToString().Should().Be($"echo:{text}");
    }

    [Fact]
    public async Task Lazy_sequence_is_refused()
    {
        // A lazy sequence can yield different items to the check and to the tool.
        var fn = Wrap(CallerOwnedTool.Create((int[] pages) => "ok", ToolName));
        var args = new AIFunctionArguments
        {
            Services = Services(Principal(), HashOf(CallerA)),
            ["pages"] = Enumerable.Range(0, 3).Where(i => i > 0),
        };

        var ex = await ShouldRejectScope(() => fn.InvokeAsync(args).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUncheckable);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
    }

    [Fact]
    public async Task Recursive_types_are_supported()
    {
        var inner = CallerOwnedTool.Create((VerifiedCaller caller, TreeNode root) => root.Children![0].Children![0].Label, ToolName);
        BuildRegistry(CallerOwnedRead(inner)).Count.Should().Be(1);
        var fn = Wrap(inner);

        async Task<object?> Call(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return await fn.InvokeAsync(new AIFunctionArguments
            {
                Services = Services(Principal(), HashOf(CallerA)),
                ["root"] = doc.RootElement.Clone(),
            });
        }

        var result = await Call("""{"label":"a","children":[{"label":"b","children":[{"label":"c"}]}]}""");
        result?.ToString().Should().Be("c");

        var ex = await ShouldRejectScope(() =>
            Call("""{"label":"a","children":[{"label":"b","children":[{"label":"c","extra":1}]}]}"""));
        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerOwnedArgumentUndeclared);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
    }

    // ------------------------------------------------------------------
    // Schema at registration
    // ------------------------------------------------------------------

    [Fact]
    public void Builder_closes_every_object_and_hides_the_caller()
    {
        var fn = CallerOwnedTool.Create(
            (VerifiedCaller caller, IServiceProvider services, BenignQuery query, string? reference = null) => "ok",
            ToolName,
            "Sample description");

        fn.Description.Should().Be("Sample description");
        fn.JsonSchema.GetProperty("additionalProperties").ValueKind.Should().Be(JsonValueKind.False);
        var properties = fn.JsonSchema.GetProperty("properties");
        properties.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("query", "reference");
        var query = properties.GetProperty("query");
        query.GetProperty("additionalProperties").ValueKind.Should().Be(JsonValueKind.False);
        query.GetProperty("properties").GetProperty("range").GetProperty("additionalProperties").ValueKind
            .Should().Be(JsonValueKind.False);
    }

    [Fact]
    public void Registry_accepts_common_parameter_types_from_the_builder()
    {
        var fn = CallerOwnedTool.Create(
            (VerifiedCaller caller, CancellationToken cancellationToken, string text, SampleKind kind, SampleKind? maybeKind,
                Guid id, DateTimeOffset at, DateOnly? day, decimal amount, int? page, bool flag, string[] refs, BenignQuery query) => "ok",
            ToolName);

        BuildRegistry(CallerOwnedRead(fn)).Count.Should().Be(1);
    }

    [Fact]
    public void Registry_accepts_a_tool_without_model_arguments()
    {
        BuildRegistry(CallerOwnedRead(WhoAmI())).Count.Should().Be(1);
    }

    [Fact]
    public void Registry_refuses_a_tool_that_does_not_take_the_verified_caller()
    {
        ShouldRefuseSchema(
            CallerOwnedTool.Create((string reference) => "ok", ToolName),
            AiSafetyTelemetry.ErrorTypeCallerOwnedCallerParameterMissing);
    }

    [Fact]
    public void Registry_refuses_a_tool_whose_method_is_unknown()
    {
        using var doc = JsonDocument.Parse("""{"type":"object","properties":{},"additionalProperties":false}""");

        ShouldRefuseSchema(
            new SchemaOnlyFunction(ToolName, doc.RootElement.Clone()),
            AiSafetyTelemetry.ErrorTypeCallerOwnedCallerParameterMissing);
    }

    [Fact]
    public void Registry_refuses_the_plain_factory_schema()
    {
        var fn = AIFunctionFactory.Create((BenignFilter filter) => "ok", name: ToolName);

        ShouldRefuseSchema(fn, AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOpen);
    }

    [Fact]
    public void Registry_refuses_open_parameter_types()
    {
        AIFunction[] tools =
        [
            CallerOwnedTool.Create((VerifiedCaller caller, Dictionary<string, string> filter) => "ok", ToolName),
            CallerOwnedTool.Create((VerifiedCaller caller, object filter) => "ok", ToolName),
            CallerOwnedTool.Create((VerifiedCaller caller, JsonElement filter) => "ok", ToolName),
            CallerOwnedTool.Create((VerifiedCaller caller, object[] filters) => "ok", ToolName),
        ];

        foreach (var tool in tools)
        {
            ShouldRefuseSchema(tool, AiSafetyTelemetry.ErrorTypeCallerOwnedSchemaOpen);
        }
    }

    [Theory]
    // Root
    [InlineData("true", "caller_owned_schema_uncheckable")]
    [InlineData("[]", "caller_owned_schema_uncheckable")]
    [InlineData("\"object\"", "caller_owned_schema_uncheckable")]
    [InlineData("{}", "caller_owned_schema_open")]
    [InlineData("""{"type":"string"}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":["object","null"],"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{}}""", "caller_owned_schema_open")]
    [InlineData("""{"type":"object","properties":{},"additionalProperties":true}""", "caller_owned_schema_open")]
    [InlineData("""{"type":"object","properties":{},"additionalProperties":{"type":"string"}}""", "caller_owned_schema_open")]
    [InlineData("""{"type":"object","properties":[],"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    // Keywords that are not understood
    [InlineData("""{"type":"object","patternProperties":{"^o":{"type":"string"}},"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","anyOf":[{"type":"object"}],"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    // Nested nodes
    [InlineData("""{"type":"object","properties":{"a":true},"additionalProperties":false}""", "caller_owned_schema_open")]
    [InlineData("""{"type":"object","properties":{"a":{}},"additionalProperties":false}""", "caller_owned_schema_open")]
    [InlineData("""{"type":"object","properties":{"a":{"description":"x"}},"additionalProperties":false}""", "caller_owned_schema_open")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"object","properties":{}}},"additionalProperties":false}""", "caller_owned_schema_open")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"array"}},"additionalProperties":false}""", "caller_owned_schema_open")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"array","items":true}},"additionalProperties":false}""", "caller_owned_schema_open")]
    [InlineData("""{"type":"object","properties":{"a":{"type":["string","object"],"additionalProperties":false}},"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"anything"}},"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string","properties":{"b":{"type":"string"}}}},"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    // References
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"https://example.com/schema"}},"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"#"}},"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"#/properties/missing"}},"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":7}},"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"#/properties/a"}},"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{"a":{"$ref":"#/properties/b"},"b":{"type":"string"}},"required":["a"],"$defs":{"c":{"type":"object","properties":{"ownerUserId":{"type":"string"}},"additionalProperties":false}},"additionalProperties":false}""", "caller_owned_schema_owner_argument")]
    // Names in required
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"}},"required":["ownerUserId"],"additionalProperties":false}""", "caller_owned_schema_owner_argument")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"}},"required":["b"],"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"}},"required":"a","additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"}},"required":[1],"additionalProperties":false}""", "caller_owned_schema_uncheckable")]
    public void Registry_refuses_schemas_that_are_open_or_unreadable(string schema, string reason)
    {
        using var doc = JsonDocument.Parse(schema);

        ShouldRefuseSchema(new SchemaOnlyFunction(ToolName, doc.RootElement.Clone()), reason);
    }

    private static void ShouldRefuseSchema(AIFunction fn, string reason) =>
        FluentActions.Invoking(() => BuildRegistry(CallerOwnedRead(fn)))
            .Should().Throw<InvalidOperationException>()
            .WithMessage($"*EntityScope=CallerOwned*({reason})*");

    // ------------------------------------------------------------------
    // Confirm
    // ------------------------------------------------------------------

    private static Task<string> IssueToCallerA(InMemoryConfirmationTokenStore store) =>
        store.IssueAsync(
            HashOf(CallerA), Scope, PreviewName, BaselinePayloadHash(), entityId: null, TimeSpan.FromMinutes(5), CancellationToken.None);

    [Fact]
    public async Task Completed_token_is_not_replayed_to_a_caller_who_no_longer_verifies()
    {
        var store = RealStore();
        var counter = new CallCounter();
        var confirm = BuildConfirm(store, counter);
        var token = await IssueToCallerA(store);
        await confirm.InvokeAsync(ConfirmArgs(Services(Principal(), HashOf(CallerA)), token));

        var ex = await ShouldRejectScope(() => confirm.InvokeAsync(
            ConfirmArgs(Services(Principal(authenticated: false), HashOf(CallerA)), token)).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerNotAuthenticated);
        ex.Message.Should().Be(AiSafetyClientMessages.EntityScopeViolation);
        counter.Calls.Should().Be(1);

        // Control: the verified caller still gets the stored result.
        var replay = await confirm.InvokeAsync(ConfirmArgs(Services(Principal(), HashOf(CallerA)), token));
        replay?.ToString().Should().Be("echo:hi");
        counter.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Completed_token_is_not_replayed_when_the_check_after_the_claim_fails()
    {
        // The caller verifies before the claim and stops verifying during it, so
        // only the second check can refuse.
        var identity = new ClaimsIdentity([new Claim(JwtClaimNames.Oid, CallerA)], "Test");
        var completed = Entry(HashOf(CallerA)) with
        {
            State = ConfirmationTokenState.Completed,
            ResultPayloadJson = "\"stored result\"",
        };
        var store = new Mock<IConfirmationTokenStore>(MockBehavior.Strict);
        store.Setup(s => s.ClaimAsync("tok", HashOf(CallerA), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => identity.RemoveClaim(identity.FindFirst(JwtClaimNames.Oid)))
            .ReturnsAsync(ConfirmTokenClaimResult.AlreadyCompleted(completed));
        var counter = new CallCounter();
        var confirm = BuildConfirm(store.Object, counter);

        var ex = await ShouldRejectScope(() => confirm.InvokeAsync(
            ConfirmArgs(Services(new ClaimsPrincipal(identity), HashOf(CallerA)), "tok")).AsTask());

        ex.ReasonCode.Should().Be(AiSafetyTelemetry.ErrorTypeCallerObjectIdInvalid);
        ex.Message.Should().Be(AiSafetyClientMessages.CallerOwnedTokenMismatch)
            .And.NotContain("entity bound").And.NotContain("stored result");
        counter.Calls.Should().Be(0);
    }
}
