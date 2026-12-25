using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Mime;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using RajFinancial.Shared.HealthContract;

namespace RajFinancial.IntegrationTests.Support;

/// <summary>
/// Fixture that provides a shared <see cref="HttpClient"/> for integration tests.
/// Expects the Azure Functions host to already be running (locally via <c>func start</c>,
/// or a deployed endpoint in CI/CD). Does NOT auto-start the host.
/// </summary>
public class FunctionsHostFixture
{
    internal const string BaseUrlSetting = "FunctionsHost:BaseUrl";

    /// <summary>
    ///     Maximum number of characters of an HTTP response body included in diagnostic
    ///     messages when the fixture fails. Keeps failure messages readable without
    ///     flooding test output with full payloads.
    /// </summary>
    private const int MaxBodyPreviewLength = 500;

    /// <summary>
    ///     Paths for the in-proc health check endpoints exposed by
    ///     <c>HealthCheckFunction</c>. Centralised here so tests reference a single
    ///     constant rather than duplicating route literals.
    /// </summary>
    internal const string LivePath = "/api/health/live";

    internal const string ReadyPath = "/api/health/ready";
    internal const string ChecksProperty = "checks";
    internal const string NameProperty = "name";
    internal const string DataProperty = "data";
    private readonly Lazy<Task>? scenarioReadiness;

    public FunctionsHostFixture()
        : this(new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile("appsettings.local.json", optional: true)
            .AddEnvironmentVariables()
            .Build())
    {
    }

