using System.Collections.Concurrent;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Abstractions;
using RajFinancial.Api.Services.Ai.Citation;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Services.Ai;

/// <summary>
/// Default <see cref="IChatClientFactory"/> implementation. Dispatches to a registered
/// <see cref="IChatClientProvider"/> for the requested <see cref="AiProviderId"/> and
/// caches the resulting <see cref="IChatClient"/> for the lifetime of the factory.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lifetime:</b> Singleton. Cached <see cref="IChatClient"/> instances are disposed
/// when the factory is disposed (i.e., on host shutdown).
/// </para>
/// <para>
/// <b>Concurrency:</b> The cache stores <see cref="Lazy{T}"/> entries with
/// <see cref="LazyThreadSafetyMode.ExecutionAndPublication"/>, so
/// <see cref="IChatClientProvider.CreateClient"/> is invoked at most once per provider id
/// even under concurrent first access — matching the contract on
/// <see cref="IChatClientProvider.CreateClient"/>. A client created concurrently with
/// <see cref="Dispose"/> is detected post-publication and disposed immediately so no
/// <see cref="IChatClient"/> ever leaks past factory teardown.
/// </para>
/// <para>
/// <b>Security (OWASP A04 / A09):</b> The factory never resolves API keys, and never logs
/// secret or sensitive configuration values. It logs only non-secret diagnostic values —
/// provider id and model name — both already public configuration.
/// </para>
/// </remarks>
internal sealed partial class ChatClientFactory : IChatClientFactory, IDisposable
{
    // Each round is one more paid provider call that carries the earlier tool results again, and the
    // library allows 40. A question needs a total and a few list pages; on the last call the model is
    // offered no tools, so it has to answer.
    internal const int MAX_TOOL_ROUNDS_PER_REQUEST = 5;

    // One answer of the model can ask for any number of calls, and each one reads data. A question
    // needs a total and a list page or two; a call above the limit is answered without running it.
    internal const int MAX_TOOL_CALLS_PER_ROUND = 3;

    private static readonly string TooManyToolCallsResult =
        $"Not run: too many tool calls at once. Call at most {MAX_TOOL_CALLS_PER_ROUND} tools at a time.";

    private readonly AiOptions _options;
    private readonly IOptionsMonitor<AiOptions> _optionsMonitor;
    private readonly IReadOnlyDictionary<AiProviderId, IChatClientProvider> _providers;
    private readonly IAiToolRegistry _toolRegistry;
    private readonly IAiProviderCapabilities _capabilities;
    private readonly IAiRequestContextAccessor _requestContextAccessor;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ConcurrentDictionary<(AiProviderId, AiCapabilityProfile), Lazy<IChatClient>> _clients = new();
    private readonly object _gate = new();
    private readonly ILogger<ChatClientFactory> _logger;
    private int _disposedFlag;

    private bool IsDisposed => Volatile.Read(ref _disposedFlag) != 0;

    public ChatClientFactory(
        IOptions<AiOptions> options,
        IOptionsMonitor<AiOptions> optionsMonitor,
        IEnumerable<IChatClientProvider> providers,
        IAiToolRegistry toolRegistry,
        IAiProviderCapabilities capabilities,
        IAiRequestContextAccessor requestContextAccessor,
        ILoggerFactory loggerFactory,
        ILogger<ChatClientFactory> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(toolRegistry);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(requestContextAccessor);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ArgumentNullException.ThrowIfNull(logger);

        // Read through the monitor: its value is the one startup validation, or the latest configuration reload,
        // validated. IOptions<T> keeps a separate cache that binds and validates a second copy when its Value is first read,
        // so the options parameter is not read; it stays so the constructor and its direct callers are unchanged.
        // The factory keeps this value for its lifetime and caches the clients it builds from its provider
        // settings, so reloads after the first Ask do not change them; the citation layer reads the monitor's
        // current safety settings on each request.
        _options = optionsMonitor.CurrentValue
            ?? throw new InvalidOperationException("AiOptions is null. Ensure AddRajFinancialAi(...) is called during startup.");
        _optionsMonitor = optionsMonitor;
        _toolRegistry = toolRegistry;
        _capabilities = capabilities;
        _requestContextAccessor = requestContextAccessor;
        _loggerFactory = loggerFactory;
        _logger = logger;

        // Materialize providers into a dictionary once. Duplicate provider ids are rejected
        // (see ctor below) — there is no last-registration-wins fallback.
        var byId = new Dictionary<AiProviderId, IChatClientProvider>();
        foreach (var provider in providers)
        {
            if (byId.ContainsKey(provider.Id))
            {
                throw new InvalidOperationException(
                    $"Multiple IChatClientProvider implementations registered for {provider.Id}. " +
                    "Only one provider per AiProviderId is allowed.");
            }

            byId[provider.Id] = provider;
        }

        _providers = byId;
    }

