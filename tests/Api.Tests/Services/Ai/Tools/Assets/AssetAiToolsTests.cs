using System.Data.Common;
using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;
using RajFinancial.Api.Observability;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Services.Ai.Tools.Assets;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.Auth;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Api.Tests.Services.Ai.Fakes;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;
using RajFinancial.Shared.Entities.Users;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;

namespace RajFinancial.Api.Tests.Services.Ai.Tools.Assets;

/// <summary>
///     The read-only asset tools through the production wiring: registry, safety wrapper, asset
///     service and authorization service on a relational database. The grantee holds a real grant
///     on the owner's assets and the administrator has the role, so both could read them through the
///     API; only the tools' own scoping keeps them out. All data is synthetic.
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public sealed class AssetAiToolsTests : IDisposable
{
    private const string SETTING = "Ai:Tools:Assets:Enabled";
    private const string LIST = "assets_list";
    private const string SUMMARY = "assets_summary";

    private static readonly string[] COLUMNS_NO_TOOL_READS =
    [
        "Name", "Description", "Location", "InstitutionName", "MetadataJson", "ProtectedValueSuffixes",
        "AccountNumber", "DisposalNotes", "ProtectedValues",
    ];

    private static readonly Guid Owner = Guid.Parse("aaaa0000-0000-0000-0000-000000000021");
    private static readonly Guid Other = Guid.Parse("aaaa0000-0000-0000-0000-000000000022");
    private static readonly Guid Grantee = Guid.Parse("aaaa0000-0000-0000-0000-000000000023");
    private static readonly Guid Administrator = Guid.Parse("aaaa0000-0000-0000-0000-000000000024");

    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly List<(Guid Requester, Guid Owner)> accessChecks = [];
    private readonly CapturedLogs logs = new();
    private readonly CommandRecorder commands = new();

    public AssetAiToolsTests()
    {
        connection.Open();

        using var db = NewContext();
        db.Database.EnsureCreated();
        foreach (var (id, index) in new[] { Owner, Other, Grantee, Administrator }.Select((id, index) => (id, index)))
        {
            db.Set<UserProfileEntity>().Add(new UserProfileEntity
            {
                Id = id, Email = $"user{index}@example.test", DisplayName = $"Test User {index}",
                Role = id == Administrator ? UserRole.Administrator : UserRole.Client
            });
        }

        db.DataAccessGrants.Add(new DataAccessGrant
        {
            Id = Guid.NewGuid(), GrantorUserId = Owner, GranteeUserId = Grantee, GranteeEmail = "user2@example.test",
            AccessType = AccessType.Full, Categories = [DataCategories.Assets], Status = GrantStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        db.SaveChanges();
    }

    public void Dispose() => connection.Dispose();

    public static TheoryData<Guid> Callers => new() { Owner, Other, Grantee, Administrator };

    // ------------------------------------------------------------------
    // The setting
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("false")]
    [InlineData("1")]
    [InlineData("yes")]
    public void Without_the_setting_no_asset_tool_is_registered(string? value)
    {
        using var services = BuildServices(value);

        services.GetServices<AiToolDescriptor>().Should().BeEmpty();
        services.GetRequiredService<IAiToolRegistry>().IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void A_section_in_place_of_the_setting_leaves_the_tools_off()
    {
        using var services = BuildServices("true", new() { [$"{SETTING}:Nested"] = "true" });

        services.GetServices<AiToolDescriptor>().Should().BeEmpty();
    }

    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    public void With_the_setting_exactly_the_two_read_tools_are_registered(string value)
    {
        using var services = BuildServices(value);

        services.GetServices<AiToolDescriptor>()
            .Select(d => (d.Name, d.Scope, d.Kind, d.EntityScope))
            .Should().BeEquivalentTo(new[] { LIST, SUMMARY }.Select(name =>
                (name, AiToolScopes.Assets, AiToolKind.Read, EntityScopeRequirement.CallerOwned)));
        services.GetRequiredService<IAiToolRegistry>().Count.Should().Be(2);
    }

    // ------------------------------------------------------------------
    // Own records only
    // ------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task Every_caller_sees_only_their_own_assets(Guid caller)
    {
        var seeded = new[] { Owner, Other, Grantee, Administrator }
            .ToDictionary(user => user, user => Seed(user, value: user == caller ? 10 : 1000));
        using var services = BuildServices("true");

        var list = await InvokeAsync(services, caller, LIST);
        var summary = await InvokeAsync(services, caller, SUMMARY);

        list.GetProperty("total").GetInt32().Should().Be(1);
        References(list).Should().Equal(seeded[caller].ToString());
        summary.GetProperty("count").GetInt32().Should().Be(1);
        summary.GetProperty("totalValue").GetDecimal().Should().Be(10);

        accessChecks.Should().NotBeEmpty().And.OnlyContain(check => check.Requester == caller && check.Owner == caller);
    }

    public static TheoryData<string, Guid> ToolsForPeopleWithAccess
    {
        get
        {
            var data = new TheoryData<string, Guid>();
            foreach (var tool in new[] { LIST, SUMMARY })
            {
                data.Add(tool, Grantee);
                data.Add(tool, Administrator);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(ToolsForPeopleWithAccess))]
    public async Task A_grant_or_the_administrator_role_adds_nothing(string tool, Guid caller)
    {
        var theirs = Seed(Owner, value: 1000);
        var mine = Seed(caller, value: 10);
        using var services = BuildServices("true");

        // The access is real: the asset service itself lets this caller read the owner's asset.
        using (var scope = services.CreateScope())
        {
            var readable = await scope.ServiceProvider.GetRequiredService<IAssetService>().GetAssetByIdAsync(caller, theirs);
            readable.Should().NotBeNull();
        }

        accessChecks.Clear();
        var result = await InvokeAsync(services, caller, tool);

        if (tool == LIST)
        {
            References(result).Should().Equal(mine.ToString());
        }
        else
        {
            result.GetProperty("totalValue").GetDecimal().Should().Be(10);
        }

        accessChecks.Should().OnlyContain(check => check.Requester == caller && check.Owner == caller);
    }

    // ------------------------------------------------------------------
    // What the model may see
    // ------------------------------------------------------------------

    /// <summary>
    ///     Adding, renaming or retyping a property of anything a tool returns must be a deliberate
    ///     change to this list, because every one of these values reaches the model provider.
    /// </summary>
    [Fact]
    public void The_projection_has_exactly_these_fields()
    {
        var expected = new Dictionary<string, string[]>
        {
            ["AssetAiList"] = ["Int32 Total", "Int32 Page", "Int32 PageCount", "IReadOnlyList`1 Assets"],
            ["AssetAiListItem"] =
            [
                "String Reference", "String Type", "Decimal Value", "String PurchaseDate",
                "String LastValuationDate", "String CreatedDate", "String UpdatedDate"
            ],
            ["AssetAiSummary"] = ["Int32 Count", "Decimal TotalValue", "IReadOnlyList`1 Types"],
            ["AssetAiTypeTotal"] = ["String Type", "Int32 Count", "Decimal Value"],
        };

        var actual = typeof(AssetAiList).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(AssetAiList).Namespace && t.Name.StartsWith("AssetAi", StringComparison.Ordinal)
                        && !t.IsAbstract)
            .ToDictionary(
                t => t.Name,
                t => t.GetProperties().Select(p => $"{p.PropertyType.Name} {p.Name}").ToArray());

        actual.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task Results_carry_no_name_text_or_identifier_and_nothing_reaches_logs_or_spans()
    {
        Seed(Owner, value: 987654.32m, sensitiveText: "Sentinel");
        using var services = BuildServices("true");
        var spans = new System.Collections.Concurrent.ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        var list = await InvokeAsync(services, Owner, LIST, ("assetType", "Vehicle"));
        var results = new[] { list, await InvokeAsync(services, Owner, SUMMARY) };

        results.Should().OnlyContain(r => !r.GetRawText().Contains("Sentinel"));
        var item = list.GetProperty("assets")[0];
        item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "reference", "type", "value", "purchaseDate", "lastValuationDate", "createdDate", "updatedDate");
        item.GetProperty("value").GetDecimal().Should().Be(987654.32m);
        item.GetProperty("purchaseDate").GetString().Should().Be("2024-03-05");
        item.GetProperty("lastValuationDate").GetString().Should().Be("2025-04-06");
        item.GetProperty("createdDate").GetString().Should().MatchRegex(@"^\d{4}-\d{2}-\d{2}$");

        var emitted = logs.Messages.Concat(spans.SelectMany(span => span.TagObjects
            .Concat(span.Events.SelectMany(e => e.Tags))
            .Select(tag => $"{tag.Key}={tag.Value}"))).ToList();
        emitted.Should().NotBeEmpty();
        emitted.Should().NotContain(text => text.Contains("Sentinel") || text.Contains("987654"));
    }

    // "scope" is also part of a tag name the spans do use (tool.scope), so keys are compared whole.
    [Fact]
    public async Task An_undeclared_argument_named_scope_leaves_neither_name_nor_value_on_a_span()
    {
        using var services = BuildServices("true");
        var spans = new System.Collections.Concurrent.ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            // AuthenticationMiddlewareTests run with a bare context that a listener would make fail.
            ShouldListenTo = source => source.Name != AuthTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        var act = () => InvokeAsync(services, Owner, LIST, ("scope", "zzqx-undeclared"));

        await act.Should().ThrowAsync<AiSafetyInvariantViolationException>();
        var tags = spans.SelectMany(span => span.TagObjects.Concat(span.Events.SelectMany(e => e.Tags))).ToList();
        tags.Should().Contain(tag => tag.Key == "tool.arguments.undeclared_count" && Equals(tag.Value, 1));
        tags.Should().NotContain(tag => tag.Key == "scope" || $"{tag.Value}" == "scope");
        spans.Select(span => $"{span.DisplayName} {span.StatusDescription}")
            .Concat(tags.Select(tag => $"{tag.Key}={tag.Value}"))
            .Concat(logs.Messages)
            .Should().NotContain(text => text.Contains("zzqx"));
    }

    // ------------------------------------------------------------------
    // Bounds and hostile arguments
    // ------------------------------------------------------------------

    [Fact]
    public async Task The_list_is_paged_and_its_size_is_bounded()
    {
        for (var i = 1; i <= 60; i++)
        {
            Seed(Owner, value: i);
        }

        using var services = BuildServices("true");

        var first = await InvokeAsync(services, Owner, LIST);
        var third = await InvokeAsync(services, Owner, LIST, ("page", 3));

        first.GetProperty("total").GetInt32().Should().Be(60);
        first.GetProperty("pageCount").GetInt32().Should().Be(3);
        first.GetProperty("assets").GetArrayLength().Should().Be(25);
        first.GetRawText().Length.Should().BeLessThan(8000);
        first.GetProperty("assets")[0].GetProperty("value").GetDecimal().Should().Be(60, "largest value first");
        third.GetProperty("assets").GetArrayLength().Should().Be(10);
        foreach (var page in new[] { 4, int.MaxValue })
        {
            (await InvokeAsync(services, Owner, LIST, ("page", page)))
                .GetProperty("assets").GetArrayLength().Should().Be(0);
        }

        foreach (var page in new[] { 0, -5, int.MinValue })
        {
            (await InvokeAsync(services, Owner, LIST, ("page", page))).GetProperty("page").GetInt32().Should().Be(1);
        }
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("ownerId")]
    [InlineData("Owner-Id")]
    [InlineData("userId")]
    [InlineData("entity_id")]
    [InlineData("householdId")]
    public async Task Naming_an_owner_is_rejected_by_every_tool(string argument)
    {
        using var services = BuildServices("true");

        foreach (var tool in new[] { LIST, SUMMARY })
        {
            var call = () => InvokeAsync(services, Owner, tool, (argument, Other.ToString()));

            (await call.Should().ThrowAsync<AiSafetyInvariantViolationException>())
                .Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
        }
    }

    // Neither an identity name nor any other argument a tool does not declare gets as far as the tool.
    [Theory]
    [InlineData("ownerUserId")]
    [InlineData("Owner-User-Id")]
    [InlineData("requestingUserId")]
    [InlineData("tenantId")]
    [InlineData("reference")]
    [InlineData("assetId")]
    [InlineData("anything")]
    public async Task An_argument_no_tool_declares_is_refused(string argument)
    {
        using var services = BuildServices("true");

        foreach (var tool in new[] { LIST, SUMMARY })
        {
            var call = () => InvokeAsync(services, Owner, tool, (argument, Other.ToString()));

            (await call.Should().ThrowAsync<AiSafetyInvariantViolationException>(tool))
                .Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
        }
    }

    [Theory]
    [InlineData("assetType", "Spaceship")]
    [InlineData("assetType", "99")]
    [InlineData("assetType", "")]
    [InlineData("assetType", " ")]
    [InlineData("assetType", "Vehicle,RealEstate")]
    [InlineData("page", "two")]
    public async Task A_value_that_is_not_understood_fails_instead_of_being_ignored(string argument, string value)
    {
        Seed(Owner, value: 5);
        using var services = BuildServices("true");

        var call = () => InvokeAsync(services, Owner, LIST, (argument, value));

        var message = (await call.Should().ThrowAsync<Exception>()).Which.Message;
        if (!string.IsNullOrWhiteSpace(value))
        {
            message.Should().NotContain(value);
        }
    }

    [Fact]
    public async Task A_call_without_a_caller_fails()
    {
        using var services = BuildServices("true");
        var tool = Tool(services, LIST);

        var call = async () => await tool.InvokeAsync(new AIFunctionArguments { Services = services.CreateScope().ServiceProvider });

        await call.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void No_tool_takes_an_owner_or_a_record_argument()
    {
        using var services = BuildServices("true");

        var parameters = services.GetRequiredService<IAiToolRegistry>().GetByScope(AiToolScopes.Assets)
            .ToDictionary(
                tool => tool.Name,
                tool => tool.JsonSchema.TryGetProperty("properties", out var properties)
                    ? properties.EnumerateObject().Select(p => p.Name).ToArray()
                    : []);

        parameters[LIST].Should().Equal("assetType", "page");
        parameters[SUMMARY].Should().BeEmpty();
    }

    [Fact]
    public void The_descriptions_send_the_model_to_the_summary_for_totals()
    {
        using var services = BuildServices("true");

        var descriptions = services.GetRequiredService<IAiToolRegistry>().GetByScope(AiToolScopes.Assets)
            .ToDictionary(tool => tool.Name, tool => tool.Description);

        descriptions[LIST].Should().Contain($"For totals use {SUMMARY}; never add up pages.");
        descriptions[SUMMARY].Should().Contain("Use this for totals; never add up the pages of assets_list.");
    }

    [Fact]
    public void Every_tool_has_a_closed_typed_schema_without_identity_names()
    {
        string[] identityWords = ["owner", "user", "entity", "household", "oid", "objectid", "subject", "clientid"];
        using var services = BuildServices("true");

        foreach (var tool in services.GetRequiredService<IAiToolRegistry>().GetByScope(AiToolScopes.Assets))
        {
            var schema = tool.JsonSchema;
            schema.GetProperty("type").GetString().Should().Be("object", tool.Name);
            schema.GetProperty("additionalProperties").ValueKind.Should().Be(JsonValueKind.False, tool.Name);
            if (!schema.TryGetProperty("properties", out var properties))
            {
                continue;
            }

            foreach (var parameter in properties.EnumerateObject())
            {
                // Scalars only: an object, array or untyped value could carry anything.
                var type = parameter.Value.GetProperty("type");
                var types = type.ValueKind == JsonValueKind.Array
                    ? type.EnumerateArray().Select(t => t.GetString()).ToArray()
                    : [type.GetString()];
                types.Should().BeSubsetOf(["string", "integer", "null"], $"{tool.Name}.{parameter.Name}");
                identityWords.Should().NotContain(
                    word => parameter.Name.Contains(word, StringComparison.OrdinalIgnoreCase), tool.Name);
            }
        }
    }

    [Fact]
    public async Task Disposed_assets_are_left_out_of_the_list_and_totals()
    {
        Seed(Owner, value: 5);
        Seed(Owner, value: 100, disposed: true);
        using var services = BuildServices("true");

        (await InvokeAsync(services, Owner, LIST)).GetProperty("total").GetInt32().Should().Be(1);
        (await InvokeAsync(services, Owner, SUMMARY)).GetProperty("totalValue").GetDecimal().Should().Be(5);
    }

    [Fact]
    public async Task The_summary_is_added_up_by_the_database_under_the_callers_token()
    {
        Seed(Owner, value: 5);
        Seed(Owner, value: 7);
        using var services = BuildServices("true");
        using var cancellation = new CancellationTokenSource();
        commands.Executed.Clear();

        var summary = await InvokeAsync(services, cancellation.Token, Owner, SUMMARY);

        summary.GetProperty("totalValue").GetDecimal().Should().Be(12);
        var (sql, token) = commands.Executed.Should().ContainSingle().Subject;
        sql.Should().Contain("GROUP BY").And.NotContainAny(COLUMNS_NO_TOOL_READS);
        token.Should().Be(cancellation.Token);
    }

    // More digits than a double holds.
    [Fact]
    public async Task The_summary_keeps_every_cent_of_a_large_value()
    {
        Seed(Owner, value: 1234567890123456.78m);
        using var services = BuildServices("true");

        var summary = await InvokeAsync(services, Owner, SUMMARY);

        summary.GetProperty("totalValue").GetDecimal().Should().Be(1234567890123456.78m);
        summary.GetProperty("types")[0].GetProperty("value").GetDecimal().Should().Be(1234567890123456.78m);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(25, 2)]
    [InlineData(3, int.MaxValue)]
    public async Task A_page_after_the_last_asset_is_empty_without_a_second_query(int assets, int page)
    {
        for (var i = 1; i <= assets; i++)
        {
            Seed(Owner, value: i);
        }

        using var services = BuildServices("true");
        commands.Executed.Clear();

        var list = await InvokeAsync(services, Owner, LIST, ("page", page));

        list.GetProperty("total").GetInt32().Should().Be(assets);
        list.GetProperty("assets").GetArrayLength().Should().Be(0);
        commands.Executed.Should().ContainSingle().Which.Sql.Should().Contain("COUNT(*)");
    }

    [Fact]
    public async Task The_list_reads_one_page_of_only_what_it_returns_under_the_callers_token()
    {
        for (var i = 1; i <= 30; i++)
        {
            Seed(Owner, value: i);
        }

        using var services = BuildServices("true");
        using var cancellation = new CancellationTokenSource();
        commands.Executed.Clear();

        var second = await InvokeAsync(services, cancellation.Token, Owner, LIST, ("page", 2));

        second.GetProperty("total").GetInt32().Should().Be(30);
        second.GetProperty("assets").GetArrayLength().Should().Be(5);
        commands.Executed.Should().HaveCount(2).And.OnlyContain(command => command.Token == cancellation.Token);
        commands.Executed.Should().OnlyContain(command => !COLUMNS_NO_TOOL_READS.Any(command.Sql.Contains));
        commands.Executed[0].Sql.Should().Contain("COUNT(*)");
        commands.Executed[1].Sql.Should()
            .Contain("ORDER BY \"a\".\"CurrentValue\"").And.Contain("LIMIT").And.Contain("OFFSET");
    }

    [Fact]
    public async Task Assets_of_the_same_value_are_listed_by_reference_not_by_name()
    {
        var references = new[] { "Zulu", "Mike", "Alpha", "Yankee", "Bravo" }
            .Select(name => Seed(Owner, value: 5, sensitiveText: name).ToString())
            .ToList();
        using var services = BuildServices("true");

        var list = await InvokeAsync(services, Owner, LIST);

        References(list).Should().Equal(references.Order(StringComparer.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_Ask_services_offer_the_provider_no_tools_also_with_the_asset_tools_on(bool multimodal)
    {
        var provider = new OptionsRecordingClient();
        using var services = BuildServices(
            "true",
            new Dictionary<string, string?>
            {
                ["Ai:Providers:Ollama:VisionModel"] = "test-model",
                ["Ai:Safety:Multimodal:AllowAttachments"] = "true",
            },
            collection =>
            {
                collection.RemoveAll<IChatClientProvider>();
                collection.AddSingleton<IChatClientProvider>(
                    new FakeChatClientProvider(AiProviderId.Ollama, _ => provider));
            });
        services.GetRequiredService<IAiToolRegistry>().GetAll().Should().NotBeEmpty();
        using var scope = services.CreateScope();

        if (multimodal)
        {
            var attachment = new AiMultimodalAttachment("receipt.png", "image/png", new byte[] { 1, 2, 3 });
            await scope.ServiceProvider.GetRequiredService<IAiMultimodalAskService>().AskAsync(
                new AiMultimodalAskRequest { Question = "What do I own?", Attachments = [attachment] },
                CancellationToken.None);
        }
        else
        {
            await scope.ServiceProvider.GetRequiredService<IAiAskService>()
                .AskAsync(new AiAskRequest { Question = "What do I own?" }, CancellationToken.None);
        }

        provider.Offered.Should().ContainSingle().Which.Should().BeNullOrEmpty();
    }

    // ------------------------------------------------------------------
    // Fixtures
    // ------------------------------------------------------------------

    private static IEnumerable<string> References(JsonElement list) =>
        list.GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("reference").GetString()!);

    private Guid Seed(Guid user, decimal value, string sensitiveText = "Sample", bool disposed = false)
    {
        using var db = NewContext();
        var asset = new Asset
        {
            Id = Guid.NewGuid(),
            UserId = user,
            Name = $"{sensitiveText} name",
            Type = AssetType.Vehicle,
            CurrentValue = value,
            Description = $"{sensitiveText} description",
            Location = $"{sensitiveText} location",
            InstitutionName = $"{sensitiveText} institution",
            MetadataJson = $$"""{"type":"Vehicle","make":"{{sensitiveText}}","model":"{{sensitiveText}}","year":2020,"licensePlate":"{{sensitiveText}}"}""",
            ProtectedValueSuffixes = $$"""{"vin":"{{sensitiveText}}"}""",
            PurchaseDate = new DateTimeOffset(2024, 3, 5, 12, 0, 0, TimeSpan.Zero),
            LastValuationDate = new DateTimeOffset(2025, 4, 6, 0, 0, 0, TimeSpan.Zero),
            UpdatedAt = DateTimeOffset.UtcNow,
            IsDisposed = disposed,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Assets.Add(asset);
        db.SaveChanges();
        return asset.Id;
    }

    private static AIFunction Tool(ServiceProvider services, string name) =>
        services.GetRequiredService<IAiToolRegistry>().GetByScope(AiToolScopes.Assets).Single(t => t.Name == name);

    private static Task<JsonElement> InvokeAsync(
        ServiceProvider services, Guid caller, string tool, params (string Key, object? Value)[] values) =>
        InvokeAsync(services, CancellationToken.None, caller, tool, values);

    private static async Task<JsonElement> InvokeAsync(
        ServiceProvider services, CancellationToken cancellationToken, Guid caller, string tool,
        params (string Key, object? Value)[] values)
    {
        using var scope = services.CreateScope();
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtClaimNames.Oid, caller.ToString())], "Test"));
        var accessor = services.GetRequiredService<IAiRequestContextAccessor>();
        accessor.Current = new AiRequestContext(
            principal, CallerSubjectHasher.Hash(caller.ToString()), RequestActivity: null, scope.ServiceProvider);
        var arguments = new AIFunctionArguments { Services = scope.ServiceProvider };
        foreach (var (key, value) in values)
        {
            arguments[key] = value;
        }

        var result = await Tool(services, tool).InvokeAsync(arguments, cancellationToken);
        return (JsonElement)result!;
    }

    private ServiceProvider BuildServices(
        string? enabled, Dictionary<string, string?>? more = null, Action<IServiceCollection>? replace = null)
    {
        var settings = new Dictionary<string, string?>(more ?? [])
        {
            ["Ai:DefaultProvider"] = nameof(AiProviderId.Ollama),
            ["Ai:Providers:Ollama:Model"] = "test-model",
            ["Ai:ProviderCapabilities:Ollama:0:Model"] = "test-model",
            ["Ai:ProviderCapabilities:Ollama:0:StructuredOutputMode"] =
                nameof(AiStructuredOutputMode.JsonModeWithValidationRetry),
            ["Ai:Safety:Confirm:Storage:Type"] = "InMemory",
        };
        if (enabled is not null)
        {
            settings[SETTING] = enabled;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        services.AddSingleton<IHostEnvironment>(new DevelopmentHostEnvironment());
        services.AddApplicationServices(configuration);
        services.AddScoped<ApplicationDbContext>(_ => NewContext());
        services.AddScoped<IAuthorizationService>(provider => new RecordingAuthorization(
            new AuthorizationService(
                provider.GetRequiredService<ApplicationDbContext>(),
                provider.GetRequiredService<ILogger<AuthorizationService>>()),
            accessChecks));
        replace?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private ApplicationDbContext NewContext() => new GrantQueryContext(
        new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).AddInterceptors(commands).Options);

    /// <summary>A provider that answers with no numbers and records the tools each call offers it.</summary>
    private sealed class OptionsRecordingClient : IChatClient
    {
        public List<IList<AITool>?> Offered { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Offered.Add(options?.Tools);
            return Task.FromResult(new ChatResponse(new ChatMessage(
                ChatRole.Assistant, """{"answer":"Nothing to cite.","question":"What do I own?","citations":[]}""")));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    /// <summary>The queries sent to the database, each with the token it was sent under.</summary>
    private sealed class CommandRecorder : DbCommandInterceptor
    {
        public List<(string Sql, CancellationToken Token)> Executed { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Executed.Add((command.CommandText, cancellationToken));
            return ValueTask.FromResult(result);
        }
    }

    private sealed class GrantQueryContext(DbContextOptions<ApplicationDbContext> options)
        : SqliteApplicationDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            // SQLite cannot compare DateTimeOffset, which the grant query does.
            var dates = modelBuilder.Model.GetEntityTypes()
                .SelectMany(entity => entity.GetDeclaredProperties())
                .Where(property => property.ClrType == typeof(DateTimeOffset) || property.ClrType == typeof(DateTimeOffset?));
            foreach (var property in dates)
            {
                property.SetValueConverter(new DateTimeOffsetToBinaryConverter());
            }
        }
    }

    private sealed class RecordingAuthorization(IAuthorizationService inner, List<(Guid, Guid)> checks)
        : IAuthorizationService
    {
        public Task<AccessDecision> CheckAccessAsync(
            Guid requestingUserId, Guid resourceOwnerId, string category, AccessType requiredLevel)
        {
            checks.Add((requestingUserId, resourceOwnerId));
            return inner.CheckAccessAsync(requestingUserId, resourceOwnerId, category, requiredLevel);
        }
    }

    private sealed class CapturedLogs : ILoggerProvider, ILogger
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Messages)
            {
                Messages.Add($"{formatter(state, exception)} {exception}");
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class DevelopmentHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "RajFinancial.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
