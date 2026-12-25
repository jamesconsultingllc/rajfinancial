using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Authorization;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.Auth;
using RajFinancial.Api.Tests.Middleware;

namespace RajFinancial.Api.Tests.Services.Auth;

/// <summary>A token the library cannot read is answered as any other token that is not accepted.</summary>
public sealed class UnreadableTokenTests : IDisposable
{
    private const string ISSUER = "https://issuer.example.test/v2.0";
    private const string AUDIENCE = "api://api-test-audience";
    private const string KEY_ID = "test-key-1";
    private const string MARKER = "text-from-the-token";

    private readonly RSA rsa = RSA.Create(2048);
    private readonly LogSink logs = new();
    private readonly ILoggerFactory loggers;

    public UnreadableTokenTests() =>
        loggers = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));

    public static TheoryData<string, string> HeaderMembers()
    {
        var data = new TheoryData<string, string>();
        foreach (var member in new[] { "kid", "x5t", "cty", "typ" })
        {
            foreach (var value in new[] { "[1]", "[null]", "[[1]]", "[{\"" + MARKER + "\":1}]" })
            {
                data.Add(member, value);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(HeaderMembers))]
    public async Task Answers_401_to_an_unreadable_token(string member, string value)
    {
        var reached = false;

        var (status, body) = await SendAsync(
            Validator(Key()), Token(header => header[member] = JsonNode.Parse(value)), () => reached = true);

        status.Should().Be(HttpStatusCode.Unauthorized);
        body.GetProperty("code").GetString().Should().Be("AUTH_REQUIRED");
        body.GetProperty("message").GetString().Should().Be("Authentication is required.");
        reached.Should().BeFalse();
        logs.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Error);
        logs.Entries.Should().NotContain(entry => entry.Text.Contains(MARKER, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("header", "cty", "[1]")]
    [InlineData("header", "cty", "[null]")]
    [InlineData("payload", "aud", "[null]")]
    [InlineData("payload", "iss", "[\"" + MARKER + "\"]")]
    public async Task The_local_validator_answers_401_to_an_unreadable_token(string part, string member, string value)
    {
        var token = Token(
            header => { if (part == "header") header[member] = JsonNode.Parse(value); },
            payload => { if (part == "payload") payload[member] = JsonNode.Parse(value); });

        var (status, _) = await SendAsync(
            new LocalUnsignedJwtValidator(loggers.CreateLogger<LocalUnsignedJwtValidator>()), token, () => { });

        status.Should().Be(HttpStatusCode.Unauthorized);
        logs.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Error);
        logs.Entries.Should().NotContain(entry => entry.Text.Contains(MARKER, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("[1]", "malformed")]
    [InlineData("[null]", "token_check_failed")]
    public async Task The_reason_tells_a_bad_header_from_a_failed_check(string value, string reason)
    {
        var token = Token(header => header["cty"] = JsonNode.Parse(value));

        var result = await Validator(Key()).ValidateAsync(token, CancellationToken.None);

        result.Principal.Should().BeNull();
        result.FailureReason.Should().Be(reason);
    }

    [Fact]
    public async Task A_fault_of_the_server_is_recorded_apart_from_a_bad_token()
    {
        var disposed = RSA.Create(2048);
        var key = new RsaSecurityKey(disposed) { KeyId = KEY_ID };
        disposed.Dispose();
        var validator = Validator(key);

        var good = await validator.ValidateAsync(Token(), CancellationToken.None);
        var junk = await validator.ValidateAsync("not-a-token", CancellationToken.None);

        good.Principal.Should().BeNull();
        good.FailureReason.Should().Be("token_check_failed");
        junk.FailureReason.Should().Be("malformed");
        logs.Entries.Should().ContainSingle(entry =>
            entry.Text.Contains("token_check_failed", StringComparison.Ordinal)
            && entry.Text.Contains(nameof(ObjectDisposedException), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(typeof(OutOfMemoryException))]
    [InlineData(typeof(OperationCanceledException))]
    public void The_shared_read_lets_a_failure_that_is_not_about_the_token_pass(Type type)
    {
        var thrown = (System.Exception)Activator.CreateInstance(type)!;

        var read = () => TokenLibrary.Read<string>(() => throw thrown);

        read.Should().Throw<System.Exception>().Which.Should().BeSameAs(thrown);
    }

    [Fact]
    public async Task The_local_validator_still_reads_a_token()
    {
        var validator = new LocalUnsignedJwtValidator(loggers.CreateLogger<LocalUnsignedJwtValidator>());

        var result = await validator.ValidateAsync(Token(), CancellationToken.None);

        result.Principal!.Identity!.IsAuthenticated.Should().BeTrue();
    }

    public void Dispose()
    {
        loggers.Dispose();
        rsa.Dispose();
    }

    private RsaSecurityKey Key() => new(rsa) { KeyId = KEY_ID };

    private JwtBearerValidator Validator(SecurityKey key)
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = ISSUER };
        configuration.SigningKeys.Add(key);
        var documents = new Mock<IConfigurationManager<OpenIdConnectConfiguration>>();
        documents.Setup(d => d.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var options = new EntraExternalIdOptions { ValidAudiences = [AUDIENCE] };
        return new JwtBearerValidator(
            documents.Object, Options.Create(options), loggers.CreateLogger<JwtBearerValidator>());
    }

    // A signed token, after the changes to its header and payload.
    private string Token(Action<JsonObject>? header = null, Action<JsonObject>? payload = null)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var head = new JsonObject { ["alg"] = SecurityAlgorithms.RsaSha256, ["typ"] = "JWT", ["kid"] = KEY_ID };
        var claims = new JsonObject
        {
            ["iss"] = ISSUER,
            ["aud"] = AUDIENCE,
            ["nbf"] = now - 60,
            ["exp"] = now + 600,
            ["oid"] = "aaaa0000-0000-0000-0000-000000000001",
            ["name"] = MARKER,
        };
        header?.Invoke(head);
        payload?.Invoke(claims);
        var signed = Base64UrlEncoder.Encode(head.ToJsonString()) + "." + Base64UrlEncoder.Encode(claims.ToJsonString());
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signed + "." + Base64UrlEncoder.Encode(signature);
    }

    // A call of a function that needs a signed-in user, through the middleware that decides the answer.
    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        IJwtBearerValidator validator, string token, Action reached)
    {
        var (httpContext, written) = KestrelLikeResponse.CreateHttpContext();
        httpContext.Request.Headers.Authorization = "Bearer " + token;
        var (context, invocationResult) = ExceptionMiddlewareTestHost.CreateAspNetCoreContext(httpContext);
        context.FunctionDefinitionValue = Mock.Of<FunctionDefinition>(definition =>
            definition.Name == "Protected"
            && definition.EntryPoint == $"{typeof(Functions).FullName}.{nameof(Functions.Protected)}");
        var errors = new ExceptionMiddleware(
            loggers.CreateLogger<ExceptionMiddleware>(),
            ExceptionMiddlewareTestHost.CreateMemoryPackNegotiatingFactory());
        var authentication = new AuthenticationMiddleware(loggers.CreateLogger<AuthenticationMiddleware>(), validator);
        var authorization = new AuthorizationMiddleware(loggers.CreateLogger<AuthorizationMiddleware>());

        await errors.Invoke(context, first => authentication.Invoke(first, second => authorization.Invoke(second, _ =>
        {
            reached();
            return Task.CompletedTask;
        })));

        if (invocationResult() is not HttpResponseData response)
        {
            return (HttpStatusCode.OK, default);
        }

        using var document = JsonDocument.Parse(written.Written.ToArray());
        return (response.StatusCode, document.RootElement.Clone());
    }

    private static class Functions
    {
        [RequireAuthentication]
        public static void Protected()
        {
            // Read by reflection only.
        }
    }

    // Every entry with its exception written out, as a log sink would keep it.
    private sealed class LogSink : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Text)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, System.Exception? exception,
            Func<TState, System.Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, $"{formatter(state, exception)} {exception}"));

        public void Dispose()
        {
            // Nothing to release.
        }
    }
}
