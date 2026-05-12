using System.Diagnostics;
using System.Security.Claims;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;

/// <summary>
/// Composition root for AI safety synthetic tests (PR-E / AB#660). Wires the
/// minimum production graph the safety invariants need — context accessor,
/// in-memory confirm-token store with a deterministic <see cref="TimeProvider"/>,
/// confirmation-token issuer, options monitor — without touching the real
/// chat-client factory, provider DI, or HTTP host.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a custom host (not <c>AiServiceCollectionExtensions.AddRajFinancialAi</c>):</b>
/// the production extension binds <see cref="AiOptions"/> from
/// <c>IConfiguration</c>, registers the Anthropic adapter graph, and wires
/// validators that fail on missing provider credentials. Synthetic tests
/// don't touch those layers — wiring them just to throw away the chat client
/// would require populating multiple environment variables for every test.
/// </para>
/// <para>
/// <b>TimeProvider override discipline:</b> <see cref="FakeTimeProvider"/> is
/// registered <i>before</i> any consumer, so
/// <see cref="Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton{TService}"/>
/// in production registration would no-op (test fake wins). We don't actually
/// call the production extension here, but the registration order mirrors
/// the contract documented in <c>AiServiceCollectionExtensions</c>.
/// </para>
/// </remarks>
internal sealed class SyntheticAiHost : IDisposable
{
    private readonly ServiceProvider _services;

    private SyntheticAiHost(ServiceProvider services, FakeTimeProvider time)
    {
        _services = services;
        TimeProvider = time;
        Accessor = services.GetRequiredService<IAiRequestContextAccessor>();
        Store = services.GetRequiredService<IConfirmationTokenStore>();
        Issuer = services.GetRequiredService<IConfirmationTokenIssuer>();
    }

    internal IServiceProvider Services => _services;
    internal FakeTimeProvider TimeProvider { get; }
    internal IAiRequestContextAccessor Accessor { get; }
    internal IConfirmationTokenStore Store { get; }
    internal IConfirmationTokenIssuer Issuer { get; }

    /// <summary>Builds a host with default <see cref="AiOptions"/> and a
    /// <see cref="FakeTimeProvider"/> anchored at <paramref name="now"/>
    /// (default 2026-01-15T10:00:00Z).</summary>
    internal static SyntheticAiHost Create(
        DateTimeOffset? now = null,
        Action<AiOptions>? configure = null)
    {
        var time = new FakeTimeProvider(
            now ?? DateTimeOffset.Parse("2026-01-15T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

        var options = new AiOptions();
        // Synthetic tests use the in-memory store directly via DI; the
        // factory branch in production reads this option to pick a backend,
        // but here we register InMemoryConfirmationTokenStore concretely.
        options.Safety.Confirm.Storage.Type = AiConfirmTokenStorageType.InMemory;
        configure?.Invoke(options);

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(time);
        services.AddSingleton<IOptionsMonitor<AiOptions>>(new InlineOptionsMonitor<AiOptions>(options));
        services.AddSingleton<IAiRequestContextAccessor, AiRequestContextAccessor>();
        services.AddSingleton<IConfirmationTokenStore, InMemoryConfirmationTokenStore>();
        services.AddSingleton<IConfirmationTokenIssuer, ConfirmationTokenIssuer>();
        services.AddSingleton(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>),
            typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));

        var sp = services.BuildServiceProvider();
        return new SyntheticAiHost(sp, time);
    }

    /// <summary>
    /// Sets <see cref="IAiRequestContextAccessor.Current"/> to a fresh
    /// <see cref="AiRequestContext"/> built from <paramref name="principal"/>
    /// and a deterministic caller-subject hash. Returns a disposable scope
    /// that restores the prior context on dispose.
    /// </summary>
    internal SyntheticPrincipalScope SignIn(
        ClaimsPrincipal principal,
        string callerSubjectHash = "synthetic-caller-hash-32-chars-12345",
        Activity? requestActivity = null)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var ctx = new AiRequestContext(
            principal,
            callerSubjectHash,
            requestActivity,
            RequestScope: _services);
        return new SyntheticPrincipalScope(Accessor, ctx);
    }

    /// <summary>
    /// Builds an <see cref="AIFunctionArguments"/> populated with
    /// <see cref="SyntheticAiHost.Services"/> as <c>Services</c> (required by
    /// <see cref="Safety.SafetyAIFunction.ResolveRequestContext"/>'s fail-loud
    /// guard) plus any caller-supplied key/value pairs.
    /// </summary>
    internal AIFunctionArguments CreateArguments(params (string Key, object? Value)[] kv)
    {
        var args = new AIFunctionArguments { Services = _services };
        foreach (var (k, v) in kv)
        {
            args[k] = v;
        }
        return args;
    }

    public void Dispose() => _services.Dispose();

    /// <summary>
    /// Trivial <see cref="IOptionsMonitor{T}"/> for tests. Mirrors the pattern
    /// already used in <c>CitationValidatingChatClientRetryTests.TestOptionsMonitor</c>.
    /// </summary>
    private sealed class InlineOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;
        public T Get(string? name) => CurrentValue;
        public IDisposable OnChange(Action<T, string?> listener) => SyntheticHostNoopDisposable.Instance;
    }
}

/// <summary>
/// Module-private no-op <see cref="IDisposable"/>. Lives outside
/// <see cref="SyntheticAiHost.InlineOptionsMonitor{T}"/> to dodge S2743
/// (a static field in a generic type is one-per-closed-type).
/// </summary>
file sealed class SyntheticHostNoopDisposable : IDisposable
{
    public static readonly SyntheticHostNoopDisposable Instance = new();
    public void Dispose() { }
}
