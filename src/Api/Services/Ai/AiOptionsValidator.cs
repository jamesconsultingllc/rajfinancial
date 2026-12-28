using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Services.Ai;

/// <summary>
/// Shape-validation for <see cref="AiOptions"/>. Wired into
/// <c>services.AddOptions&lt;AiOptions&gt;().ValidateOnStart()</c> so misconfiguration fails
/// host startup rather than first AI call.
/// </summary>
/// <remarks>
/// <para>
/// This validator deliberately checks <b>shape only</b>:
/// </para>
/// <list type="bullet">
///   <item><description><see cref="AiOptions.Providers"/> non-empty.</description></item>
///   <item><description><see cref="AiOptions.DefaultProvider"/> is a key in
///   <see cref="AiOptions.Providers"/>.</description></item>
///   <item><description>Each configured provider has a non-empty
///   <see cref="AiProviderOptions.Model"/>.</description></item>
///   <item><description>Providers in <see cref="ProvidersRequiringApiKey"/> have a non-empty
///   <see cref="AiProviderOptions.ApiKeyEnvVar"/>. Keyless providers (Ollama local daemon,
///   Foundry Managed Identity) leave it null.</description></item>
/// </list>
/// <para>
/// Provider-implementation availability (i.e., is an <c>IChatClientProvider</c> registered
/// for the configured id?) is intentionally <b>not</b> checked here — that's the factory's
/// responsibility at <c>GetClient</c> time. Splitting the concerns lets a partial deploy
/// (config-only or impl-only) fail with a precise, actionable error at the right layer.
/// </para>
/// <para>
/// <b>Security (OWASP A05):</b> Misconfiguration is a security failure. Failing fast at
/// startup prevents a deploy from running with an unvalidated AI surface.
/// </para>
/// </remarks>
internal sealed partial class AiOptionsValidator(IHostEnvironment env) : IValidateOptions<AiOptions>
{
    private readonly IHostEnvironment _env = env;

    // AB#674: the confirm store's token-file check reads the variable once, when this validator is created.
    private readonly TableStorageTokenExchangeStartupCheck tokenExchange = new();

    /// <summary>
    /// Providers that authenticate via a static API key read from an environment variable
    /// and therefore require <see cref="AiProviderOptions.ApiKeyEnvVar"/> to be set. Keyless
    /// providers (local Ollama, Azure AI Foundry Managed Identity) are intentionally absent.
    /// </summary>
    /// <remarks>
    /// Single source of truth for the "needs an API key env var" rule. Add a provider id
    /// here when it authenticates via env-var-resolved static key; leave it out when it
    /// authenticates via local daemon / Managed Identity / OIDC.
    /// </remarks>
    private static readonly HashSet<AiProviderId> ProvidersRequiringApiKey =
    [
        AiProviderId.Anthropic,
    ];

    [GeneratedRegex("^" + TableStorageAuthenticationRules.TableNamePattern + "$")]
    private static partial Regex AzureTableNameRegex();

    private const string CONFIRM_STORAGE_PREFIX =
        AiOptions.SectionName + ":" + AiSafetyOptions.SectionName + ":" + AiConfirmOptions.SectionName + ":" +
        nameof(AiConfirmOptions.Storage);

    /// <summary>Configuration key of <see cref="AiConfirmStorageOptions.Authentication"/>.</summary>
    internal const string ConfirmStorageAuthenticationKey =
        CONFIRM_STORAGE_PREFIX + ":" + nameof(AiConfirmStorageOptions.Authentication);

    /// <summary>Configuration key of <see cref="AiConfirmStorageOptions.TableServiceUri"/>.</summary>
    internal const string ConfirmStorageTableServiceUriKey =
        CONFIRM_STORAGE_PREFIX + ":" + nameof(AiConfirmStorageOptions.TableServiceUri);

