using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Data;
using RajFinancial.Api.Functions.Mcp;
using RajFinancial.Api.Middleware.Mcp;
using RajFinancial.Api.Services.Mcp;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Tests.Data;
using RajFinancial.Api.Tests.Middleware;
using RajFinancial.Shared.Entities.Assets;
using RajFinancial.Shared.Entities.Users;
using RequiredAiSettings = RajFinancial.Api.Tests.Services.Storage.RequiredAiSettings;
using RequiredRateLimitSettings = RajFinancial.Api.Tests.Services.Storage.RequiredRateLimitSettings;
using StorageConfigurationKeys = RajFinancial.Api.Tests.Services.Storage.StorageConfigurationKeys;
using UserProfileEntity = RajFinancial.Shared.Entities.Users.UserProfile;

namespace RajFinancial.Api.Tests.Services.Mcp;

/// <summary>
///     The MCP endpoint on a real HTTP server on the loopback address: the production registrations
///     and middleware, the production token validator with a test signing key, and the asset services
///     on SQLite. Only the Functions worker around the middleware is stood in for.
/// </summary>
internal sealed class McpTestHost : IAsyncDisposable
{
    internal const string ResourceUrl = "https://app.example.test/api/mcp";
    internal const string CanonicalHost = "app.example.test";
    internal const string Issuer = "https://issuer.example.test/v2.0";
    internal const string Audience = "mcp-test-audience";
    internal const string ClientId = "mcp-test-client";
    internal const string AllowedOrigin = "https://allowed.example.test";
    internal const string TenantId = "5c1f6a52-7d0e-4b39-9a2c-1f4e8d6b3a70";

    private static readonly RSA Key = RSA.Create(2048);
    private static readonly RsaSecurityKey SigningKey = new(Key) { KeyId = "mcp-test-key" };

    // Named and shared, so that each context has a connection of its own and calls can read at once.
    private readonly string database = $"Data Source=mcp-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private readonly SqliteConnection connection;
    private WebApplication app = null!;

    private McpTestHost() => connection = new SqliteConnection(database);

    public CapturingLoggerProvider Logs { get; } = new();

    public RecordingRateLimitStore RateLimit { get; } = new();

    public Uri Address { get; private set; } = null!;

    public HttpClient Http { get; private set; } = null!;

    public static Dictionary<string, string?> Settings() => new()
    {
        ["Mcp:Enabled"] = "true",
        ["Mcp:ResourceUrl"] = ResourceUrl,
        ["Mcp:AuthorizationServer"] = "https://issuer.example.test/oauth",
        ["Mcp:Issuer"] = Issuer,
        ["Mcp:MetadataAddress"] = "https://issuer.example.test/v2.0/.well-known/openid-configuration",
        ["Mcp:Audience"] = Audience,
        ["Mcp:AllowedClientIds:0"] = ClientId,
        ["Mcp:AllowedOrigins:0"] = AllowedOrigin,
        ["Ai:Tools:Assets:Enabled"] = "true",
        [StorageConfigurationKeys.RateLimitPremiumRequestsPerMinute] = RequiredRateLimitSettings.PremiumRequestsPerMinute,
        [RequiredAiSettings.DefaultProviderKey] = "Ollama",
        ["Ai:Providers:Ollama:Model"] = "test-model",
        ["Ai:ProviderCapabilities:Ollama:0:Model"] = "test-model",
        ["Ai:ProviderCapabilities:Ollama:0:StructuredOutputMode"] = "JsonModeWithValidationRetry",
        [StorageConfigurationKeys.ConfirmStorageType] = "InMemory",
        ["EntraExternalId:ClientId"] = "api-test-client",
        ["EntraExternalId:TenantId"] = TenantId,
        ["EntraExternalId:ValidAudiences:0"] = "api://api-test-audience",
    };

    public static async Task<McpTestHost> StartAsync(
        Action<Dictionary<string, string?>>? configure = null, Action<IServiceCollection>? replace = null)
    {
        var host = new McpTestHost();
        await host.InitializeAsync(configure, replace);
        return host;
    }

