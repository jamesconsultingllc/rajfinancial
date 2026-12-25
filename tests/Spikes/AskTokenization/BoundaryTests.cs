using System.Text.Json;
using Anonymize.Engine;
using Anonymize.Engine.Core.Configuration;
using Anonymize.Engine.Core.Entities.Variants;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Ai.Citation;
using RajFinancial.Shared.Contracts.Ai;
using Xunit;

namespace AskTokenization;

public sealed class BoundaryTests
{
    [Fact]
    public async Task Profile_update_changes_subsequent_matches_in_the_same_session()
    {
        var profile = EntityProfile.Empty with { Accounts = [new("first", "87651881", null)] };
        using var session = new AnonymizationSession(new EngineConfig([], profile), ReplacementStyle.Token);
        var engine = AnonymizeEngine.CreateTextEngine();
        const string number = "98765432";
        var before = await engine.AnonymizeTextAsync(session, number);
        before.Text.Should().Be(number);
        before.TokensEmitted.Should().BeEmpty();

        session.ApplyProfile(new EngineConfig([], profile with
        {
            Accounts = [..profile.Accounts, new("second", number, null)]
        }));
        var after = await engine.AnonymizeTextAsync(session, number);
        after.Text.Should().Be(after.TokensEmitted.Single());
        engine.RehydrateText(session, after.Text, after.TokensEmitted).Text.Should().Be(number);
    }

    private static ChatMessage ToolResult(string label = "Zinnia Marlow", string? memo = null)
    {
        var fields = new Fields("98765432", 10, new DateOnly(2025, 1, 1), label, memo);
        return new(ChatRole.Tool, [new FunctionResultContent(LookupContract.CallId, JsonSerializer.SerializeToElement(fields))]);
    }