    public ValidateOptionsResult Validate(string? name, AiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        // Treat a null Providers dictionary (e.g. config explicitly sets "Ai:Providers": null)
        // as "no providers configured" so we surface an actionable validation failure rather
        // than throwing NullReferenceException during ValidateOnStart.
        var providers = options.Providers;

        if (providers is null)
        {
            failures.Add($"{AiOptions.SectionName}:Providers is required.");
        }
        else if (providers.Count == 0)
        {
            failures.Add($"{AiOptions.SectionName}:Providers must contain at least one provider entry.");
        }
        else if (!providers.ContainsKey(options.DefaultProvider))
        {
            failures.Add(
                $"{AiOptions.SectionName}:DefaultProvider is '{options.DefaultProvider}' but no entry " +
                $"with that key exists in {AiOptions.SectionName}:Providers.");
        }

        foreach (var (id, provider) in providers ?? Enumerable.Empty<KeyValuePair<AiProviderId, AiProviderOptions>>())
        {
            if (provider is null)
            {
                failures.Add($"{AiOptions.SectionName}:Providers:{id} is null.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(provider.Model))
            {
                failures.Add($"{AiOptions.SectionName}:Providers:{id}:Model is required.");
            }

            if (ProvidersRequiringApiKey.Contains(id) && string.IsNullOrWhiteSpace(provider.ApiKeyEnvVar))
            {
                failures.Add(
                    $"{AiOptions.SectionName}:Providers:{id}:ApiKeyEnvVar is required " +
                    $"(provider '{id}' authenticates via a static API key).");
            }

            ValidateCapabilityRow(id, provider, options.ProviderCapabilities, failures);
            ValidateVisionModel(id, provider, options.ProviderCapabilities, failures);
        }

        ValidateSafetyOptions(options.Safety, failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateCapabilityRow(
        AiProviderId id,
        AiProviderOptions provider,
        IReadOnlyDictionary<AiProviderId, List<AiProviderCapabilityRow>>? matrix,
        List<string> failures)
    {
        // Treat a fully-null matrix as "missing" rather than throwing NRE during
        // ValidateOnStart — the binder may bind Ai:ProviderCapabilities to null when
        // the section is absent, mirroring the null-handling we apply for Providers.
        if (matrix is null || !matrix.TryGetValue(id, out var rows) || rows is null || rows.Count == 0)
        {
            failures.Add(
                $"{AiOptions.SectionName}:ProviderCapabilities:{id} is required (B2 AC2 fail-closed). " +
                $"Add a row with Model='{provider.Model}' and an explicit StructuredOutputMode.");
            return;
        }

        // Exact-model match wins; only fall back to the wildcard '*' row if no
        // exact-model row exists. Mirrors AiProviderCapabilities.GetStructuredOutputMode
        // so a wildcard row ordered before an exact row cannot mask validation.
        var match = rows.FirstOrDefault(r =>
                string.Equals(r?.Model, provider.Model, StringComparison.Ordinal))
            ?? rows.FirstOrDefault(r => string.Equals(r?.Model, "*", StringComparison.Ordinal));

        if (match is null)
        {
            failures.Add(
                $"{AiOptions.SectionName}:ProviderCapabilities:{id} has no row matching Model='{provider.Model}' " +
                "and no wildcard '*' row. B2 fails closed: every configured (provider, model) MUST declare a capability.");
            return;
        }

        if (match.StructuredOutputMode == AiStructuredOutputMode.Unknown)
        {
            failures.Add(
                $"{AiOptions.SectionName}:ProviderCapabilities:{id} row for Model='{match.Model}' has " +
                "StructuredOutputMode=Unknown. Set one of: SchemaBoundStructuredOutput, " +
                "JsonModeWithValidationRetry, UnavailableForToolCalling.");
        }
    }

    /// <summary>
    /// When a provider declares <see cref="AiProviderOptions.VisionModel"/>, the
    /// capability matrix MUST contain a row matching that model (exact match, with
    /// wildcard fallback). The factory uses VisionModel as the deployment name for
    /// <see cref="AiCapabilityProfile.Vision"/>; if the capability matrix has no entry,
    /// the per-request capability decorator would fail closed at runtime — surface
    /// that misconfiguration at startup instead.
    /// </summary>
    private static void ValidateVisionModel(
        AiProviderId id,
        AiProviderOptions provider,
        IReadOnlyDictionary<AiProviderId, List<AiProviderCapabilityRow>>? matrix,
        List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(provider.VisionModel))
        {
            return;
        }

        if (matrix is null || !matrix.TryGetValue(id, out var rows) || rows is null || rows.Count == 0)
        {
            // Already flagged by ValidateCapabilityRow; don't double-report.
            return;
        }

        var match = rows.FirstOrDefault(r =>
                string.Equals(r?.Model, provider.VisionModel, StringComparison.Ordinal))
            ?? rows.FirstOrDefault(r => string.Equals(r?.Model, "*", StringComparison.Ordinal));

        if (match is null)
        {
            failures.Add(
                $"{AiOptions.SectionName}:Providers:{id}:VisionModel='{provider.VisionModel}' has no matching " +
                $"row in {AiOptions.SectionName}:ProviderCapabilities:{id} and no wildcard '*' row. " +
                "Add a capability row for the vision deployment.");
        }
    }

    private void ValidateSafetyOptions(AiSafetyOptions safety, List<string> failures)
    {
        if (safety is null)
        {
            failures.Add($"{AiOptions.SectionName}:{AiSafetyOptions.SectionName} is required.");
            return;
        }

        // Capped at AiSafetyOptions.CitationRetryBudgetMax so the safety.retry_attempt
        // activity tag has provably-small cardinality (see AiSafetyTelemetry.TagRetryAttempt).
        if (safety.CitationRetryBudget < 0 || safety.CitationRetryBudget > AiSafetyOptions.CitationRetryBudgetMax)
        {
            failures.Add(
                $"{AiOptions.SectionName}:{AiSafetyOptions.SectionName}:CitationRetryBudget must be in [0, {AiSafetyOptions.CitationRetryBudgetMax}]; " +
                $"got {safety.CitationRetryBudget}.");
        }

        if (safety.ConfirmTokenTtl <= TimeSpan.Zero)
        {
            failures.Add(
                $"{AiOptions.SectionName}:{AiSafetyOptions.SectionName}:ConfirmTokenTtl must be positive; " +
                $"got {safety.ConfirmTokenTtl}.");
        }

        ValidateConfirmOptions(safety.Confirm, failures);
    }

    private void ValidateConfirmOptions(AiConfirmOptions confirm, List<string> failures)
    {
        if (confirm is null)
        {
            failures.Add(
                $"{AiOptions.SectionName}:{AiSafetyOptions.SectionName}:{AiConfirmOptions.SectionName} is required.");
            return;
        }

        if (confirm.InFlightGrace <= TimeSpan.Zero)
        {
            failures.Add(
                $"{AiOptions.SectionName}:{AiSafetyOptions.SectionName}:{AiConfirmOptions.SectionName}:InFlightGrace " +
                $"must be positive; got {confirm.InFlightGrace}.");
        }

        if (confirm.CleanupRetention <= TimeSpan.Zero)
        {
            failures.Add(
                $"{AiOptions.SectionName}:{AiSafetyOptions.SectionName}:{AiConfirmOptions.SectionName}:CleanupRetention " +
                $"must be positive; got {confirm.CleanupRetention}.");
        }

        var storage = confirm.Storage;
        if (storage is null)
        {
            failures.Add(
                $"{AiOptions.SectionName}:{AiSafetyOptions.SectionName}:{AiConfirmOptions.SectionName}:Storage is required.");
            return;
        }

        // Deploy gate: every host must declare an explicit storage backend. Defaulting
        // to InMemory in production would silently scope confirm tokens to a single
        // worker instance, breaking the AC6 distributed-store invariant under scale-out.
        if (storage.Type == AiConfirmTokenStorageType.Unknown)
        {
            failures.Add(
                $"{AiOptions.SectionName}:{AiSafetyOptions.SectionName}:{AiConfirmOptions.SectionName}:Storage:Type " +
                "is required (B2 AC6 fail-closed). Set to InMemory (Development only) or Azure.");
            return;
        }

        // Deploy gate: in-memory store is local-only (per-worker AsyncLocal-equivalent
        // semantics). Allowing it outside Development would silently break AC6 the
        // moment Functions consumption plan scales to a second instance.
        if (storage.Type == AiConfirmTokenStorageType.InMemory && !_env.IsDevelopment())
        {
            failures.Add(
                $"{AiOptions.SectionName}:{AiSafetyOptions.SectionName}:{AiConfirmOptions.SectionName}:Storage:Type=InMemory " +
                $"is only permitted in Development; current environment is '{_env.EnvironmentName}'. " +
                "Use Type=Azure for non-Development hosts (AC6 distributed-store requirement).");
        }

        // The storage authentication settings are checked for every backend, so an explicitly
        // configured malformed, keyless or half-applied setting is never silently ignored (AB#674).
        TableStorageAuthenticationRules.Validate(
            storage.Authentication,
            storage.TableServiceUri,
            ConfirmStorageAuthenticationKey,
            ConfirmStorageTableServiceUriKey,
            _env,
            tokenExchange,
            failures);

        // Deploy gate: Azure backend requires a valid authentication setup (connection-string
        // name, or keyless endpoint) and a non-blank table name. Validating at startup surfaces
        // misconfiguration before the first confirm-token write rather than at runtime under load.
        if (storage.Type == AiConfirmTokenStorageType.Azure)
        {
            ValidateAzureStorage(storage, failures);
        }
    }

    private static void ValidateAzureStorage(AiConfirmStorageOptions storage, List<string> failures)
    {
        if (storage.Authentication == TableStorageAuthentication.ConnectionString)
        {
            if (string.IsNullOrWhiteSpace(storage.ConnectionStringName))
            {
                failures.Add(
                    $"{CONFIRM_STORAGE_PREFIX}:{nameof(AiConfirmStorageOptions.ConnectionStringName)} " +
                    "is required when Storage:Type=Azure (AC6).");
            }
        }
        else if (storage.Authentication == TableStorageAuthentication.SystemAssignedManagedIdentity
                 && !string.IsNullOrWhiteSpace(storage.ConnectionStringName))
        {
            // No key path may stay configured beside the keyless one: the store never reads it,
            // and leaving it set would hide which credential is actually in use.
            failures.Add(
                $"{CONFIRM_STORAGE_PREFIX}:{nameof(AiConfirmStorageOptions.ConnectionStringName)} must not be set when " +
                $"{ConfirmStorageAuthenticationKey}=" +
                $"{nameof(TableStorageAuthentication.SystemAssignedManagedIdentity)} (no connection-string or key fallback). " +
                TableStorageAuthenticationRules.ValueNotShown);
        }

        if (string.IsNullOrWhiteSpace(storage.TableName))
        {
            failures.Add(
                $"{CONFIRM_STORAGE_PREFIX}:{nameof(AiConfirmStorageOptions.TableName)} " +
                "is required when Storage:Type=Azure (AC6).");
        }
        // A keyless store keeps the name it was given, so that name must follow every Azure table naming rule through its
        // last character, the reserved name included; the connection-string check and message are unchanged from before
        // AB#674 (its $ also accepts a final line feed).
        else if (storage.Authentication == TableStorageAuthentication.SystemAssignedManagedIdentity)
        {
            if (!TableStorageAuthenticationRules.IsKeylessTableName(storage.TableName))
            {
                failures.Add(
                    $"{CONFIRM_STORAGE_PREFIX}:{nameof(AiConfirmStorageOptions.TableName)} " +
                    TableStorageAuthenticationRules.KeylessTableNameRule);
            }
        }
        else if (!AzureTableNameRegex().IsMatch(storage.TableName))
        {
            failures.Add(
                $"{CONFIRM_STORAGE_PREFIX}:{nameof(AiConfirmStorageOptions.TableName)} " +
                "must be 3-63 characters, start with a letter, and contain only letters and digits (Azure table naming rules).");
        }
    }
}
