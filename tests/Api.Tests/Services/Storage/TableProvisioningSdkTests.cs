using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Data.Tables;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.RateLimit.Storage;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// AB#674: drives both stores through the real Azure.Data.Tables pipeline against an in-process
/// HTTP stub that answers every request like a missing table (404 <c>TableNotFound</c>). Pins
/// that <see cref="TableProvisioning.RequireExisting"/> never sends a create-table request and
/// fails closed, and that the identity path sends bearer-authenticated entity requests with a
/// successful synthetic token (no identity endpoint). The test builds its own clients with an
/// in-process transport; the production client paths are unchanged. The stub does not reproduce
/// every service response shape; nothing leaves the process.
/// </summary>
public sealed class TableProvisioningSdkTests
{
    private const string RateLimitTable = "RateLimitCounters";
    private const string ConfirmTable = "AiConfirmTokens";
    private const string SyntheticToken = "synthetic-not-a-token";
    private const string BearerAuthorization = "Bearer " + SyntheticToken;

    private static readonly RateLimitPolicy FailOpenPolicy = new(
        RateLimitPolicyKind.AiToolCalling, RequestsPerMinute: 10, RequestsPerHour: 100, RateLimitFailureMode.FailOpen);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rate_limit_store_creates_the_table_before_any_entity_request_only_when_provisioning_allows_it(
        bool createIfMissing)
    {
        var provisioning = createIfMissing ? TableProvisioning.CreateIfMissing : TableProvisioning.RequireExisting;
        var handler = new MissingTableHandler();
        var store = new TableStorageRateLimitStore(
            CreateClient(handler),
            new FixedOptionsMonitor<RateLimitOptions>(new RateLimitOptions { TableName = RateLimitTable, RetryAttempts = 1, JitterMaxMs = 0 }),
            NullLogger<TableStorageRateLimitStore>.Instance,
            TimeProvider.System,
            provisioning);

        var decision = await store.TryConsumeAsync("user-hash", FailOpenPolicy, CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        if (createIfMissing)
        {
            handler.Requests.Should().ContainSingle("the failed create stops the request before any counter read")
                .Which.Should().Be((HttpMethod.Post, "/devstoreaccount1/Tables"));
        }
        else
        {
            handler.CreateTableRequests.Should().Be(0);
            handler.Requests.First().Should().Match<(HttpMethod Method, string Path)>(
                r => IsCounterRead(r), "without a create, the first request is a counter read");
            handler.Requests.Should().OnlyContain(
                r => IsCounterRead(r) || (r.Method == HttpMethod.Post && r.Path == "/devstoreaccount1/$batch"),
                "only counter reads and the counter write transaction reach the table");
        }
    }

    private static bool IsCounterRead((HttpMethod Method, string Path) request) =>
        request.Method == HttpMethod.Get && request.Path.Contains("/" + RateLimitTable + "(", StringComparison.Ordinal);

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task Confirm_store_creates_the_table_before_any_entity_request_only_when_provisioning_allows_it(
        bool createIfMissing, int expectedCreateRequests)
    {
        var handler = new MissingTableHandler();
        var store = CreateConfirmStore(
            handler, createIfMissing ? TableProvisioning.CreateIfMissing : TableProvisioning.RequireExisting);

        var issue = () => IssueAsync(store);

        await issue.Should().ThrowAsync<InvalidOperationException>().WithMessage("Confirmation token store unavailable.");
        handler.CreateTableRequests.Should().Be(expectedCreateRequests);
        if (createIfMissing)
            handler.Requests.Should().ContainSingle("the failed create stops the issue before any entity request")
                .Which.Should().Be((HttpMethod.Post, "/devstoreaccount1/Tables"));
    }

    [Fact]
    public async Task Confirm_store_requiring_an_existing_table_fails_issue_closed_and_never_grants_a_claim()
    {
        // Separate handlers so each operation's own requests are asserted, not the pair's union.
        var issueHandler = new MissingTableHandler();
        var claimHandler = new MissingTableHandler();
        var issueStore = CreateConfirmStore(issueHandler, TableProvisioning.RequireExisting);
        var claimStore = CreateConfirmStore(claimHandler, TableProvisioning.RequireExisting);

        var issue = () => IssueAsync(issueStore);
        await issue.Should().ThrowAsync<InvalidOperationException>().WithMessage("Confirmation token store unavailable.");
        var claim = await claimStore.ClaimAsync("raw-token", "subject-hash", new string('b', 64), CancellationToken.None);

        claim.Outcome.Should().Be(ConfirmTokenClaimKind.NotFound);
        issueHandler.Requests.Should().NotBeEmpty().And.OnlyContain(
            r => r.Method == HttpMethod.Post && r.Path.EndsWith("/" + ConfirmTable, StringComparison.Ordinal),
            "issue only inserts the token entity into the existing table");
        claimHandler.Requests.Should().NotBeEmpty().And.OnlyContain(
            r => r.Method == HttpMethod.Get && r.Path.Contains("/" + ConfirmTable + "(", StringComparison.Ordinal),
            "claim only reads the token entity; a missing table never reaches an update");
    }

    private static Task<string> IssueAsync(TableStorageConfirmationTokenStore store) =>
        store.IssueAsync(
            callerSubjectHash: "subject-hash",
            toolScope: "test-scope",
            toolName: "test-tool",
            payloadHashSha256: new string('a', 64),
            entityId: null,
            ttl: TimeSpan.FromMinutes(5),
            ct: CancellationToken.None);

    // The identity path through the real SDK, with the production credential wrapper around a
    // successful synthetic token: every request carries the bearer token for the storage scope,
    // the first is a counter read, and no create-table request is sent.
    [Fact]
    public async Task Keyless_rate_limit_store_sends_bearer_authenticated_counter_requests_and_never_creates_the_table()
    {
        var handler = new MissingTableHandler();
        var token = SuccessfulToken();
        var store = new TableStorageRateLimitStore(
            CreateBearerClient(handler, token),
            new FixedOptionsMonitor<RateLimitOptions>(new RateLimitOptions { TableName = RateLimitTable, RetryAttempts = 1, JitterMaxMs = 0 }),
            NullLogger<TableStorageRateLimitStore>.Instance,
            TimeProvider.System,
            TableProvisioning.RequireExisting);

        var decision = await store.TryConsumeAsync("user-hash", FailOpenPolicy, CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        handler.CreateTableRequests.Should().Be(0);
        handler.Requests.First().Should().Match<(HttpMethod Method, string Path)>(r => IsCounterRead(r));
        handler.Authorizations.Should().NotBeEmpty().And.OnlyContain(a => a == BearerAuthorization);
        token.RequestedScopes.Should().NotBeEmpty().And.OnlyContain(s => s == TableStorageCredential.StorageScope);
    }

    [Fact]
    public async Task Keyless_confirm_store_sends_bearer_authenticated_entity_requests_and_never_creates_the_table()
    {
        var issueHandler = new MissingTableHandler();
        var claimHandler = new MissingTableHandler();
        var token = SuccessfulToken();
        var issueStore = CreateConfirmStore(CreateBearerClient(issueHandler, token), TableProvisioning.RequireExisting);
        var claimStore = CreateConfirmStore(CreateBearerClient(claimHandler, token), TableProvisioning.RequireExisting);

        var issue = () => IssueAsync(issueStore);
        await issue.Should().ThrowAsync<InvalidOperationException>().WithMessage("Confirmation token store unavailable.");
        var claim = await claimStore.ClaimAsync("raw-token", "subject-hash", new string('b', 64), CancellationToken.None);

        claim.Outcome.Should().Be(ConfirmTokenClaimKind.NotFound);
        issueHandler.Requests.Should().NotBeEmpty().And.OnlyContain(
            r => r.Method == HttpMethod.Post && r.Path.EndsWith("/" + ConfirmTable, StringComparison.Ordinal));
        claimHandler.Requests.Should().NotBeEmpty().And.OnlyContain(
            r => r.Method == HttpMethod.Get && r.Path.Contains("/" + ConfirmTable + "(", StringComparison.Ordinal));
        issueHandler.Authorizations.Concat(claimHandler.Authorizations)
            .Should().NotBeEmpty().And.OnlyContain(a => a == BearerAuthorization);
        token.RequestedScopes.Should().NotBeEmpty().And.OnlyContain(s => s == TableStorageCredential.StorageScope);
    }

    private static SyntheticTokenCredential SuccessfulToken() =>
        new(_ => new AccessToken(SyntheticToken, DateTimeOffset.UtcNow.AddHours(1)));

    private static TableServiceClient CreateBearerClient(MissingTableHandler handler, SyntheticTokenCredential token) =>
        new(new Uri("https://examplefake01.table.core.windows.net/"), new TableStorageCredential(() => token), TransportOptions(handler));

    private static TableStorageConfirmationTokenStore CreateConfirmStore(MissingTableHandler handler, TableProvisioning provisioning) =>
        CreateConfirmStore(CreateClient(handler), provisioning);

    private static TableStorageConfirmationTokenStore CreateConfirmStore(TableServiceClient client, TableProvisioning provisioning)
    {
        var options = new AiOptions();
        options.Safety.Confirm.Storage.TableName = ConfirmTable;
        return new TableStorageConfirmationTokenStore(
            client,
            new FixedOptionsMonitor<AiOptions>(options),
            TimeProvider.System,
            NullLogger<TableStorageConfirmationTokenStore>.Instance,
            provisioning);
    }

    private static TableServiceClient CreateClient(MissingTableHandler handler) =>
        new("UseDevelopmentStorage=true", TransportOptions(handler));

    private static TableClientOptions TransportOptions(MissingTableHandler handler)
    {
        var options = new TableClientOptions { Transport = new HttpClientTransport(new HttpClient(handler)) };
        options.Retry.MaxRetries = 0;
        return options;
    }

    private sealed class MissingTableHandler : HttpMessageHandler
    {
        private const string Body =
            "{\"odata.error\":{\"code\":\"TableNotFound\",\"message\":{\"lang\":\"en-US\",\"value\":\"The table specified does not exist.\"}}}";

        private readonly ConcurrentQueue<(HttpMethod Method, string Path)> requests = new();
        private readonly ConcurrentQueue<string?> authorizations = new();

        public IReadOnlyCollection<(HttpMethod Method, string Path)> Requests => requests;

        public IReadOnlyCollection<string?> Authorizations => authorizations;

        public int CreateTableRequests => requests.Count(r =>
            r.Method == HttpMethod.Post && r.Path.EndsWith("/Tables", StringComparison.OrdinalIgnoreCase));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Enqueue((request.Method, request.RequestUri!.AbsolutePath));
            authorizations.Enqueue(request.Headers.Authorization?.ToString());
            var response = new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent(Body, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
            response.Headers.Add("x-ms-error-code", "TableNotFound");
            return Task.FromResult(response);
        }
    }

    private sealed class FixedOptionsMonitor<TOptions>(TOptions value) : IOptionsMonitor<TOptions>
    {
        public TOptions CurrentValue => value;

        public TOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<TOptions, string?> listener) => null;
    }
}
