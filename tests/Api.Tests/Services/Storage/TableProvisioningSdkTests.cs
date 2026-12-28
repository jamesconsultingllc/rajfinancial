using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Data.Tables;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens.Storage;
using RajFinancial.Api.Services.RateLimit;
using RajFinancial.Api.Services.RateLimit.Storage;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;
using RajFinancial.Api.Tests.Services.RateLimit;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// AB#674: drives both stores through the real Azure.Data.Tables pipeline against an in-process
/// HTTP stub that answers every request like a missing table (404 <c>TableNotFound</c>). Pins
/// that <see cref="TableProvisioning.RequireExisting"/> never sends a create-table request and
/// fails closed, and that the identity path sends bearer-authenticated entity requests with a
/// successful synthetic token (no identity endpoint). Every request is pinned to the client's own
/// endpoint, and every entity request to its table address and entity keys, and counted. The
/// test builds its own clients with an in-process transport; the production client paths are
/// unchanged. The stub does not reproduce every service response shape; nothing leaves the process.
/// </summary>
[Collection(nameof(TokenExchangeVariableCollection))]
public sealed class TableProvisioningSdkTests : IDisposable
{
    // Synthetic names, configured explicitly below; the stores' default table names play no part here.
    private const string RATE_LIMIT_TABLE = "ExampleRlCounters01";
    private const string CONFIRM_TABLE = "ExampleCfTokens01";

    // The table a keyless store's options name, never the one it was given with its client.
    private const string OPTIONS_ONLY_TABLE = "ExampleOptionsOnly01";
    private const string TABLE_NAME_PARAMETER = "tableName";
    private const string BEARER_AUTHORIZATION = "Bearer " + SyntheticTokenCredential.AccessTokenValue;
    private const string USER_HASH = SyntheticStoreInputs.UserHash;
    private const string PATH_SEPARATOR = "/";
    private const string ACCOUNT_PATH = PATH_SEPARATOR + SyntheticStorageConnection.DevelopmentStorageAccount;

    // The emulator's table endpoint that the development connection string names; its paths carry the account segment.
    private const string DEVELOPMENT_TABLE_AUTHORITY = "http://127.0.0.1:10002";

    // The public-cloud endpoint names the account in its host, so its request paths have no account segment.
    private const string BEARER_ACCOUNT_PATH = "";
    private const string TABLES_RESOURCE = PATH_SEPARATOR + "Tables";
    private const string CREATE_TABLE_PATH = ACCOUNT_PATH + TABLES_RESOURCE;
    private const string BATCH_RESOURCE = PATH_SEPARATOR + "$batch";
    private const string STORE_UNAVAILABLE_MESSAGE = TableStoreFailures.ConfirmStoreUnavailableMessage;

    // A fixed request time, so the counter row keys the rate-limit store derives from it are known exactly.
    private const string REQUEST_TIME_UTC = "2026-01-02T03:04:05Z";
    private const string MINUTE_ROW_KEY = "min:202601020304";
    private const string HOUR_ROW_KEY = "hour:2026010203";

    // The confirm store's partition is the first 32 characters of the caller's 64-hex subject hash, pinned with the
    // fixture's own first half, independently of the store's own derivation.
    private const string CONFIRM_PARTITION_KEY = SyntheticStoreInputs.SubjectHashPartition;

    private static readonly DateTimeOffset RequestTime = DateTimeOffset.Parse(REQUEST_TIME_UTC, CultureInfo.InvariantCulture);
    private static readonly RateLimitPolicy FailOpenPolicy = SyntheticRateLimitPolicies.FailOpen;
    private static readonly string BearerTableAuthority = new Uri(SyntheticTableEndpoints.Example).GetLeftPart(UriPartial.Authority);

    // The caller's rate-limit counters for the request time, one per window.
    private static readonly string[] CounterRowKeys = [MINUTE_ROW_KEY, HOUR_ROW_KEY];

    // A whole value in the form of a SHA-256 digest in lowercase hex, the form of a token's row key in the confirm
    // store. \A and \z anchor the whole string, where $ would also accept a trailing line feed.
    private static readonly string Sha256HexPattern = $@"\A[0-9a-f]{{{SyntheticConfirmRequests.Sha256HexLength}}}\z";

