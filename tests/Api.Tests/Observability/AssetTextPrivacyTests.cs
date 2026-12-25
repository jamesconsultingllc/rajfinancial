using RajFinancial.Api.Services.Versioning;
using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using MemoryPack;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;
using RajFinancial.Api.Data.Interceptors;
using RajFinancial.Api.Functions.Assets;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Api.Services.AssetService.Sensitive;
using RajFinancial.Api.Services.Authorization;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Api.Tests.Middleware;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;
using AssetServiceImpl = RajFinancial.Api.Services.AssetService.AssetService;

namespace RajFinancial.Api.Tests.Observability;

/// <summary>
///     Sends a whole asset life, with refused requests, through the request pipeline and checks that no
///     text a person typed reaches a log, a span or a metric. Every text carries <see cref="MARKER"/>.
/// </summary>
[Collection(nameof(AssetTextPrivacyTests))]
public sealed class AssetTextPrivacyTests : IDisposable
{
    private const string MARKER = "qzmk7f3a9c";
    private const string NAME = $"{MARKER}-name";
    private const string JSON = SerializationFactory.JsonContentType;

    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly Guid StrangerId = Guid.NewGuid();

    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly ConcurrentQueue<string> logs = new();
    private readonly ConcurrentQueue<Activity> spans = new();
    private readonly ConcurrentQueue<string> measurements = new();
    private readonly ILoggerFactory loggers;
    private readonly ActivityListener activityListener;
    private readonly MeterListener meterListener = new();
    private readonly ServiceProvider validators;
    private readonly SerializationFactory serialization;

    public AssetTextPrivacyTests()
    {
        loggers = LoggerFactory.Create(builder => builder
            .SetMinimumLevel(LogLevel.Trace)
            .AddProvider(new CapturingProvider(logs)));
        activityListener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue
        };
        ActivitySource.AddActivityListener(activityListener);
        meterListener.InstrumentPublished = (instrument, listener) => listener.EnableMeasurementEvents(instrument);
        meterListener.SetMeasurementEventCallback<long>((_, _, tags, _) => Record(tags));
        meterListener.SetMeasurementEventCallback<double>((_, _, tags, _) => Record(tags));
        meterListener.Start();

        validators = new ServiceCollection().AddApplicationValidators().BuildServiceProvider();
        serialization = new SerializationFactory(
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
            TestHost.Named(Environments.Development),
            loggers.CreateLogger<SerializationFactory>());

