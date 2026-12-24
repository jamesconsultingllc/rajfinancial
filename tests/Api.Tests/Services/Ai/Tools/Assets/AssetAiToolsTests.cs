using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Api.Services.Ai.Tools.Assets;
using RajFinancial.Api.Services.Auth;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Shared.Entities.Access;
using RajFinancial.Shared.Entities.Assets;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;

namespace RajFinancial.Api.Tests.Services.Ai.Tools.Assets;

/// <summary>
///     The read-only asset tools through the production wiring: registry, safety wrapper and asset
///     service on a relational database. The authorization service grants everything, so only the
///     tools' own scoping keeps another user's records out. All data is synthetic.
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public sealed class AssetAiToolsTests : IDisposable
{
    private const string SETTING = "Ai:Tools:Assets:Enabled";
    private const string LIST = "assets.list";
    private const string GET = "assets.get";
    private const string SUMMARY = "assets.summary";

    private static readonly Guid Owner = Guid.Parse("aaaa0000-0000-0000-0000-000000000021");
    private static readonly Guid Other = Guid.Parse("aaaa0000-0000-0000-0000-000000000022");
    private static readonly Guid Grantee = Guid.Parse("aaaa0000-0000-0000-0000-000000000023");
    private static readonly Guid Administrator = Guid.Parse("aaaa0000-0000-0000-0000-000000000024");

    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly Mock<IAuthorizationService> authorization = new();
    private readonly CapturedLogs logs = new();

    public AssetAiToolsTests()
    {
        connection.Open();
        authorization
            .Setup(a => a.CheckAccessAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<AccessType>()))
            .ReturnsAsync(AccessDecision.Grant(AccessDecisionReason.Administrator, AccessType.Full));

        using var db = NewContext();
        db.Database.EnsureCreated();
        foreach (var (id, index) in new[] { Owner, Other, Grantee, Administrator }.Select((id, index) => (id, index)))
        {
            db.Set<UserProfileEntity>().Add(new UserProfileEntity
            {
                Id = id, Email = $"user{index}@example.test", DisplayName = $"Test User {index}"
            });
        }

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
        services.CreateScope().ServiceProvider.GetService<IAssetTotalsProvider>().Should().BeNull();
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
    public void With_the_setting_exactly_the_three_read_tools_are_registered(string value)
    {
        using var services = BuildServices(value);

        services.GetServices<AiToolDescriptor>()
            .Select(d => (d.Name, d.Scope, d.Kind, d.EntityScope))
            .Should().BeEquivalentTo(new[] { LIST, GET, SUMMARY }.Select(name =>
                (name, AiToolScopes.Assets, AiToolKind.Read, EntityScopeRequirement.CallerOwned)));
        services.GetRequiredService<IAiToolRegistry>().Count.Should().Be(3);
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
        var own = await InvokeAsync(services, caller, GET, ("reference", seeded[caller].ToString()));

        list.GetProperty("total").GetInt32().Should().Be(1);
        References(list).Should().Equal(seeded[caller].ToString());
        summary.GetProperty("count").GetInt32().Should().Be(1);
        summary.GetProperty("totalValue").GetDecimal().Should().Be(10);
        own.GetProperty("found").GetBoolean().Should().BeTrue();

        var missing = await InvokeAsync(services, caller, GET, ("reference", Guid.NewGuid().ToString()));
        missing.GetProperty("found").GetBoolean().Should().BeFalse();
        foreach (var id in seeded.Where(pair => pair.Key != caller).Select(pair => pair.Value))
        {
            var theirs = await InvokeAsync(services, caller, GET, ("reference", id.ToString()));
            theirs.GetRawText().Should().Be(missing.GetRawText(), "another user's asset looks like a missing one");
        }

        authorization.Invocations.Should().OnlyContain(call =>
            (Guid)call.Arguments[0] == caller && (Guid)call.Arguments[1] == caller);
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
                ["String Reference", "String Type", "Decimal Value", "String PurchaseDate", "String UpdatedDate"],
            ["AssetAiLookup"] = ["Boolean Found", "AssetAiDetail Asset"],
            ["AssetAiDetail"] =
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
        var id = Seed(Owner, value: 987654.32m, sensitiveText: "Sentinel");
        using var services = BuildServices("true");
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(listener);

        var detail = await InvokeAsync(services, Owner, GET, ("reference", id.ToString()));
        var results = new[]
        {
            detail,
            await InvokeAsync(services, Owner, LIST, ("assetType", "Vehicle")),
            await InvokeAsync(services, Owner, SUMMARY),
            await InvokeAsync(services, Owner, GET, ("reference", "Sentinel reference")),
        };

        results.Should().OnlyContain(r => !r.GetRawText().Contains("Sentinel"));
        detail.GetProperty("asset").EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "reference", "type", "value", "purchaseDate", "lastValuationDate", "createdDate", "updatedDate");
        detail.GetProperty("asset").GetProperty("value").GetDecimal().Should().Be(987654.32m);
        detail.GetProperty("asset").GetProperty("purchaseDate").GetString().Should().Be("2024-03-05");

        var emitted = logs.Messages.Concat(spans.SelectMany(span => span.TagObjects
            .Concat(span.Events.SelectMany(e => e.Tags))
            .Select(tag => $"{tag.Key}={tag.Value}"))).ToList();
        emitted.Should().NotBeEmpty();
        emitted.Should().NotContain(text => text.Contains("Sentinel") || text.Contains("987654"));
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
        first.GetRawText().Length.Should().BeLessThan(6000);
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
        var theirs = Seed(Other, value: 5);
        using var services = BuildServices("true");

        foreach (var tool in new[] { LIST, GET, SUMMARY })
        {
            var call = () => InvokeAsync(services, Owner, tool,
                (argument, Other.ToString()), ("reference", theirs.ToString()));

            (await call.Should().ThrowAsync<AiSafetyInvariantViolationException>())
                .Which.ErrorCode.Should().Be(AiSafetyErrorCodes.EntityScopeViolation);
        }
    }

    // The safety layer rejects the names above. A name it does not know is simply not a parameter.
    [Theory]
    [InlineData("ownerUserId")]
    [InlineData("Owner-User-Id")]
    [InlineData("requestingUserId")]
    [InlineData("tenantId")]
    public async Task An_argument_no_tool_declares_cannot_change_whose_assets_are_read(string argument)
    {
        var mine = Seed(Owner, value: 5);
        var theirs = Seed(Other, value: 7);
        using var services = BuildServices("true");

        var list = await InvokeAsync(services, Owner, LIST, (argument, Other.ToString()));
        var get = await InvokeAsync(services, Owner, GET, (argument, Other.ToString()), ("reference", theirs.ToString()));
        var summary = await InvokeAsync(services, Owner, SUMMARY, (argument, Other.ToString()));

        References(list).Should().Equal(mine.ToString());
        get.GetProperty("found").GetBoolean().Should().BeFalse();
        summary.GetProperty("totalValue").GetDecimal().Should().Be(5);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-reference")]
    [InlineData("' OR 1=1 --")]
    [InlineData("../../assets")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task An_unreadable_reference_is_a_missing_asset(string reference)
    {
        Seed(Owner, value: 5);
        using var services = BuildServices("true");

        var result = await InvokeAsync(services, Owner, GET, ("reference", reference));

        result.EnumerateObject().Select(p => $"{p.Name}={p.Value.GetRawText()}").Should().Equal("found=false");
    }

    [Theory]
    [InlineData("assetType", "Spaceship")]
    [InlineData("assetType", "99")]
    [InlineData("assetType", "Vehicle,RealEstate")]
    [InlineData("page", "two")]
    public async Task A_value_that_is_not_understood_fails_instead_of_being_ignored(string argument, string value)
    {
        Seed(Owner, value: 5);
        using var services = BuildServices("true");

        var call = () => InvokeAsync(services, Owner, LIST, (argument, value));

        (await call.Should().ThrowAsync<Exception>()).Which.Message.Should().NotContain(value);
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
    public void No_tool_takes_an_owner_argument()
    {
        using var services = BuildServices("true");

        var parameters = services.GetRequiredService<IAiToolRegistry>().GetByScope(AiToolScopes.Assets)
            .ToDictionary(
                tool => tool.Name,
                tool => tool.JsonSchema.TryGetProperty("properties", out var properties)
                    ? properties.EnumerateObject().Select(p => p.Name).ToArray()
                    : []);

        parameters[LIST].Should().Equal("assetType", "page");
        parameters[GET].Should().Equal("reference");
        parameters[SUMMARY].Should().BeEmpty();
    }

    [Fact]
    public async Task Disposed_assets_are_left_out_of_the_list_and_totals()
    {
        Seed(Owner, value: 5);
        var disposed = Seed(Owner, value: 100, disposed: true);
        using var services = BuildServices("true");

        (await InvokeAsync(services, Owner, LIST)).GetProperty("total").GetInt32().Should().Be(1);
        (await InvokeAsync(services, Owner, SUMMARY)).GetProperty("totalValue").GetDecimal().Should().Be(5);
        (await InvokeAsync(services, Owner, GET, ("reference", disposed.ToString())))
            .GetProperty("found").GetBoolean().Should().BeFalse();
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

    private static async Task<JsonElement> InvokeAsync(
        ServiceProvider services, Guid caller, string tool, params (string Key, object? Value)[] values)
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

        var result = await Tool(services, tool).InvokeAsync(arguments);
        return (JsonElement)result!;
    }

    private ServiceProvider BuildServices(string? enabled, Dictionary<string, string?>? more = null)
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
        services.AddScoped(_ => authorization.Object);
        return services.BuildServiceProvider();
    }

    private ApplicationDbContext NewContext() => new SqliteApplicationDbContext(
        new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);

    private sealed class SqliteApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : ApplicationDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(entity => entity.GetDeclaredProperties()))
                property.SetColumnType(null);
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