    // A claim reads the row keyed by the SHA-256 (lowercase hex) of the presented token.
    private static readonly string ClaimedTokenRowKey =
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(SyntheticStoreInputs.RawToken)));

    // The SDK never disposes a caller-supplied transport, so each test owns the ones it creates; disposing a
    // transport disposes its HttpClient and, through it, the stub handler and the responses it returned.
    private readonly List<HttpClientTransport> transports = [];

    // The keyless path here needs the workload-identity token-file variable unset, whatever the runner sets.
    private readonly TokenExchangeVariableScope tokenFile = TokenExchangeVariableScope.Clear();

    public void Dispose()
    {
        try
        {
            foreach (var transport in transports)
                transport.Dispose();
        }
        finally
        {
            tokenFile.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rate_limit_store_creates_the_table_before_any_entity_request_only_when_provisioning_allows_it(
        bool createIfMissing)
    {
        var provisioning = createIfMissing ? TableProvisioning.CreateIfMissing : TableProvisioning.RequireExisting;
        var handler = new MissingTableHandler();
        var store = CreateRateLimitStore(CreateClient(handler), provisioning);

        var decision = await store.TryConsumeAsync(USER_HASH, FailOpenPolicy, CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        ShouldSendEveryRequestTo(handler, DEVELOPMENT_TABLE_AUTHORITY);
        if (createIfMissing)
        {
            handler.Requests.Should().ContainSingle("the failed create stops the request before any counter read")
                .Which.Should().Be((HttpMethod.Post, CREATE_TABLE_PATH));
            handler.CreatedTables.Should().ContainSingle().Which.Should().Be(
                RATE_LIMIT_TABLE, "the store creates its configured counter table and no other");
        }
        else
        {
            handler.CreateTableRequests.Should().Be(0);
            ShouldReadBothCountersThenWriteBoth(handler, DEVELOPMENT_TABLE_AUTHORITY, ACCOUNT_PATH);
        }
    }

    // Without a create, the store reads the caller's minute and hour counters for the request time, once each
    // and in either order, then posts one write transaction; nothing else reaches the table.
    private static void ShouldReadBothCountersThenWriteBoth(MissingTableHandler handler, string authority, string accountPath)
    {
        var requests = handler.Requests.ToList();
        var reads = requests.TakeWhile(r => r.Method == HttpMethod.Get).ToList();
        reads.Select(r => Uri.UnescapeDataString(r.Path)).Should().BeEquivalentTo(
            CounterRowKeys.Select(rowKey => CounterPath(accountPath, rowKey)),
            "the store first reads each counter once, keyed by the caller and the request's UTC minute and hour");
        requests.Skip(reads.Count).Should().ContainSingle("the reads are followed by one write transaction and nothing else")
            .Which.Should().Be((HttpMethod.Post, accountPath + BATCH_RESOURCE));
        ShouldInsertBothCounters(handler, authority, accountPath);
    }

    // Every request, the transaction's own POST included, goes to the client's own endpoint: its scheme, host and port.
    private static void ShouldSendEveryRequestTo(MissingTableHandler handler, string authority) =>
        handler.Authorities.Should().NotBeEmpty().And.OnlyContain(
            a => a == authority, "every request goes to the client's own endpoint (scheme, host and port)");

    private static string CounterPath(string accountPath, string rowKey) => EntityPath(accountPath, RATE_LIMIT_TABLE, USER_HASH, rowKey);

    // The SDK addresses one entity by its keys: "<table>(PartitionKey='<partition>',RowKey='<row>')".
    private static string EntityPath(string accountPath, string table, string partitionKey, string rowKey) =>
        $"{accountPath}{TablePath(table)}({nameof(ITableEntity.PartitionKey)}='{partitionKey}',{nameof(ITableEntity.RowKey)}='{rowKey}')";

    // Neither counter exists, so the one write transaction may only insert the caller's minute and hour counters
    // for the request time into the counter table, addressed on the client's own endpoint.
    private static void ShouldInsertBothCounters(MissingTableHandler handler, string authority, string accountPath)
    {
        var counterTable = authority + accountPath + TablePath(RATE_LIMIT_TABLE);
        var operations = handler.Batches.Should().ContainSingle(
            "the minute and hour counters are written together in one transaction").Which;
        operations.Should().HaveCount(CounterRowKeys.Length).And.OnlyContain(
            op => op.Method == HttpMethod.Post && op.Target == counterTable && op.PartitionKey == USER_HASH,
            "the transaction inserts the caller's counters into the counter table and nowhere else");
        operations.Select(op => op.RowKey).Should().BeEquivalentTo(
            CounterRowKeys, "one counter per window, keyed by the request's UTC minute and hour");
    }

    // Issue sends one request: an insert of the token entity into the confirm table, in the caller's partition. The
    // store generates the token at random and the stub fails the insert, so the token is never returned: only the
    // row key's form can be checked, not that it is the hash of that token.
    private static void ShouldInsertOnlyTheTokenEntity(MissingTableHandler handler, string accountPath)
    {
        handler.Requests.Should().ContainSingle("issue sends one insert and nothing else")
            .Which.Should().Be((HttpMethod.Post, accountPath + TablePath(CONFIRM_TABLE)));
        var entity = handler.Inserts.Should().ContainSingle("the one insert carries the token entity").Which;
        entity.PartitionKey.Should().Be(CONFIRM_PARTITION_KEY, "the token is stored in the caller's partition");
        entity.RowKey.Should().MatchRegex(Sha256HexPattern, "the row key has the form of a lowercase-hex SHA-256 digest");
    }

    // Claim sends one request: a read of the presented token's entity, keyed by the caller's partition and the
    // token's hash.
    private static void ShouldReadOnlyTheClaimedTokenEntity(MissingTableHandler handler, string accountPath)
    {
        var read = handler.Requests.Should().ContainSingle("claim reads the presented token's entity once and nothing else").Which;
        read.Method.Should().Be(HttpMethod.Get);
        Uri.UnescapeDataString(read.Path).Should().Be(
            EntityPath(accountPath, CONFIRM_TABLE, CONFIRM_PARTITION_KEY, ClaimedTokenRowKey),
            "the read is keyed by the caller's partition and the hash of the presented token");
    }

    private static string TablePath(string table) => PATH_SEPARATOR + table;

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task Confirm_store_creates_the_table_before_any_entity_request_only_when_provisioning_allows_it(
        bool createIfMissing, int expectedCreateRequests)
    {
        var handler = new MissingTableHandler();
        var store = CreateConfirmStore(
            handler, createIfMissing ? TableProvisioning.CreateIfMissing : TableProvisioning.RequireExisting);

        var issue = () => SyntheticConfirmRequests.IssueAsync(store);

        await issue.Should().ThrowAsync<InvalidOperationException>().WithMessage(STORE_UNAVAILABLE_MESSAGE);
        handler.CreateTableRequests.Should().Be(expectedCreateRequests);
        ShouldSendEveryRequestTo(handler, DEVELOPMENT_TABLE_AUTHORITY);
        if (createIfMissing)
        {
            handler.Requests.Should().ContainSingle("the failed create stops the issue before any entity request")
                .Which.Should().Be((HttpMethod.Post, CREATE_TABLE_PATH));
            handler.CreatedTables.Should().ContainSingle().Which.Should().Be(
                CONFIRM_TABLE, "the store creates its configured token table and no other");
        }
        else
        {
            ShouldInsertOnlyTheTokenEntity(handler, ACCOUNT_PATH);
        }
    }

    // Claim shares issue's table setup: a store allowed to create a missing table creates it before a claim reads any
    // token entity, and the failed create stops the claim before it reads.
    [Fact]
    public async Task Confirm_store_creating_a_missing_table_creates_it_before_a_claim_reads_any_token()
    {
        var handler = new MissingTableHandler();
        var store = CreateConfirmStore(handler, TableProvisioning.CreateIfMissing);

        var claim = () => SyntheticConfirmRequests.ClaimAsync(store);

        await claim.Should().ThrowAsync<InvalidOperationException>().WithMessage(STORE_UNAVAILABLE_MESSAGE);
        ShouldSendEveryRequestTo(handler, DEVELOPMENT_TABLE_AUTHORITY);
        handler.Requests.Should().ContainSingle("the failed create stops the claim before it reads the token entity")
            .Which.Should().Be((HttpMethod.Post, CREATE_TABLE_PATH));
        handler.CreatedTables.Should().ContainSingle().Which.Should().Be(
            CONFIRM_TABLE, "the store creates its configured token table and no other");
    }

    [Fact]
    public async Task Confirm_store_requiring_an_existing_table_fails_issue_closed_and_never_grants_a_claim()
    {
        // Separate handlers so each operation's own requests are asserted, not the pair's union.
        var issueHandler = new MissingTableHandler();
        var claimHandler = new MissingTableHandler();
        var issueStore = CreateConfirmStore(issueHandler, TableProvisioning.RequireExisting);
        var claimStore = CreateConfirmStore(claimHandler, TableProvisioning.RequireExisting);

        var issue = () => SyntheticConfirmRequests.IssueAsync(issueStore);
        await issue.Should().ThrowAsync<InvalidOperationException>().WithMessage(STORE_UNAVAILABLE_MESSAGE);
        var claim = await SyntheticConfirmRequests.ClaimAsync(claimStore);

        claim.Outcome.Should().Be(ConfirmTokenClaimKind.NotFound);
        ShouldInsertOnlyTheTokenEntity(issueHandler, ACCOUNT_PATH);
        ShouldReadOnlyTheClaimedTokenEntity(claimHandler, ACCOUNT_PATH);
        ShouldSendEveryRequestTo(issueHandler, DEVELOPMENT_TABLE_AUTHORITY);
        ShouldSendEveryRequestTo(claimHandler, DEVELOPMENT_TABLE_AUTHORITY);
    }

    // The identity path through the real SDK, with the production credential wrapper around a
    // successful synthetic token: every request carries the bearer token for the storage scope,
    // the store reads only the caller's minute and hour counters, once each, then posts one
    // transaction inserting only those two counters into the counter table, and sends no
    // create-table request.
    [Fact]
    public async Task Keyless_rate_limit_store_sends_bearer_authenticated_counter_requests_and_never_creates_the_table()
    {
        var handler = new MissingTableHandler();
        var token = SuccessfulToken();
        var store = CreateRateLimitStore(CreateBearerClient(handler, token), TableProvisioning.RequireExisting);

        var decision = await store.TryConsumeAsync(USER_HASH, FailOpenPolicy, CancellationToken.None);

        decision.StoreUnavailable.Should().BeTrue();
        handler.CreateTableRequests.Should().Be(0);
        ShouldReadBothCountersThenWriteBoth(handler, BearerTableAuthority, BEARER_ACCOUNT_PATH);
        ShouldSendEveryRequestTo(handler, BearerTableAuthority);
        handler.Authorizations.Should().NotBeEmpty().And.OnlyContain(a => a == BEARER_AUTHORIZATION);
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

        var issue = () => SyntheticConfirmRequests.IssueAsync(issueStore);
        await issue.Should().ThrowAsync<InvalidOperationException>().WithMessage(STORE_UNAVAILABLE_MESSAGE);
        var claim = await SyntheticConfirmRequests.ClaimAsync(claimStore);

        claim.Outcome.Should().Be(ConfirmTokenClaimKind.NotFound);
        ShouldInsertOnlyTheTokenEntity(issueHandler, BEARER_ACCOUNT_PATH);
        ShouldReadOnlyTheClaimedTokenEntity(claimHandler, BEARER_ACCOUNT_PATH);
        ShouldSendEveryRequestTo(issueHandler, BearerTableAuthority);
        ShouldSendEveryRequestTo(claimHandler, BearerTableAuthority);
        issueHandler.Authorizations.Concat(claimHandler.Authorizations)
            .Should().NotBeEmpty().And.OnlyContain(a => a == BEARER_AUTHORIZATION);
        token.RequestedScopes.Should().NotBeEmpty().And.OnlyContain(s => s == TableStorageCredential.StorageScope);
    }

    // As before AB#674, a connection-string store reads its table name from its options at first use, so a change
    // before then decides the table it creates.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_connection_string_store_creates_the_table_its_options_name_at_first_use(bool confirmStore)
    {
        var handler = new MissingTableHandler();
        string created;
        if (confirmStore)
        {
            var options = ConfirmOptionsNaming(OPTIONS_ONLY_TABLE);
            var store = CreateConfirmStore(CreateClient(handler), options, TableProvisioning.CreateIfMissing, tableName: null);
            options.Safety.Confirm.Storage.TableName = CONFIRM_TABLE;
            var issue = () => SyntheticConfirmRequests.IssueAsync(store);
            await issue.Should().ThrowAsync<InvalidOperationException>().WithMessage(STORE_UNAVAILABLE_MESSAGE);
            created = CONFIRM_TABLE;
        }
        else
        {
            var options = RateLimitOptionsNaming(OPTIONS_ONLY_TABLE);
            var store = CreateRateLimitStore(CreateClient(handler), options, TableProvisioning.CreateIfMissing, tableName: null);
            options.TableName = RATE_LIMIT_TABLE;
            var decision = await store.TryConsumeAsync(USER_HASH, FailOpenPolicy, CancellationToken.None);
            decision.StoreUnavailable.Should().BeTrue();
            created = RATE_LIMIT_TABLE;
        }

        handler.CreatedTables.Should().ContainSingle().Which.Should().Be(
            created, "the connection-string store reads the current table name at first use");
    }

    // A keyless store must be given the table name read with its client; a connection-string store is given none. Both
    // stores state the rule with the same shared message, which the runtime follows with the parameter name.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Each_store_rejects_a_table_name_that_does_not_match_its_provisioning(bool confirmStore, bool keyless)
    {
        var thrown = RejectionOf(confirmStore, keyless);

        thrown.ParamName.Should().Be(TABLE_NAME_PARAMETER);
        if (keyless)
            thrown.Should().BeOfType<ArgumentNullException>("a keyless store never falls back to its options' table name");
        else
            thrown.Should().BeOfType<ArgumentException>("a connection-string store reads its table name from its options");
        thrown.Message.Should().Be(RejectionOf(!confirmStore, keyless).Message);
        thrown.Message.Should().StartWith(keyless ? TableStorageConstraints.KeylessTableNameMissing : TableStorageConstraints.ConnectionStringTableNameGiven);
    }

    private ArgumentException RejectionOf(bool confirmStore, bool keyless)
    {
        var client = CreateClient(new MissingTableHandler());
        var provisioning = keyless ? TableProvisioning.RequireExisting : TableProvisioning.CreateIfMissing;
        Action create = confirmStore
            ? () => CreateConfirmStore(client, ConfirmOptionsNaming(CONFIRM_TABLE), provisioning, keyless ? null : CONFIRM_TABLE)
            : () => CreateRateLimitStore(client, RateLimitOptionsNaming(RATE_LIMIT_TABLE), provisioning, keyless ? null : RATE_LIMIT_TABLE);

        return create.Should().Throw<ArgumentException>().Which;
    }

    private static SyntheticTokenCredential SuccessfulToken() =>
        new(_ => new AccessToken(SyntheticTokenCredential.AccessTokenValue, DateTimeOffset.UtcNow.AddHours(1)));

    private TableServiceClient CreateBearerClient(MissingTableHandler handler, SyntheticTokenCredential token) =>
        new(new Uri(SyntheticTableEndpoints.Example), new TableStorageCredential(() => token), TransportOptions(handler));

    // One attempt and no jitter, so a failure ends the call at once; a fixed clock, so the row keys are known. A keyless
    // store (RequireExisting) is given its table name with its client while its options name another table, so every
    // request reaching the expected table shows it uses the name it was given; a connection-string store reads the
    // name from its options at first use.
    private static TableStorageRateLimitStore CreateRateLimitStore(TableServiceClient client, TableProvisioning provisioning)
    {
        var keyless = provisioning == TableProvisioning.RequireExisting;
        return CreateRateLimitStore(
            client,
            RateLimitOptionsNaming(keyless ? OPTIONS_ONLY_TABLE : RATE_LIMIT_TABLE),
            provisioning,
            keyless ? RATE_LIMIT_TABLE : null);
    }

    private static TableStorageRateLimitStore CreateRateLimitStore(
        TableServiceClient client, RateLimitOptions options, TableProvisioning provisioning, string? tableName) =>
        new(
            client,
            new FixedOptionsMonitor<RateLimitOptions>(options),
            NullLogger<TableStorageRateLimitStore>.Instance,
            new FakeTimeProvider(RequestTime),
            provisioning,
            tableName);

    private static RateLimitOptions RateLimitOptionsNaming(string table) => new()
    {
        TableName = table,
        RetryAttempts = SyntheticRateLimitPolicies.SingleAttempt,
        JitterMaxMs = SyntheticRateLimitPolicies.NoJitterMs,
    };

    private TableStorageConfirmationTokenStore CreateConfirmStore(MissingTableHandler handler, TableProvisioning provisioning) =>
        CreateConfirmStore(CreateClient(handler), provisioning);

    private static TableStorageConfirmationTokenStore CreateConfirmStore(TableServiceClient client, TableProvisioning provisioning)
    {
        var keyless = provisioning == TableProvisioning.RequireExisting;
        return CreateConfirmStore(
            client,
            ConfirmOptionsNaming(keyless ? OPTIONS_ONLY_TABLE : CONFIRM_TABLE),
            provisioning,
            keyless ? CONFIRM_TABLE : null);
    }

    private static TableStorageConfirmationTokenStore CreateConfirmStore(
        TableServiceClient client, AiOptions options, TableProvisioning provisioning, string? tableName) =>
        new(
            client,
            new FixedOptionsMonitor<AiOptions>(options),
            TimeProvider.System,
            NullLogger<TableStorageConfirmationTokenStore>.Instance,
            provisioning,
            tableName);

    private static AiOptions ConfirmOptionsNaming(string table)
    {
        var options = new AiOptions();
        options.Safety.Confirm.Storage.TableName = table;
        return options;
    }

    private TableServiceClient CreateClient(MissingTableHandler handler) =>
        new(SyntheticStorageConnection.DevelopmentStorage, TransportOptions(handler));

    private TableClientOptions TransportOptions(MissingTableHandler handler)
    {
        var transport = new HttpClientTransport(new HttpClient(handler));
        transports.Add(transport);
        var options = new TableClientOptions { Transport = transport };
        options.Retry.MaxRetries = 0;
        return options;
    }

    private sealed class MissingTableHandler : HttpMessageHandler
    {
        private const string ERROR_CODE_HEADER = "x-ms-error-code";
        private const string SUBREQUEST_LINE_SUFFIX = " HTTP/1.1";
        private const char LINE_FEED = '\n';
        private const char CARRIAGE_RETURN = '\r';
        private const char SPACE = ' ';
        private const char JSON_OBJECT_START = '{';

        // A create-table request posts the new table's name as this property of a JSON object.
        private const string TABLE_NAME_PROPERTY = "TableName";
        private const string BODY =
            "{\"odata.error\":{\"code\":\"" + TableStoreFailures.TableNotFoundErrorCode +
            "\",\"message\":{\"lang\":\"en-US\",\"value\":\"" + TableStoreFailures.TableNotFoundMessage + "\"}}}";

        private readonly ConcurrentQueue<(HttpMethod Method, string Path)> requests = new();
        private readonly ConcurrentQueue<string> authorities = new();
        private readonly ConcurrentQueue<IReadOnlyList<BatchOperation>> batches = new();
        private readonly ConcurrentQueue<EntityKeys> inserts = new();
        private readonly ConcurrentQueue<string?> authorizations = new();
        private readonly ConcurrentQueue<string?> createdTables = new();

        // Every response the stub returns. The SDK does not dispose all of them (a 404 entity read is inspected and
        // discarded), so the handler owns them and disposes them with itself, after the test has finished its calls.
        private readonly ConcurrentQueue<HttpResponseMessage> responses = new();

        public IReadOnlyCollection<(HttpMethod Method, string Path)> Requests => requests;

        // The table name each create-table request asked for; null when its body names none.
        public IReadOnlyCollection<string?> CreatedTables => createdTables;

        // The scheme, host and port each request was sent to (a scheme's default port is omitted).
        public IReadOnlyCollection<string> Authorities => authorities;

        // Every posted transaction, each as its own list of operations.
        public IReadOnlyCollection<IReadOnlyList<BatchOperation>> Batches => batches;

        // The keys of every entity posted outside a transaction (a single-entity insert).
        public IReadOnlyCollection<EntityKeys> Inserts => inserts;

        public IReadOnlyCollection<string?> Authorizations => authorizations;

        public int CreateTableRequests => requests.Count(r =>
            r.Method == HttpMethod.Post && r.Path.EndsWith(TABLES_RESOURCE, StringComparison.OrdinalIgnoreCase));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            requests.Enqueue((request.Method, path));
            authorities.Enqueue(request.RequestUri.GetLeftPart(UriPartial.Authority));
            authorizations.Enqueue(request.Headers.Authorization?.ToString());
            if (request.Method == HttpMethod.Post && path.EndsWith(BATCH_RESOURCE, StringComparison.Ordinal))
                await RecordBatchAsync(request.Content!, cancellationToken);
            else if (request.Method == HttpMethod.Post && path.EndsWith(TABLES_RESOURCE, StringComparison.OrdinalIgnoreCase))
                await RecordCreatedTableAsync(request.Content!, cancellationToken);
            else if (request.Method == HttpMethod.Post)
                await RecordInsertAsync(request.Content!, cancellationToken);

            var response = new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent(BODY, Encoding.UTF8, MediaTypeNames.Application.Json),
                RequestMessage = request,
            };
            response.Headers.Add(ERROR_CODE_HEADER, TableStoreFailures.TableNotFoundErrorCode);
            responses.Enqueue(response);
            return response;
        }

        // Disposing a response the SDK has already disposed is a no-op.
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                while (responses.TryDequeue(out var response))
                    response.Dispose();
            }

            base.Dispose(disposing);
        }

        // A transaction is a multipart body in which each operation starts with a request line,
        // "<method> <absolute URI> HTTP/1.1", followed by its headers and, for an insert, the entity as
        // one line of JSON whose keys are recorded with the operation. The operation's target is its URI
        // without the query: scheme, host, port and path.
        private async Task RecordBatchAsync(HttpContent content, CancellationToken cancellationToken)
        {
            var body = await content.ReadAsStringAsync(cancellationToken);
            var operations = new List<BatchOperation>();
            var awaitingEntity = false;
            foreach (var line in body.Split(LINE_FEED).Select(l => l.TrimEnd(CARRIAGE_RETURN)))
            {
                if (line.EndsWith(SUBREQUEST_LINE_SUFFIX, StringComparison.Ordinal))
                {
                    var parts = line.Split(SPACE);
                    operations.Add(new BatchOperation(
                        new HttpMethod(parts[0]), new Uri(parts[1]).GetLeftPart(UriPartial.Path), null, null));
                    awaitingEntity = true;
                }
                else if (awaitingEntity && line.StartsWith(JSON_OBJECT_START))
                {
                    using var entity = JsonDocument.Parse(line);
                    operations[^1] = operations[^1] with
                    {
                        PartitionKey = StringProperty(entity.RootElement, nameof(ITableEntity.PartitionKey)),
                        RowKey = StringProperty(entity.RootElement, nameof(ITableEntity.RowKey)),
                    };
                    awaitingEntity = false;
                }
            }

            batches.Enqueue(operations);
        }

        private async Task RecordCreatedTableAsync(HttpContent content, CancellationToken cancellationToken)
        {
            using var table = JsonDocument.Parse(await content.ReadAsStringAsync(cancellationToken));
            createdTables.Enqueue(StringProperty(table.RootElement, TABLE_NAME_PROPERTY));
        }

        private async Task RecordInsertAsync(HttpContent content, CancellationToken cancellationToken)
        {
            using var entity = JsonDocument.Parse(await content.ReadAsStringAsync(cancellationToken));
            inserts.Enqueue(new EntityKeys(
                StringProperty(entity.RootElement, nameof(ITableEntity.PartitionKey)),
                StringProperty(entity.RootElement, nameof(ITableEntity.RowKey))));
        }

        private static string? StringProperty(JsonElement entity, string name) =>
            entity.TryGetProperty(name, out var value) ? value.GetString() : null;
    }

    // One operation of a posted transaction; the keys are null when the operation carries no entity.
    private sealed record BatchOperation(HttpMethod Method, string Target, string? PartitionKey, string? RowKey);

    // The keys of an entity posted on its own; null when the posted entity lacks the key.
    private sealed record EntityKeys(string? PartitionKey, string? RowKey);

    private sealed class FixedOptionsMonitor<TOptions>(TOptions value) : IOptionsMonitor<TOptions>
    {
        public TOptions CurrentValue => value;

        public TOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<TOptions, string?> listener) => null;
    }
}