        connection.Open();
        using var db = NewContext(logged: false);
        db.Database.EnsureCreated();
        db.Set<UserProfileEntity>().Add(new UserProfileEntity { Id = OwnerId, Email = "owner@example.test", DisplayName = "Test Owner" });
        db.SaveChanges();
    }

    public void Dispose()
    {
        meterListener.Dispose();
        activityListener.Dispose();
        validators.Dispose();
        loggers.Dispose();
        connection.Dispose();
    }

    [Fact]
    public async Task No_typed_text_reaches_logs_spans_or_metrics()
    {
        var assetId = await LiveAnAssetAsync();

        var logged = string.Join('\n', logs);
        var traced = string.Join('\n', spans.SelectMany(Describe));

        // Without these the checks below would pass on an empty capture.
        logged.Should().Contain(assetId.ToString()).And.Contain("Executed DbCommand").And.Contain("could not be read");
        traced.Should().Contain(assetId.ToString()).And.Contain("Assets.Create");

        logs.Where(HasMarker).Should().BeEmpty();
        spans.SelectMany(Describe).Where(HasMarker).Should().BeEmpty();
        measurements.Where(HasMarker).Should().BeEmpty();
    }

    private async Task<Guid> LiveAnAssetAsync()
    {
        var created = await CreateAsync(Body(NAME), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var version = created.GetProperty("version").GetString()!;
        var route = id.ToString();

        await CreateAsync(
            With($"\"metadata\":{{\"type\":\"Other\",\"category\":\"{MARKER}\",\"customFields\":[{{\"key\":\"{MARKER}-key\",\"value\":\"{MARKER}-value\"}}]}}"),
            HttpStatusCode.Created);
        await RefuseBodiesAsync(route, version);

        await SendAsync(HttpStatusCode.OK, OwnerId, (f, _, r, c) => f.GetAssets(r, c));
        await SendAsync(HttpStatusCode.OK, OwnerId, (f, _, r, c) => f.GetAssetSummary(r, c));
        await SendAsync(HttpStatusCode.OK, OwnerId, (f, _, r, c) => f.GetAssetById(r, c, route));
        foreach (var query in new[] { "sort", "cursor", "type", "disposed", "limit", "ownerUserId", MARKER })
        {
            await SendAsync(HttpStatusCode.BadRequest, OwnerId, (f, _, r, c) => f.GetAssets(r, c),
                query: new NameValueCollection { { query, MARKER } });
        }

        await SendAsync(HttpStatusCode.BadRequest, OwnerId, (f, _, r, c) => f.GetAssetById(r, c, MARKER));
        await SendAsync(HttpStatusCode.NotFound, StrangerId, (f, _, r, c) => f.GetAssetById(r, c, route));
        await SendAsync(HttpStatusCode.NotFound, StrangerId, (f, _, r, c) => f.UpdateAsset(r, c, route), Body(NAME), version);
        var depreciable = await CreateAsync(
            Body(NAME).Replace("\"currentValue\":1,",
                "\"currentValue\":1,\"purchasePrice\":1000,\"depreciationMethod\":\"StraightLine\",\"usefulLifeMonths\":12,"),
            HttpStatusCode.Created);
        await SendAsync(HttpStatusCode.OK, OwnerId,
            (f, _, r, c) => f.GetAssetDepreciation(r, c, depreciable.GetProperty("id").GetString()!));
        await SendAsync(HttpStatusCode.BadRequest, OwnerId, (f, _, r, c) => f.GetAssetDepreciation(r, c, MARKER));
        await SendAsync(HttpStatusCode.NotFound, StrangerId,
            (f, _, r, c) => f.GetAssetDepreciation(r, c, depreciable.GetProperty("id").GetString()!));
        // Refused: the vehicle has no depreciation method.
        await SendAsync(HttpStatusCode.UnprocessableEntity, OwnerId, (f, _, r, c) => f.GetAssetDepreciation(r, c, route));
        await SendAsync(HttpStatusCode.NotFound, StrangerId, (_, d, r, c) => d.DisposeAsset(r, c, route), Disposal(), version);
        await SendAsync(HttpStatusCode.PreconditionRequired, OwnerId, (f, _, r, c) => f.UpdateAsset(r, c, route), Body(NAME));
        await SendAsync(HttpStatusCode.BadRequest, OwnerId, (f, _, r, c) => f.UpdateAsset(r, c, route), Body(NAME), MARKER);

        var updated = await SendAsync(HttpStatusCode.OK, OwnerId, (f, _, r, c) => f.UpdateAsset(r, c, route), Body($"{NAME}-2"), version);
        await SendAsync(HttpStatusCode.PreconditionFailed, OwnerId, (f, _, r, c) => f.UpdateAsset(r, c, route), Body(NAME), version);
        version = updated.GetProperty("version").GetString()!;

        await SendAsync(HttpStatusCode.Conflict, OwnerId, (_, d, r, c) => d.RestoreAsset(r, c, route), version: version);
        await SendAsync(HttpStatusCode.BadRequest, OwnerId, (_, d, r, c) => d.DisposeAsset(r, c, route), Disposal(year: 2000), version);
        var disposed = await SendAsync(HttpStatusCode.OK, OwnerId, (_, d, r, c) => d.DisposeAsset(r, c, route), Disposal(), version);
        version = disposed.GetProperty("version").GetString()!;
        await SendAsync(HttpStatusCode.Conflict, OwnerId, (_, d, r, c) => d.DisposeAsset(r, c, route), Disposal(), version);
        var restored = await SendAsync(HttpStatusCode.OK, OwnerId, (_, d, r, c) => d.RestoreAsset(r, c, route), version: version);
        version = restored.GetProperty("version").GetString()!;

        await using (var db = NewContext(logged: false))
        {
            var asset = await db.Assets.SingleAsync(a => a.Id == id);
            asset.MetadataJson = $$"""{"type":"{{MARKER}}"}""";
            await db.SaveChangesAsync();
            version = RecordVersion.Format(asset.RowVersion);
        }

        await SendAsync(HttpStatusCode.OK, OwnerId, (f, _, r, c) => f.GetAssetById(r, c, route));
        await SendAsync(HttpStatusCode.NoContent, OwnerId, (f, _, r, c) => f.DeleteAsset(r, c, route), version: version);
        await SendAsync(HttpStatusCode.NotFound, OwnerId, (f, _, r, c) => f.GetAssetById(r, c, route));
        return id;
    }

    /// <summary>Bodies that break a rule or cannot be read, each carrying the marker.</summary>
    private async Task RefuseBodiesAsync(string route, string version)
    {
        var long_ = MARKER + new string('a', 2001);
        string[] bodies =
        [
            Body(long_),
            With($"\"description\":\"{long_}\""),
            With($"\"location\":\"{long_}\",\"institutionName\":\"{long_}\""),
            With($"\"accountNumber\":\"{MARKER}\""),
            With($"\"sensitive\":{{\"accountNumber\":{{\"op\":\"{MARKER}\"}}}}"),
            With($"\"sensitive\":{{\"vin\":{{\"op\":\"replace\",\"value\":\"{MARKER}\"}}}}"),
            With($"\"sensitive\":{{\"{MARKER}\":{{}}}}"),
            With($"\"metadata\":{{\"type\":\"{MARKER}\"}}"),
            With($"\"metadata\":{{\"type\":\"Vehicle\",\"make\":\"{MARKER}\",\"model\":\"m\",\"year\":\"{MARKER}\"}}"),
            With($"\"metadata\":{{\"type\":\"Other\",\"customFields\":[{{\"key\":\"SSN\",\"value\":\"{MARKER}\"}}]}}"),
            With($"\"{MARKER}\":t{MARKER}"),
            $"{{\"name\":\"{MARKER}\",\"type\":\"{MARKER}\",\"currentValue\":1}}",
            $"{{\"name\":\"{MARKER}\",\"type\":\"Other\",\"currentValue\":\"{MARKER}\"}}",
            $"{{\"name\":\"{MARKER}\"",
            MARKER
        ];

        foreach (var body in bodies)
        {
            await CreateAsync(body, HttpStatusCode.BadRequest);
            await SendAsync(HttpStatusCode.BadRequest, OwnerId, (f, _, r, c) => f.UpdateAsset(r, c, route), body, version);
        }

        await SendAsync(HttpStatusCode.BadRequest, OwnerId, (f, _, r, c) => f.CreateAsset(r, c),
            Encoding.UTF8.GetBytes(MARKER), SerializationFactory.MemoryPackContentType);
        await SendAsync(HttpStatusCode.BadRequest, OwnerId, (_, d, r, c) => d.DisposeAsset(r, c, route),
            $$"""{"disposalDate":"{{MARKER}}","disposalNotes":"{{MARKER}}"}""", version);
        await SendAsync(HttpStatusCode.BadRequest, OwnerId, (_, d, r, c) => d.DisposeAsset(r, c, route),
            $$"""{"disposalDate":"2026-02-01T00:00:00Z","disposalNotes":"{{long_}}"}""", version);
    }

    // A vehicle with a marker in every text a person can type.
    private static string Body(string name) =>
        $$$"""
        {"name":"{{{name}}}","type":"Vehicle","currentValue":1,"purchaseDate":"2026-01-10T00:00:00Z",
         "description":"{{{MARKER}}}-description","location":"{{{MARKER}}}-location","institutionName":"{{{MARKER}}}-institution",
         "sensitive":{"accountNumber":{"op":"replace","value":"{{{MARKER}}}-account"}},
         "metadata":{"type":"Vehicle","make":"{{{MARKER}}}-make","model":"{{{MARKER}}}-model","year":2024,"color":"{{{MARKER}}}-color","licensePlate":"{{{MARKER}}}-plate"}}
        """;

    private static string With(string members) => $$"""{"name":"{{NAME}}","type":"Other","currentValue":1,{{members}}}""";

    private static string Disposal(int year = 2026) =>
        $$"""{"disposalDate":"{{year}}-02-01T00:00:00Z","disposalPrice":1,"disposalNotes":"{{MARKER}}-notes"}""";

    private Task<JsonElement> CreateAsync(string body, HttpStatusCode expected) =>
        SendAsync(expected, OwnerId, (f, _, r, c) => f.CreateAsset(r, c), body);

    private Task<JsonElement> SendAsync(
        HttpStatusCode expected,
        Guid userId,
        Func<AssetFunctions, AssetDisposalFunctions, HttpRequestData, FunctionContext, Task<HttpResponseData>> invoke,
        string? body = null,
        string? version = null,
        NameValueCollection? query = null) =>
        SendAsync(expected, userId, invoke, body is null ? null : Encoding.UTF8.GetBytes(body), JSON, version, query);

    private async Task<JsonElement> SendAsync(
        HttpStatusCode expected,
        Guid userId,
        Func<AssetFunctions, AssetDisposalFunctions, HttpRequestData, FunctionContext, Task<HttpResponseData>> invoke,
        byte[]? body,
        string contentType,
        string? version = null,
        NameValueCollection? query = null)
    {
        await using var db = NewContext(logged: true);
        // SQLite cannot translate the date filter of the grant query.
        await using var grants = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(nameof(AssetTextPrivacyTests)).UseLoggerFactory(loggers).Options);
        var authorization = new AuthorizationService(grants, loggers.CreateLogger<AuthorizationService>());
        var functions = new AssetFunctions(
            new AssetServiceImpl(
                db, authorization, new AssetSensitiveValues(new UnencryptedSensitiveValueProtector()),
                loggers.CreateLogger<AssetServiceImpl>()),
            serialization,
            loggers.CreateLogger<AssetFunctions>());
        var disposals = new AssetDisposalFunctions(
            new AssetDisposalService(db, authorization, loggers.CreateLogger<AssetDisposalService>()),
            serialization,
            loggers.CreateLogger<AssetDisposalFunctions>());

        await using var scope = validators.CreateAsyncScope();
        var definition = new Mock<FunctionDefinition>();
        definition.SetupGet(d => d.Name).Returns("AssetFunction");
        var trace = new Mock<TraceContext>();
        var context = new TestFunctionContext
        {
            FunctionDefinitionValue = definition.Object, TraceContextValue = trace.Object, InstanceServices = scope.ServiceProvider
        };
        context.WithAuthentication(userId).WithResponseContentType();
        var published = context.RecordInvocationResult();

        var request = context.CreateMockHttpRequest(query);
        var headers = new HttpHeadersCollection { { "Accept", JSON } };
        if (body is not null)
            headers.Add("Content-Type", contentType);
        if (version is not null)
            headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        request.SetupGet(r => r.Headers).Returns(headers);
        await using var content = new MemoryStream(body ?? []);
        request.SetupGet(r => r.Body).Returns(content);

        var exceptions = new ExceptionMiddleware(loggers.CreateLogger<ExceptionMiddleware>(), serialization);
        var negotiation = new ContentNegotiationMiddleware(loggers.CreateLogger<ContentNegotiationMiddleware>(), serialization);
        var validation = new ValidationMiddleware(loggers.CreateLogger<ValidationMiddleware>());

        HttpResponseData? answered = null;
        using var invocationSource = new ActivitySource("Test.Invocation");
        using (invocationSource.StartActivity("Invoke"))
        {
            await exceptions.Invoke(context, c => negotiation.Invoke(c, d => validation.Invoke(d,
                async e => answered = await invoke(functions, disposals, request.Object, e))));
        }

        var response = answered ?? (HttpResponseData)published()!;
        var text = ExceptionMiddlewareTestHost.ReadBodyText(response);
        response.StatusCode.Should().Be(expected, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
    }

    // Built with the options of a Development host, which logs the most.
    private SqliteApplicationDbContext NewContext(bool logged)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>();
        options.UseSqlite(connection);
        if (logged)
        {
            options.UseLoggerFactory(loggers);
            options.AddInterceptors(new BusinessEventsInterceptor());
            DatabaseRegistration.ApplyDevelopmentOptions(options, TestHost.Named(Environments.Development));
        }

        return new SqliteApplicationDbContext(options.Options);
    }

    private void Record(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        foreach (var tag in tags)
            measurements.Enqueue($"{tag.Key}={tag.Value}");
    }

    private static bool HasMarker(string text) => text.Contains(MARKER, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> Describe(Activity span) =>
    [
        span.OperationName,
        span.DisplayName,
        span.StatusDescription ?? string.Empty,
        .. span.TagObjects.Select(t => $"{span.OperationName} {t.Key}={t.Value}"),
        .. span.Baggage.Select(b => $"{b.Key}={b.Value}"),
        .. span.Events.SelectMany(e => e.Tags.Select(t => $"{span.OperationName} {e.Name} {t.Key}={t.Value}"))
    ];

    private sealed class CapturingProvider(ConcurrentQueue<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, sink);

        public void Dispose()
        {
            // Nothing to release.
        }
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<string> sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            sink.Enqueue($"{category} scope {Values(state)}");
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            sink.Enqueue($"{category} {eventId.Id} {formatter(state, exception)} {Values(state)} {exception}");

        private static string Values<TState>(TState state) =>
            state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? string.Join(';', pairs.Select(p => $"{p.Key}={p.Value}"))
                : $"{state}";
    }
}

/// <summary>
///     Runs <see cref="AssetTextPrivacyTests"/> alone: it listens to every span source, which would
///     change what tests running beside it execute.
/// </summary>
[CollectionDefinition(nameof(AssetTextPrivacyTests), DisableParallelization = true)]
public sealed class AssetTextPrivacyCollection;