    public IChatClient GetClient() => GetClient(_options.DefaultProvider, AiCapabilityProfile.Chat);

    public IChatClient GetClient(AiCapabilityProfile profile) => GetClient(_options.DefaultProvider, profile);

    public IChatClient GetClient(AiProviderId providerId) => GetClient(providerId, AiCapabilityProfile.Chat);

    public IChatClient GetClient(AiProviderId providerId, AiCapabilityProfile profile)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        if (_options.Providers is null)
        {
            LogProviderConfigMissing(providerId);
            throw new InvalidOperationException(
                $"{AiOptions.SectionName}:Providers is not configured. " +
                $"Add an entry under {AiOptions.SectionName}:Providers:{providerId}.");
        }

        if (!_options.Providers.TryGetValue(providerId, out var providerOptions) || providerOptions is null)
        {
            LogProviderConfigMissing(providerId);
            throw new InvalidOperationException(
                $"No configuration found for AI provider '{providerId}'. " +
                $"Add an entry under {AiOptions.SectionName}:Providers:{providerId}.");
        }

        if (!_providers.TryGetValue(providerId, out var provider))
        {
            LogProviderImplMissing(providerId);
            throw new InvalidOperationException(
                $"No IChatClientProvider implementation is registered for AI provider '{providerId}'. " +
                "Ensure the provider's adapter package is wired in DI.");
        }

        // Cheap precondition check (no allocation) — surfaces missing VisionModel
        // configuration on every call, including cache hits, without paying for an
        // AiProviderOptions clone on the hot path.
        AiProviderOptionsResolver.EnsureSupports(providerId, providerOptions, profile);

        var cacheKey = (providerId, profile);

        // Fast path: client already created and published, no synchronization needed.
        if (_clients.TryGetValue(cacheKey, out var existing) && existing.IsValueCreated)
        {
            return existing.Value;
        }

        // Slow path: only now resolve effective options (vision allocates a clone with
        // Model swapped to VisionModel) — paid once per (provider, profile) pair.
        // Resolve still re-validates as defense-in-depth.
        var effectiveOptions = AiProviderOptionsResolver.Resolve(providerId, providerOptions, profile);

        // Slow path: creation is serialized against Dispose so a client can never be
        // published into _clients after Dispose has drained. Lazy<T>(ExecutionAndPublication)
        // additionally guarantees CreateClient is invoked at most once per cache key —
        // matching the contract on IChatClientProvider.CreateClient.
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            var lazy = _clients.GetOrAdd(
                cacheKey,
                key => new Lazy<IChatClient>(
                    () => BuildPipeline(key.Item1, provider, effectiveOptions),
                    LazyThreadSafetyMode.ExecutionAndPublication));