    private async Task InitializeAsync(
        Action<Dictionary<string, string?>>? configure, Action<IServiceCollection>? replace)
    {
        var settings = Settings();
        configure?.Invoke(settings);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        await connection.OpenAsync();
        await using (var db = NewContext())
        {
            await db.Database.EnsureCreatedAsync();
        }

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        // A free port: UseUrls is not read by an empty builder, which would leave the server on 5000.
        builder.WebHost.UseKestrelCore().ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));

        var services = builder.Services;
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs));
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(Mock.Of<IHostEnvironment>(e => e.EnvironmentName == Environments.Development));
        services.AddApplicationServices(configuration);
        services.AddScoped<ApplicationDbContext>(_ => NewContext());
        services.AddMcpEndpoint(configuration);

        services.AddKeyedSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
            McpServiceCollectionExtensions.SigningKeysKey,
            new StaticConfigurationManager<OpenIdConnectConfiguration>(Discovery(Issuer)));
        services.AddSingleton<IRateLimitStore>(RateLimit);
        replace?.Invoke(services);

        app = builder.Build();
        var middleware = new McpMiddleware();
        app.Run(http => middleware.Invoke(FunctionContextFor(http), _ =>
        {
            http.Response.StatusCode = StatusCodes.Status418ImATeapot;
            return Task.CompletedTask;
        }));
        await app.StartAsync();

        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        Address = new Uri(new Uri(addresses.Addresses.Single()), "api/mcp");
        Http = new HttpClient { BaseAddress = Address };
        Http.DefaultRequestHeaders.Host = CanonicalHost;
    }

    /// <summary>A discovery document that names <paramref name="issuer"/> and holds the test key.</summary>
    public static OpenIdConnectConfiguration Discovery(string issuer)
    {
        var discovery = new OpenIdConnectConfiguration { Issuer = issuer };
        discovery.SigningKeys.Add(SigningKey);
        return discovery;
    }

    /// <summary>The public part of the test key, as an issuer publishes it.</summary>
    public static string KeySet()
    {
        var parameters = Key.ExportParameters(false);
        var key = new
        {
            kty = "RSA",
            use = "sig",
            kid = SigningKey.KeyId,
            n = Base64UrlEncoder.Encode(parameters.Modulus!),
            e = Base64UrlEncoder.Encode(parameters.Exponent!),
        };
        return JsonSerializer.Serialize(new { keys = new[] { key } });
    }

    private static TestFunctionContext FunctionContextFor(HttpContext http)
    {
        var name = http.Request.Path.Value!.Contains("/.well-known/", StringComparison.Ordinal)
            ? McpFunctions.MetadataName
            : McpFunctions.EndpointName;
        var context = new TestFunctionContext
        {
            InstanceServices = http.RequestServices,
            FunctionDefinitionValue = Mock.Of<FunctionDefinition>(definition => definition.Name == name),
        };
        context.SetCancellationToken(http.RequestAborted);
        context.Items["HttpRequestContext"] = http;
        return context;
    }

    public ApplicationDbContext NewContext() => new SqliteApplicationDbContext(
        new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(database).Options);

    public Guid Seed(Guid user, decimal value = 100, string sensitiveText = "Sample")
    {
        using var db = NewContext();
        if (!db.Set<UserProfileEntity>().Any(profile => profile.Id == user))
        {
            db.Set<UserProfileEntity>().Add(new UserProfileEntity
            {
                Id = user, Email = $"{user}@example.test", DisplayName = "Test User", Role = UserRole.Client,
            });
        }

        var asset = new Asset
        {
            Id = Guid.NewGuid(),
            UserId = user,
            Name = $"{sensitiveText} name",
            Type = AssetType.Vehicle,
            CurrentValue = value,
            Description = $"{sensitiveText} description",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Assets.Add(asset);
        db.SaveChanges();
        return asset.Id;
    }

    /// <summary>A signed access token; each argument replaces the valid value, <c>null</c> leaves a claim out.</summary>
    public static string Token(
        Guid? user = null, string? audience = Audience, string? issuer = Issuer, string? scope = "Assets.Read",
        string? clientId = ClientId, string? objectId = "", string? tokenType = null, TimeSpan? lifetime = null,
        SecurityKey? key = null, string? tenant = TenantId, string? secondTenant = null)
    {
        var claims = new List<Claim>();
        if (tenant is not null) claims.Add(new Claim("tid", tenant));
        if (secondTenant is not null) claims.Add(new Claim("tid", secondTenant));
        if (scope is not null) claims.Add(new Claim("scp", scope));
        if (clientId is not null) claims.Add(new Claim("azp", clientId));
        if (objectId is not null)
            claims.Add(new Claim("oid", objectId.Length == 0 ? (user ?? Guid.NewGuid()).ToString() : objectId));
        if (tokenType is not null) claims.Add(new Claim("idtyp", tokenType));

        var expires = DateTime.UtcNow + (lifetime ?? TimeSpan.FromMinutes(10));
        var token = new JwtSecurityToken(
            issuer, audience, claims, notBefore: expires - TimeSpan.FromHours(1), expires: expires,
            signingCredentials: new SigningCredentials(key ?? SigningKey, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>A plain JSON-RPC post, as an older client without an initialize step sends it.</summary>
    public async Task<HttpResponseMessage> PostAsync(
        string? token, string body = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""",
        Action<HttpRequestMessage>? change = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Address)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Headers.Add("MCP-Protocol-Version", "2025-06-18");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        change?.Invoke(request);
        return await Http.SendAsync(request);
    }

    /// <summary>The official SDK client, signed in with <paramref name="token"/>.</summary>
    public async Task<McpClient> ConnectAsync(string token)
    {
        var http = new HttpClient();
        http.DefaultRequestHeaders.Host = CanonicalHost;
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = Address,
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" },
            },
            http,
            ownsHttpClient: true);
        try
        {
            return await McpClient.CreateAsync(transport);
        }
        catch
        {
            await transport.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await app.DisposeAsync();
        await connection.DisposeAsync();
    }

    internal sealed class RecordingRateLimitStore : IRateLimitStore
    {
        public List<(string UserIdHash, RateLimitPolicy Policy)> Consumed { get; } = [];

        public Func<RateLimitDecision> Decide { get; set; } = () => RateLimitDecision.Allow();

        public Task<RateLimitDecision> TryConsumeAsync(
            string userIdHash, RateLimitPolicy policy, CancellationToken cancellationToken)
        {
            lock (Consumed)
            {
                Consumed.Add((userIdHash, policy));
            }

            return Task.FromResult(Decide());
        }

        public Task<long> CleanupExpiredAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) =>
            Task.FromResult(0L);
    }

    internal sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(string Category, LogLevel Level, string Text)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                    ? string.Join(' ', pairs.Select(pair => $"{pair.Key}={pair.Value}"))
                    : string.Empty;
                owner.Entries.Enqueue((category, logLevel, $"{formatter(state, exception)} {values} {exception}"));
            }
        }
    }
}