    internal FunctionsHostFixture(IConfiguration configuration, HttpMessageHandler? handler = null)
    {
        Configuration = configuration;
        BaseUrl = Configuration[BaseUrlSetting] ?? $"http://{LocalTestHost.Name}:{LocalTestHost.FunctionsPort}";
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var origin) ||
            (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps) ||
            origin.Port == 0 || origin.UserInfo.Length != 0 ||
            origin.PathAndQuery != "/" || origin.Fragment.Length != 0)
        {
            throw new InvalidOperationException($"{BaseUrlSetting} must be an HTTP or HTTPS origin.");
        }
        IsLocal = origin.Host is LocalTestHost.Name or LocalTestHost.Address;
        // Unsupported loopback forms must not enable unsigned auth or select deployed-dev cleanup.
        if (!IsLocal && (origin.IsLoopback || LocalTestHost.IsLocalAlias(origin.Host)))
        {
            throw new InvalidOperationException($"Unsupported loopback origin. Use {LocalTestHost.Name} or {LocalTestHost.Address} for local tests.");
        }

        if (Configuration[AskStubHost.PortSetting] is not null && IsLocalHttps(origin))
        {
            // The launcher binds IPv4. A separate ::1 listener can own the same port.
            origin = new UriBuilder(origin) { Host = IPAddress.Loopback.ToString() }.Uri;
        }

        // The origin guard wraps injected handlers too, and both clients share it, so local requests stay pinned to the target.
        var inner = handler ?? CreateHandler();
        HttpMessageHandler sharedHandler = IsLocal ? new LocalOriginHandler(origin, inner) : inner;
        Client = new HttpClient(sharedHandler) { BaseAddress = origin };
        JsonClient = new HttpClient(sharedHandler, disposeHandler: false)
        {
            BaseAddress = origin,
            DefaultRequestHeaders = { Accept = { new MediaTypeWithQualityHeaderValue(MediaTypeNames.Application.Json) } },
        };
    }

    private HttpClientHandler CreateHandler()
    {
        // Accept self-signed certificates issued by Azure Functions Core Tools (func start --useHttps).
        // This is scoped to localhost only — remote endpoints use real certificates.
        var handler = new HttpClientHandler();
        if (IsLocal)
        {
            handler.AllowAutoRedirect = false;
            handler.UseProxy = false;
            handler.ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        }

        return handler;
    }

    private FunctionsHostFixture(FunctionsHostFixture shared)
    {
        Configuration = shared.Configuration;
        BaseUrl = shared.BaseUrl;
        Client = shared.Client;
        JsonClient = shared.JsonClient;
        IsLocal = shared.IsLocal;
        scenarioReadiness = new Lazy<Task>(shared.EnsureHostIsRunningAsync);
    }

    internal FunctionsHostFixture ForEntityScenario() => new(this);

    /// <summary>
    /// Pre-configured HttpClient pointing at the Functions host. Sends no <c>Accept</c> header, so a
    /// deployed host answers in MemoryPack. Use <see cref="JsonClient"/> to read responses as JSON.
    /// </summary>
    public HttpClient Client { get; }

    /// <summary>
    /// Same host as <see cref="Client"/>, but asks for JSON on every request.
    /// </summary>
    public HttpClient JsonClient { get; }

    /// <summary>
    /// Application configuration (appsettings.json + environment).
    /// </summary>
    public IConfiguration Configuration { get; }

    /// <summary>
    /// The base URL of the running Functions host.
    /// </summary>
    public string BaseUrl { get; }

    /// <summary>
    /// Verifies the host is reachable. Throws a clear message if not.
    /// Called from the Reqnroll "Given the Functions host is running" step.
    /// </summary>
    public Task EnsureHostIsRunningAsync() => scenarioReadiness?.Value ?? ProbeHostAsync();

    private async Task ProbeHostAsync()
    {
        HttpResponseMessage? response = null;
        try
        {
            response = await Client.GetAsync(LivePath);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                var body = IsLocal ? null : await SafeReadBodyAsync(response);
                throw new InvalidOperationException(UnreachableMessage(response.StatusCode, body));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or SocketException)
        {
            throw new InvalidOperationException(UnreachableMessage(statusCode: null, body: null), IsLocal ? null : ex);
        }
        finally
        {
            response?.Dispose();
        }

        await VerifyAuthValidatorAsync();
    }

    /// <summary>
    ///     Calls <c>/api/health/ready</c> and — when the host runs in Development and exposes
    ///     per-check data — asserts that the configured JWT bearer validator matches the
    ///     expected mode (<c>unsigned_local</c> locally, <c>jwt</c> remote). Only remote runs skip the
    ///     identity assertion when per-check details aren't present (production payloads
    ///     omit the <c>checks</c> array entirely or omit the <c>data</c> field on each
    ///     check) so that production deployments still run the suite. If the ready
    ///     endpoint is reachable but returns a non-200 status, this method throws
    ///     <see cref="InvalidOperationException"/> with the status (and a remote-only body preview) so
    ///     readiness failures (unhealthy validator, missing config, database probe failure)
    ///     surface immediately instead of being masked by the first authenticated request.
    /// </summary>
    private async Task VerifyAuthValidatorAsync()
    {
        string? payload;
        HttpStatusCode statusCode;
        try
        {
            using var readyResponse = await Client.GetAsync(ReadyPath);
            statusCode = readyResponse.StatusCode;
            // Read the full body (not the truncated preview) so JsonDocument.Parse
            // succeeds even when the readiness payload grows past MaxBodyPreviewLength.
            payload = IsLocal && statusCode != HttpStatusCode.OK ? null : await SafeReadFullBodyAsync(readyResponse);
        }
        catch (Exception ex) when (IsLocal && ex is InvalidOperationException or ArgumentException)
        {
            throw new InvalidOperationException($"Local readiness response from {ReadyPath} could not be decoded.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or SocketException)
        {
            // EnsureHostIsRunningAsync already confirmed /api/health/live was reachable,
            // so failing on /api/health/ready here is almost certainly a routing, proxy,
            // or configuration issue — surface it instead of letting downstream tests
            // fail in less obvious ways.
            throw new InvalidOperationException(
                $"Functions host at {BaseUrl} was reachable on {LivePath} but {ReadyPath} failed. " +
                "This usually indicates a routing/proxy/config issue between /live and /ready.",
                IsLocal ? null : ex);
        }

        // /api/health/ready is Anonymous and returns 503 when any registered check
        // is unhealthy (e.g. AuthValidatorHealthCheck rejecting an empty
        // ValidAudiences list, or the database probe failing). Failing fast here
        // — instead of parsing the body and skipping — surfaces the underlying
        // readiness problem instead of letting the suite blow up on first request.
        if (statusCode != HttpStatusCode.OK)
        {
            var status = $"Functions host at {BaseUrl} returned {(int)statusCode} from {ReadyPath}.";
            throw new InvalidOperationException(IsLocal ? status : $"{status} Body: {TruncateForDiagnostics(payload) ?? "<empty>"}");
        }

        if (string.IsNullOrWhiteSpace(payload))
        {
            if (IsLocal)
                throw new InvalidOperationException("Local readiness did not return health checks.");
            return;
        }

        string? validatorName;
        bool foundAuthValidatorCheck = false;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (!doc.RootElement.TryGetProperty(ChecksProperty, out var checks) ||
                checks.ValueKind != JsonValueKind.Array)
            {
                // Local dev is expected to run in Development mode, which always emits
                // per-check details; a missing `checks` array there indicates a regression
                // in HealthCheckFunction.Ready. For remote/production payloads the checks
                // array is intentionally omitted, so we return silently.
                if (IsLocal)
                {
                    throw new InvalidOperationException(
                        $"Functions host at {BaseUrl} returned a 200 readiness payload without a `checks` array. " +
                        "Local runs are expected to be in Development mode and include per-check details.");
                }
                return;
            }

            validatorName = null;
            foreach (var check in checks.EnumerateArray())
            {
                if (!check.TryGetProperty(NameProperty, out var nameElem) ||
                    nameElem.GetString() != HealthCheckContract.AuthValidatorCheckName)
                {
                    continue;
                }

                foundAuthValidatorCheck = true;
                if (check.TryGetProperty(DataProperty, out var data) &&
                    data.ValueKind == JsonValueKind.Object &&
                    data.TryGetProperty(HealthCheckContract.AuthValidatorDataKey, out var validatorElem))
                {
                    validatorName = validatorElem.GetString();
                }
                break;
            }
        }
        catch (JsonException ex)
        {
            // /api/health/ready returned 200 but the body isn't valid JSON — the host
            // is almost certainly behind a broken proxy or misconfigured. Surface this
            // as a fail-fast so a confusing HTTP 200-but-unusable host doesn't propagate
            // into downstream test failures.
            var error = $"Functions host at {BaseUrl} returned a non-JSON 200 payload from {ReadyPath}.";
            if (IsLocal)
                throw new InvalidOperationException(error);
            throw new InvalidOperationException($"{error} Body (truncated): {TruncateForDiagnostics(payload)}", ex);
        }

        if (!foundAuthValidatorCheck)
        {
            throw new InvalidOperationException(
                $"Functions host at {BaseUrl} did not register the '{HealthCheckContract.AuthValidatorCheckName}' " +
                "health check. Ensure AuthValidatorHealthCheck is wired into HealthCheckRegistration and that the " +
                "host build includes Middleware/HealthCheck changes.");
        }

        // In Production, HealthCheckFunction.Ready omits per-check data fields by design,
        // so validatorName will be null here. That's expected and NOT a misconfiguration —
        // skip the identity assertion and rely on the separate config health check.
        if (validatorName is null && !IsLocal)
            return;

        var expected = IsLocal ? HealthCheckContract.AuthValidatorUnsignedLocal : HealthCheckContract.AuthValidatorJwt;
        if (!string.Equals(validatorName, expected, StringComparison.Ordinal))
        {
            var reported = IsLocal ? "an unexpected local validator" : $"{HealthCheckContract.AuthValidatorDataKey}='{validatorName}'";
            throw new InvalidOperationException(
                $"Functions host at {BaseUrl} reports {reported}, " +
                $"but integration tests expect '{expected}' (IsLocal={IsLocal}). " +
                (IsLocal
                    ? "Ensure AUTH__USE_UNSIGNED_LOCAL_VALIDATOR=true is set in src/Api/local.settings.json."
                    : "Deploy a build without AUTH__USE_UNSIGNED_LOCAL_VALIDATOR set."));
        }
    }

    private static async Task<string?> SafeReadBodyAsync(HttpResponseMessage response)
        => TruncateForDiagnostics(await SafeReadFullBodyAsync(response));

    /// <summary>
    ///     Reads the full response body without truncation. Returns <c>null</c> when the
    ///     body is empty/whitespace or the read failed for a transient network reason, so
    ///     callers can always treat a non-null value as the complete payload.
    /// </summary>
    private static async Task<string?> SafeReadFullBodyAsync(HttpResponseMessage response)
    {
        try
        {
            var content = await response.Content.ReadAsStringAsync();
            return string.IsNullOrWhiteSpace(content) ? null : content;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Caps a response body at <see cref="MaxBodyPreviewLength"/> characters so
    ///     failure diagnostics stay readable. Returns <c>null</c> when input is <c>null</c>.
    /// </summary>
    private static string? TruncateForDiagnostics(string? body)
        => body is null ? null : body[..Math.Min(body.Length, MaxBodyPreviewLength)];

    private string UnreachableMessage(HttpStatusCode? statusCode, string? body)
    {
        string prefix;
        if (statusCode is null)
        {
            prefix = $"Functions host is not reachable at {BaseUrl}. ";
        }
        else
        {
            var bodySuffix = body is null ? ". " : $" (body: {body}). ";
            prefix = $"Functions host at {BaseUrl} returned {(int)statusCode} {statusCode} from {LivePath}" + bodySuffix;
        }

        var remediation = IsLocal
            ? "Start it manually: cd src/Api && func start"
            : "Ensure the target environment is deployed and accessible.";

        return prefix + remediation;
    }

    /// <summary>
    /// Whether tests are running against a local Functions host (dev mode).
    /// When true, unsigned test JWTs are accepted. When false, real Entra ROPC tokens are required.
    /// </summary>
    public bool IsLocal { get; }

    internal static bool IsLocalHttps(Uri? address)
    {
        if (address is not { IsAbsoluteUri: true, Host: LocalTestHost.Name or LocalTestHost.Address, Port: > 0 })
            return false;

        // Match the launcher before Uri normalizes shortened IPs, omitted ports or dot segments.
        var origin = string.Create(CultureInfo.InvariantCulture, $"https://{address.Host}:{address.Port}");
        return address.OriginalString.Equals(origin, StringComparison.OrdinalIgnoreCase)
            || address.OriginalString.Equals(origin + "/", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class LocalOriginHandler(Uri origin, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            EnsureOrigin(request);
            return base.SendAsync(request, cancellationToken);
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            EnsureOrigin(request);
            return base.Send(request, cancellationToken);
        }

        private void EnsureOrigin(HttpRequestMessage request)
        {
            if (request.RequestUri is not { } uri || uri.Scheme != origin.Scheme || uri.Host != origin.Host ||
                uri.Port != origin.Port || uri.UserInfo.Length != 0 || request.Headers.Host is not null)
            {
                throw new InvalidOperationException("Local integration requests must use the configured Functions origin.");
            }
        }
    }
}

/// <summary>Recognize local aliases for refusal, not for granting local test privileges.</summary>
internal static class LocalTestHost
{
    internal const string Name = "localhost";
    internal const string Address = "127.0.0.1";
    /// <summary>The documented local SQL Server port, which isolated test stacks must not reuse.</summary>
    internal const string SqlPort = "1433";
    /// <summary>The documented local Functions host port, which isolated test stacks must not reuse.</summary>
    internal const string FunctionsPort = "7071";

    internal static bool IsLocalAlias(string host)
    {
        var name = host.TrimEnd('.');
        if (IPAddress.TryParse(name, out var ip))
        {
            // .NET treats only ::ffff:127.0.0.1 among IPv4-mapped addresses as loopback.
            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();
            return IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any);
        }

        return name.Length == 0 || name.Equals(Name, StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith("." + Name, StringComparison.OrdinalIgnoreCase);
    }
}
