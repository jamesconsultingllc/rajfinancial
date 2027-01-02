using AwesomeAssertions;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Tests.Services.Storage;
using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Tests.Services.Ai;

/// <summary>
/// AB#674 S1: <see cref="AiOptionsValidator"/> rules for the confirm-token store's
/// <c>Storage:Authentication</c> / <c>Storage:TableServiceUri</c> keys. Kept separate from
/// <c>AiOptionsValidatorTests</c> (owned by AB#681).
/// </summary>
[Collection(nameof(TokenExchangeVariableCollection))]
public sealed class AiConfirmStorageAuthenticationValidatorTests : IDisposable
{
    private const string KEYLESS_ENDPOINT = SyntheticTableEndpoints.Confirm;
    private const string SAS_MARKER_ENDPOINT = KEYLESS_ENDPOINT + SyntheticTableEndpoints.SasMarkerQuery;
    private const string MODEL_NAME = RequiredAiSettings.Model;

    // Startup rejects the keyless mode while the workload-identity token-file variable is set.
    private readonly TokenExchangeVariableScope tokenFile = TokenExchangeVariableScope.Clear();

    public void Dispose() => tokenFile.Dispose();

    [Fact]
    public void Keyless_mode_with_a_valid_endpoint_and_no_connection_name_passes()
    {
        var options = AzureOptions(TableStorageAuthentication.SystemAssignedManagedIdentity);
        options.Safety.Confirm.Storage.TableServiceUri = KEYLESS_ENDPOINT;

        var result = Validate(options);

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Keyless_mode_without_an_endpoint_fails()
    {
        var result = Validate(AzureOptions(TableStorageAuthentication.SystemAssignedManagedIdentity));

        result.Failures.Should().Contain(f =>
            f.StartsWith(StorageConfigurationKeys.ConfirmTableServiceUri, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(TableStorageAuthentication.SystemAssignedManagedIdentity, StubHostEnvironment.Production)]
    [InlineData(TableStorageAuthentication.SystemAssignedManagedIdentity, StubHostEnvironment.Development)]
    [InlineData(TableStorageAuthentication.ConnectionString, StubHostEnvironment.Production)]
    public void Failures_never_echo_configured_endpoint_or_connection_name(
        TableStorageAuthentication authentication,
        string environment)
    {
        var options = AzureOptions(authentication);
        options.Safety.Confirm.Storage.TableServiceUri = SAS_MARKER_ENDPOINT;
        options.Safety.Confirm.Storage.ConnectionStringName = SyntheticTokenCredential.InertMarker;

        var result = Validate(options, environment);

        result.Failures.Should().Contain(f =>
            f.StartsWith(StorageConfigurationKeys.ConfirmTableServiceUri, StringComparison.Ordinal));
        result.Failures.Should().NotContain(f =>
            f.Contains(SyntheticTokenCredential.InertMarker) || f.Contains(SyntheticTableEndpoints.SasSignatureParameter) || f.Contains(SyntheticTableEndpoints.ConfirmAccount));
    }

    [Fact]
    public void Keyless_mode_with_a_connection_string_name_fails_so_no_key_path_stays_configured()
    {
        var options = AzureOptions(TableStorageAuthentication.SystemAssignedManagedIdentity);
        options.Safety.Confirm.Storage.TableServiceUri = KEYLESS_ENDPOINT;
        options.Safety.Confirm.Storage.ConnectionStringName = SyntheticStorageConnection.DeployedConnectionName;

        var result = Validate(options);

        result.Failures.Should().Contain(f =>
            f.StartsWith(StorageConfigurationKeys.ConfirmConnectionStringName, StringComparison.Ordinal)
            && f.Contains("must not be set"));
    }

    [Fact]
    public void Keyless_mode_is_rejected_in_Development()
    {
        var options = AzureOptions(TableStorageAuthentication.SystemAssignedManagedIdentity);
        options.Safety.Confirm.Storage.TableServiceUri = KEYLESS_ENDPOINT;

        var result = Validate(options, StubHostEnvironment.Development);

        result.Failures.Should().Contain(f =>
            f.StartsWith(StorageConfigurationKeys.ConfirmAuthentication, StringComparison.Ordinal)
            && f.Contains(StubHostEnvironment.Development));
    }

    [Fact]
    public void Connection_string_mode_with_an_endpoint_is_rejected_as_a_half_switch()
    {
        var options = AzureOptions(TableStorageAuthentication.ConnectionString);
        options.Safety.Confirm.Storage.ConnectionStringName = SyntheticStorageConnection.DeployedConnectionName;
        options.Safety.Confirm.Storage.TableServiceUri = KEYLESS_ENDPOINT;

        var result = Validate(options);

        result.Failures.Should().Contain(f =>
            f.StartsWith(StorageConfigurationKeys.ConfirmTableServiceUri, StringComparison.Ordinal));
    }

    [Fact]
    public void Undefined_authentication_value_is_rejected_without_echoing_it()
    {
        var options = AzureOptions((TableStorageAuthentication)StorageAuthenticationModes.UndefinedNumber);
        options.Safety.Confirm.Storage.TableServiceUri = KEYLESS_ENDPOINT;

        var result = Validate(options);

        var failure = result.Failures.Should().ContainSingle(f =>
            f.StartsWith(StorageConfigurationKeys.ConfirmAuthentication, StringComparison.Ordinal)).Which;
        failure.Should().Contain(StorageValidationMessages.NotADefinedValue).And.NotContain(StorageAuthenticationModes.UndefinedNumberText);
    }

    [Fact]
    public void Connection_string_mode_keeps_the_existing_missing_name_message_verbatim()
    {
        var result = Validate(AzureOptions(TableStorageAuthentication.ConnectionString));

        result.Failures.Should().ContainSingle().Which.Should().Be(
            "Ai:Safety:Confirm:Storage:ConnectionStringName is required when Storage:Type=Azure (AC6).");
    }

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(
        AiOptions options,
        string environment = StubHostEnvironment.Production) =>
        new AiOptionsValidator(new StubHostEnvironment(environment)).Validate(name: null, options);

    private static AiOptions AzureOptions(TableStorageAuthentication authentication) => new()
    {
        DefaultProvider = AiProviderId.Anthropic,
        Providers = new Dictionary<AiProviderId, AiProviderOptions>
        {
            [AiProviderId.Anthropic] = new()
            {
                Model = MODEL_NAME,
                ApiKeyEnvVar = RequiredAiSettings.ApiKeyEnvironmentVariable,
            },
        },
        ProviderCapabilities = new Dictionary<AiProviderId, List<AiProviderCapabilityRow>>
        {
            [AiProviderId.Anthropic] =
            [
                new AiProviderCapabilityRow
                {
                    Model = MODEL_NAME,
                    StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput,
                },
            ],
        },
        Safety =
        {
            Confirm =
            {
                Storage =
                {
                    Type = AiConfirmTokenStorageType.Azure,
                    Authentication = authentication,
                },
            },
        },
    };
}