            try
            {
                return lazy.Value;
            }
            catch
            {
                // Lazy keeps its exception: drop it so the next call builds again.
                _clients.TryRemove(cacheKey, out _);
                throw;
            }
        }
    }

    private IChatClient BuildPipeline(AiProviderId id, IChatClientProvider provider, AiProviderOptions providerOptions)
    {
        var client = provider.CreateClient(providerOptions);
        if (client is null)
        {
            throw new InvalidOperationException(
                $"IChatClientProvider for '{id}' returned a null IChatClient.");
        }

        try
        {
            return Decorate(id, client, providerOptions);
        }
        catch
        {
            // Nothing else holds the provider's client yet.
            client.Dispose();
            throw;
        }
    }

    private IChatClient Decorate(AiProviderId id, IChatClient client, AiProviderOptions providerOptions)
    {
        // B2 AC2 (AB#649): install the capability-enforcing decorator
        // UNCONDITIONALLY (NOT gated on registry). A caller can supply
        // tools on the ChatOptions request directly even when the
        // registry is empty; gating the decorator on registry-non-empty
        // would leave AC2 bypassable at the very provider boundary it
        // protects.
        //
        // Composition order is load-bearing: ChatClientBuilder.Build()
        // wires handlers in reverse registration order, so first .Use(...)
        // = outermost. Capability OUTERMOST (per v3 blocker #2) so
        // streaming + tools + Unavailable produces the precise
        // AI_PROVIDER_LACKS_STRUCTURED_OUTPUT diagnostic instead of being
        // masked by the streaming gate. Citation immediately inside.
        var builder = new ChatClientBuilder(client)
            .Use(inner => new CapabilityEnforcingChatClient(
                inner,
                id,
                _capabilities,
                providerOptions.Model,
                _loggerFactory.CreateLogger<CapabilityEnforcingChatClient>()))
            .Use(inner => new CitationValidatingChatClient(
                inner,
                id,
                _requestContextAccessor,
                providerOptions.Model,
                _optionsMonitor,
                _capabilities,
                _loggerFactory.CreateLogger<CitationValidatingChatClient>()));

        // FunctionInvokingChatClient stays registry-gated — no point
        // installing the function-invocation pipeline if no tools are
        // registered to call.
        if (!_toolRegistry.IsEmpty)
        {
            // V5 spike-verified: install a custom FunctionInvoker so the
            // request-scoped IServiceProvider (captured on the singleton
            // accessor by AiRequestContextMiddleware) flows into
            // AIFunctionArguments.Services. Calling
            // ctx.Function.InvokeAsync(ctx.Arguments, ct) bypasses the
            // default invoker which substitutes its own synthetic SP
            // and would otherwise discard our scope assignment.
            var accessor = _requestContextAccessor;
            builder = builder.UseFunctionInvocation(loggerFactory: null, configure: fic =>
            {
                fic.MaximumIterationsPerRequest = MAX_TOOL_ROUNDS_PER_REQUEST;
                fic.FunctionInvoker = async (ctx, ct) =>
                {
                    // The position of the call in the model's answer, counted from 0, also when the
                    // calls run concurrently.
                    if (ctx.FunctionCallIndex >= MAX_TOOL_CALLS_PER_ROUND)
                    {
                        // One line for each answer, however many calls it asks for.
                        if (ctx.FunctionCallIndex == MAX_TOOL_CALLS_PER_ROUND)
                        {
                            LogToolCallRefused();
                        }

                        return TooManyToolCallsResult;
                    }

                    // Round-A3-rev2 (Copilot review): always overwrite
                    // ctx.Arguments.Services — including with null when no
                    // AI request context is active — so tool DI behavior is
                    // deterministic and fail-loud outside the AI request
                    // pipeline. If FunctionInvokingChatClient (or a future
                    // M.E.AI release) ever pre-populates Services with a
                    // synthetic/stale provider, this assignment ensures
                    // tools still observe the request scope (or none).
                    ctx.Arguments.Services = accessor.Current?.RequestScope;
                    return await ctx.Function.InvokeAsync(ctx.Arguments, ct).ConfigureAwait(false);
                };
            });
            LogToolCallingEnabled(id, _toolRegistry.Count);
        }

        var built = builder.Build();
        // Outermost decorator: tag the per-request activity with the deployment name.
        // Layered after Build so it sees the same Activity.Current the consumer creates.
        var tagged = new DeploymentTaggingChatClient(built, providerOptions.Model);
        LogProviderClientCreated(id, providerOptions.Model);
        return tagged;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        // Block until any in-flight creation finishes, then dispose every cached client.
        // Anything entering GetClient after the flag flip throws ObjectDisposedException
        // before publishing a Lazy entry, so the cache cannot grow after this point.
        lock (_gate)
        {
            foreach (var kvp in _clients)
            {
                if (!kvp.Value.IsValueCreated)
                {
                    continue;
                }

                try
                {
                    kvp.Value.Value.Dispose();
                }
                catch (Exception ex)
                {
                    LogProviderClientDisposeFailed(ex, kvp.Key.Item1, kvp.Key.Item2);
                }
            }

            _clients.Clear();
        }
    }
}