    private static IEnumerable<string> Decoded(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                return value.EnumerateObject().SelectMany(p => Decoded(p.Value).Prepend(p.Name));
            case JsonValueKind.Array:
                return value.EnumerateArray().SelectMany(Decoded);
            case JsonValueKind.String when value.GetString()!.StartsWith('{'):
                return Decoded(JsonSerializer.Deserialize<JsonElement>(value.GetString()!));
            default:
                return [value.ToString()];
        }
    }

    [Fact]
    public async Task Raw_engine_matches_an_unrelated_amount_and_year_so_do_not_declare_bare_suffixes()
    {
        var profile = EntityProfile.Empty with { Accounts = [new("example", "87651881", null)] };
        using var session = new AnonymizationSession(new EngineConfig([], profile), ReplacementStyle.Token);
        var engine = AnonymizeEngine.CreateTextEngine();

        foreach (var text in new[] { "My balance is $1881", "Year 1881" })
        {
            var output = await engine.AnonymizeTextAsync(session, text);
            output.TokensEmitted.Should().NotBeEmpty();
            output.Text.Should().Be(text.Replace("1881", output.TokensEmitted.Single(), StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Two_sends_restore_for_the_tool_but_replay_only_the_provider_form()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        request.Context = new("87651881", 345.67m, new DateOnly(2025, 4, 11), "Business", "Quarterly review");
        using var loop = new ChatClientBuilder(request).UseFunctionInvocation().Build();
        var question = new ChatMessage(ChatRole.User,
            [new TextContent("I live in New York. Check 8765"), new TextContent("1881")])
        {
            RawRepresentation = new OpenAI.Chat.UserChatMessage("raw-only"),
            AdditionalProperties = new() { ["extra"] = "metadata-only" }
        };

        var response = await loop.GetResponseAsync([question], request.Options);

        request.ToolCity.Should().Be("New York");
        provider.Bodies.Should().HaveCount(2);
        var forbidden = new[] { "87651881", "68192026", "98765432" }
            .SelectMany(AccountVariants.Generate).Concat(NameVariants.Generate(Boundary.Name))
            .Concat(AddressVariants.Generate(Boundary.Address)).Select(v => v.Text)
            .Concat(["8765", "Zoë", "Business", "raw-only", "metadata-only"]).ToArray();
        var emissions = request.Emissions;
        foreach (var body in provider.Bodies)
        {
            var values = Decoded(JsonSerializer.Deserialize<JsonElement>(body)).ToArray();
            values.Should().Contain(v => emissions.Contains(v) && v.Contains("BUSINESS", StringComparison.Ordinal));
            foreach (var value in values)
            {
                var residual = request.Emissions.Aggregate(value, (s, token) => s.Replace(token, " ", StringComparison.Ordinal));
                Boundary.ContainsProtected(residual, forbidden).Should().BeFalse();
            }
            body.Should().Contain("[[ANON_").And.Contain("345.67").And.Contain("2025-04-11").And.Contain("Cash");
            values.Should().Contain("Quarterly review");
        }
        request.SawAdapterRawCall.Should().BeTrue();
        provider.CityToken.Should().NotBeEmpty();
        using var second = JsonDocument.Parse(provider.Bodies[1]);
        var sent = second.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        var assistant = sent.Single(m => m.GetProperty("role").GetString() == "assistant");
        assistant.GetProperty("content").GetString().Should().Be(provider.CityToken);
        var call = assistant.GetProperty("tool_calls")[0];
        call.GetProperty("id").GetString().Should().Be(LookupContract.CallId);
        var args = JsonSerializer.Deserialize<JsonElement>(call.GetProperty("function").GetProperty("arguments").GetString()!);
        args.GetProperty(LookupContract.City).GetString().Should().Be(provider.CityToken);
        var tool = sent.Single(m => m.GetProperty("role").GetString() == "tool");
        var result = JsonSerializer.Deserialize<JsonElement>(tool.GetProperty("content").GetString()!);
        request.Emissions.Should().Contain(result.GetProperty("account").GetString()!);
        request.Emissions.Should().Contain(result.GetProperty("label").GetString()!);
        var terminal = response.Messages[^1];
        terminal.Role.Should().Be(ChatRole.Assistant);
        terminal.RawRepresentation.Should().BeNull();
        CitationResponseParser.ParseAndValidateShape(terminal.Text, out var reply).IsValid.Should().BeTrue();
        reply!.Answer.Should().Be("New York");
        var split = JsonSerializer.Serialize(new { answer = provider.CityToken, question = "Check", citations = Array.Empty<object>() });
        var cut = split.IndexOf(provider.CityToken, StringComparison.Ordinal) + 8;
        request.RestoreFinal(new(ChatRole.Assistant, [new TextContent(split[..cut]), new TextContent(split[cut..])]))
            .Should().Contain("New York");
    }

    [Fact]
    public async Task Replay_authorizes_only_tokens_repeated_in_the_provider_turn_without_the_source_question()
    {
        using var provider = new OfflineProvider { EchoQuestion = true };
        using var request = new Boundary(provider.Client);
        const string question = "I live in New York. Business";
        var first = await request.GetResponseAsync([new(ChatRole.User, "87651881"), new(ChatRole.User, question)], request.Options);
        var account = request.Emissions.Single(t => t.Contains("ACCOUNT", StringComparison.Ordinal));
        var business = request.Emissions.Single(t => t.Contains("BUSINESS", StringComparison.Ordinal));
        first.Messages.Single().Text.Should().Be(question);

        await request.GetResponseAsync([first.Messages.Single(), ToolResult()]);

        provider.Bodies[1].Should().Contain(business).And.NotContain(account);
        var payload = JsonSerializer.Serialize(new { answer = business, question = account, citations = Array.Empty<object>() });
        using var restored = JsonDocument.Parse(request.RestoreJson(payload));
        restored.RootElement.GetProperty("answer").GetString().Should().Be("Business");
        restored.RootElement.GetProperty("question").GetString().Should().Be(account);
    }

    [Fact]
    public async Task Embedded_json_in_system_text_stops_a_normal_question()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        const string document = """{"city":"\u004e\u0065\u0077\u0020\u0059\u006f\u0072\u006b"}""";
        var send = request.Awaiting(r => r.GetResponseAsync(
            [new(ChatRole.System, document), new(ChatRole.User, "I live in New York")], r.Options));

        await send.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task Embedded_json_in_a_tool_memo_stops_replay()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        var first = await request.GetResponseAsync([new(ChatRole.User, "I live in New York")], request.Options);
        var tool = ToolResult(memo: """{"city":"New\u0020York"}""");
        var send = request.Awaiting(r => r.GetResponseAsync([first.Messages.Single(), tool], r.Options));

        await send.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().ContainSingle();
    }

    [Fact]
    public async Task Unknown_context_label_stops_the_first_send()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        request.Context = new("87651881", 10, new DateOnly(2025, 1, 1), "Juniper Reserve");
        var send = request.Awaiting(r => r.GetResponseAsync([new(ChatRole.User, "I live in New York")], r.Options));

        await send.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Juniper Reserve")]
    [InlineData("Zinnia Marlow Juniper Reserve")]
    public async Task Unknown_or_partially_tokenized_tool_label_stops_replay(string label)
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        var first = await request.GetResponseAsync([new(ChatRole.User, "I live in New York")], request.Options);
        var send = request.Awaiting(r => r.GetResponseAsync([first.Messages.Single(), ToolResult(label)], r.Options));

        await send.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().ContainSingle();
    }

    [Fact]
    public async Task New_tool_only_identifier_rechecks_the_entire_copy_before_second_send()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        using var loop = new ChatClientBuilder(request).UseFunctionInvocation().Build();
        var options = request.Options;
        var send = loop.Awaiting(l => l.GetResponseAsync(
            [new ChatMessage(ChatRole.System, "Report year 5432"), new ChatMessage(ChatRole.User, "I live in New York")], options));

        await send.Should().ThrowAsync<RefusalException>();
        request.ToolCity.Should().Be("New York");
        provider.Bodies.Should().ContainSingle();
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"city":"[[ANON_UNKNOWN]]"}""")]
    [InlineData("""{"city":{"extra":"unexpected"}}""")]
    [InlineData("""{"wrong":"x"}""")]
    [InlineData("altered")]
    public async Task Invalid_arguments_never_invoke_the_tool(string json)
    {
        using var provider = new OfflineProvider
        {
            Arguments = token => json == "altered" ? JsonSerializer.Serialize(LookupContract.Arguments(token.Insert(8, "X"))) : json
        };
        using var request = new Boundary(provider.Client);
        using var loop = new ChatClientBuilder(request).UseFunctionInvocation().Build();
        var options = request.Options;
        var send = loop.Awaiting(l => l.GetResponseAsync([new ChatMessage(ChatRole.User, "I live in New York")], options));

        await send.Should().ThrowAsync<RefusalException>();
        request.ToolCity.Should().BeNull();
        provider.Bodies.Should().ContainSingle();
    }

    [Fact]
    public async Task History_only_protected_value_is_checked_even_in_new_text()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        var scope = new Scope("caller", "household", "entity");
        var history = request.History(scope, new(scope, "Check", "Done", new(["Dove Lane"], [])), true);
        var send = request.Awaiting(r => r.GetResponseAsync([..history, new(ChatRole.User, "dove\tlane")]));

        await send.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task History_only_tool_account_protects_its_suffix_on_the_first_send()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        var scope = new Scope("caller", "household", "entity");
        var history = request.History(scope, new(scope, "Check", "98765432", new([], ["98765432"])), true);
        history.Should().HaveCount(2);
        var send = request.Awaiting(r => r.GetResponseAsync([..history, new(ChatRole.User, "Year 5432")]));

        await send.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task Recheck_scope_and_rebuild_history_under_a_new_namespace()
    {
        var scope = new Scope("caller", "household", "entity");
        var turn = new Turn(scope, "Check 87651881", "Zinnia Marlow", new([], ["87651881"]));
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        foreach (var other in new[] { scope with { Caller = "other" }, scope with { Household = "other" },
                     scope with { Entity = "other" } })
            request.History(other, turn, true).Should().BeEmpty();
        request.History(scope, turn, false).Should().BeEmpty();
        request.History(scope, turn with { Protected = null }, true).Should().BeEmpty();
        var history = request.History(scope, turn, true);
        history.Should().HaveCount(2);
        await request.GetResponseAsync([..history, new(ChatRole.User, "I live in New York")], request.Options);
        provider.Bodies.Single().Should().NotContainAny("87651881", "Zinnia", "Marlow");

        var token = provider.CityToken;
        var payload = JsonSerializer.Serialize(new { answer = token, question = "Check", citations = Array.Empty<object>() });
        using var otherProvider = new OfflineProvider();
        using var fresh = new Boundary(otherProvider.Client);
        await fresh.GetResponseAsync([new(ChatRole.User, "I live in New York")], fresh.Options);
        otherProvider.CityToken.Should().NotBe(token);
        fresh.RestoreJson(payload).Should().Contain(token);
        request.RestoreJson(payload.Insert(payload.IndexOf(token, StringComparison.Ordinal) + 8, "X"))
            .Should().NotContain("New York");
        request.RestoreJson("{" + token).Should().Be("{" + token);
        using var foreignProvider = new OfflineProvider { Arguments = _ => JsonSerializer.Serialize(LookupContract.Arguments(token)) };
        using var foreign = new Boundary(foreignProvider.Client);
        using var loop = new ChatClientBuilder(foreign).UseFunctionInvocation().Build();
        var foreignOptions = foreign.Options;
        var send = loop.Awaiting(l => l.GetResponseAsync([new ChatMessage(ChatRole.User, "I live in New York")], foreignOptions));
        await send.Should().ThrowAsync<RefusalException>();
        foreign.ToolCity.Should().BeNull();
    }

    [Fact]
    public async Task Reject_duplicate_or_out_of_order_replay_and_invalid_citation_members()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        var response = await request.GetResponseAsync([new(ChatRole.User, "I live in New York")], request.Options);
        var call = response.Messages.Single();
        var result = ToolResult();
        var duplicate = request.Awaiting(r => r.GetResponseAsync([call, call, result], r.Options));
        var reversed = request.Awaiting(r => r.GetResponseAsync([result, call], r.Options));

        await duplicate.Should().ThrowAsync<RefusalException>();
        await reversed.Should().ThrowAsync<RefusalException>();
        var invalid = request.Invoking(r => r.RestoreJson("""{"answer":"Check","question":"Check","citations":[null]}"""));
        invalid.Should().Throw<RefusalException>();
        provider.Bodies.Should().ContainSingle();
    }

    [Theory]
    [InlineData("other", "New York", "New York")]
    [InlineData(LookupContract.CallId, "different", "New York")]
    [InlineData(LookupContract.CallId, "New York", "different")]
    public async Task Replay_requires_matching_id_text_and_argument(string id, string text, string city)
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        await request.GetResponseAsync([new(ChatRole.User, "I live in New York")], request.Options);
        var replay = request.Awaiting(r => r.GetResponseAsync([new(ChatRole.Assistant,
            [new TextContent(text), new FunctionCallContent(id, LookupContract.Name, LookupContract.Arguments(city))]),
            ToolResult()], r.Options));

        await replay.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().ContainSingle();
    }

    [Fact]
    public async Task Residual_scan_rejects_all_fixture_variants_even_when_not_replaced()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        var variants = AccountVariants.Generate("87651881").Concat(AccountVariants.Generate("68192026"))
            .Concat(NameVariants.Generate(Boundary.Name))
            .Concat(NameVariants.Generate(new("Zoë", null, null, null)))
            .Concat(AddressVariants.Generate(Boundary.Address)).Select(v => v.Text);
        foreach (var variant in variants.Concat(["Business", "Zoe\u0308", "８７６５１８８１"]))
        {
            var send = request.Awaiting(r => r.GetResponseAsync([new(ChatRole.System, variant)]));
            await send.Should().ThrowAsync<RefusalException>();
        }
        provider.Bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task Short_names_can_refuse_fixed_instructions_and_ordinary_questions()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        var texts = new[] { "No markdown fences.", "Show my balance", "Review annual income", "What changed?" };
        var names = new[] { "Mark", "Al", "Ann", "Marlow" };
        names.Select(name => texts.Count(text => Boundary.ContainsProtected(text, [name])))
            .Should().Equal(1, 2, 1, 0);
        var send = request.Awaiting(r => r.GetResponseAsync([new(ChatRole.System, "New York")]));
        await send.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().BeEmpty();
    }

    [Theory]
    [InlineData("New York")]
    [InlineData("New\nYork")]
    [InlineData("new   YORK")]
    [InlineData("New\tYork")]
    [InlineData("New\u2003York")]
    [InlineData("New\u200bYork")]
    [InlineData("Zin\u00adnia")]
    [InlineData("""["New\u0020York"]""")]
    [InlineData("８７６５１８８１")]
    [InlineData("Year 1881")]
    [InlineData("My balance is $1881")]
    [InlineData("Year 2026")]
    public async Task First_question_without_tools_or_context_refuses_residuals(string text)
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        var send = request.Awaiting(r => r.GetResponseAsync([new(ChatRole.User, text)]));

        await send.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().BeEmpty();
    }

    [Fact]
    public async Task Unsupported_paths_do_not_reach_the_adapter()
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        ChatMessage[] messages = [new(ChatRole.User, "Check")];
        foreach (var options in new ChatOptions[]
        {
            new() { ConversationId = "other" }, new() { AdditionalProperties = new() { ["x"] = 1 } },
            new() { RawRepresentationFactory = _ => new object() }
        })
        {
            await request.Awaiting(r => r.GetResponseAsync(messages, options))
                .Should().ThrowAsync<RefusalException>();
        }
        var binary = request.Awaiting(r => r.GetResponseAsync([new(ChatRole.User, [new DataContent(new byte[1], "image/png")])]));
        await binary.Should().ThrowAsync<RefusalException>();
        var replay = request.Awaiting(r => r.GetResponseAsync([new(ChatRole.Assistant, [new FunctionCallContent("other", LookupContract.Name)])]));
        await replay.Should().ThrowAsync<RefusalException>();
        var stream = request.Awaiting(r => r.GetStreamingResponseAsync(messages).FirstAsync().AsTask());
        await stream.Should().ThrowAsync<RefusalException>();
        using var unbound = new Boundary(provider.Client, jsonContract: false);
        var missing = unbound.Awaiting(u => u.GetResponseAsync(messages));
        await missing.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().BeEmpty();
    }

    [Theory]
    [InlineData(1881, 2025, "ordinary")]
    [InlineData(42, 2026, "ordinary")]
    [InlineData(42, 2025, "memo: New York")]
    [InlineData(42, 2025, "memo: New\nYork")]
    [InlineData(42, 2025, "memo: New\u2060York")]
    [InlineData(42, 2025, """{"city":"New\u0020York"}""")]
    public async Task Typed_collision_or_unmarked_repeat_stops_the_send(int amount, int year, string memo)
    {
        using var provider = new OfflineProvider();
        using var request = new Boundary(provider.Client);
        request.Context = new("87651881", amount, new DateOnly(year, 4, 11), "Business", memo);
        var send = request.Awaiting(r => r.GetResponseAsync([new(ChatRole.User, "Check")]));

        await send.Should().ThrowAsync<RefusalException>();
        provider.Bodies.Should().BeEmpty();
    }

    [Theory]
    [InlineData("12 Oak Street: $5")]
    [InlineData("2025-04-11, 12 Oak Street: $97", 12)]
    [InlineData("Balance $12345")]
    [InlineData("Balance $12B")]
    [InlineData("Balance $3M")]
    [InlineData("$5 to 12 Oak Street")]
    public void No_restoration_exemption(string answer, int cited = 5)
    {
        AiCitationValidator.Validate(new AiAnsweredQuestion
        {
            Question = "Balance?", Answer = answer, Citations = [Source("Oak", cited)]
        }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Numeric_coverage_does_not_prove_grounding()
    {
        var sources = new[] { Source("Oak", 5), Source("Elm", 8) };
        var reply = new AiAnsweredQuestion { Question = "Balance?", Answer = "Elm $5, Oak $8", Citations = sources };

        AiCitationValidator.Validate(reply).IsValid.Should().BeTrue();
        sources.Count(s => reply.Answer.Contains($"{s.SourceLabel} ${s.Value}", StringComparison.Ordinal))
            .Should().Be(0);
    }

    private static AiCitation Source(string name, decimal value) =>
        new() { SourceId = name, SourceLabel = name, Value = value, CurrencyCode = "USD" };
}
