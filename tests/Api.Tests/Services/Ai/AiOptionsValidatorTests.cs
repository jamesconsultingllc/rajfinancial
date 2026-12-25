using AwesomeAssertions;
using Microsoft.Extensions.Hosting;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai;

public class AiOptionsValidatorTests
{
    private sealed class StubEnvironment(string envName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = envName;
        public string ApplicationName { get; set; } = "RajFinancial.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private readonly AiOptionsValidator _validator =
        new(new StubEnvironment(Environments.Development));

    private static AiOptions ValidOptions() => new()
    {
        DefaultProvider = AiProviderId.Anthropic,
        Providers = new Dictionary<AiProviderId, AiProviderOptions>
        {
            [AiProviderId.Anthropic] = new()
            {
                Model = "claude-sonnet-4-5",
                ApiKeyEnvVar = "ANTHROPIC_API_KEY",
            },
        },
        ProviderCapabilities = new Dictionary<AiProviderId, List<AiProviderCapabilityRow>>
        {
            [AiProviderId.Anthropic] =
            [
                new AiProviderCapabilityRow
                {
                    Model = "claude-sonnet-4-5",
                    StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput,
                },
            ],
        },
        Safety =
        {
            Confirm =
            {
                Storage = { Type = AiConfirmTokenStorageType.InMemory },
            },
        },
    };

    [Fact]
    public void Validate_passes_when_options_are_valid()
    {
        var result = _validator.Validate(name: null, ValidOptions());

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_fails_when_providers_dictionary_is_empty()
    {
        var options = new AiOptions
        {
            DefaultProvider = AiProviderId.Anthropic,
            Providers = new Dictionary<AiProviderId, AiProviderOptions>(),
        };

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("Providers must contain at least one"));
    }

    [Fact]
    public void Validate_fails_when_default_provider_not_in_providers()
    {
        var options = new AiOptions
        {
            DefaultProvider = (AiProviderId)999,
            Providers = new Dictionary<AiProviderId, AiProviderOptions>
            {
                [AiProviderId.Anthropic] = new()
                {
                    Model = "claude-sonnet-4-5",
                    ApiKeyEnvVar = "ANTHROPIC_API_KEY",
                },
            },
        };

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("DefaultProvider"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Validate_fails_when_provider_model_is_blank(string? model)
    {
        var options = ValidOptions();
        options.Providers[AiProviderId.Anthropic].Model = model!;

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains(":Model is required"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Validate_fails_when_provider_apikeyenvvar_is_blank(string? envVar)
    {
        var options = ValidOptions();
        options.Providers[AiProviderId.Anthropic].ApiKeyEnvVar = envVar!;

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains(":ApiKeyEnvVar is required"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_passes_when_keyless_Ollama_default_omits_ApiKeyEnvVar(string? envVar)
    {
        const string model = "synthetic-ollama-model:1b";
        var options = new AiOptions
        {
            DefaultProvider = AiProviderId.Ollama,
            Providers = new Dictionary<AiProviderId, AiProviderOptions>
            {
                [AiProviderId.Ollama] = new() { Model = model, ApiKeyEnvVar = envVar },
            },
            ProviderCapabilities = new Dictionary<AiProviderId, List<AiProviderCapabilityRow>>
            {
                [AiProviderId.Ollama] =
                [
                    new AiProviderCapabilityRow
                    {
                        Model = model,
                        StructuredOutputMode = AiStructuredOutputMode.JsonModeWithValidationRetry,
                    },
                ],
            },
            Safety =
            {
                Confirm =
                {
                    Storage = { Type = AiConfirmTokenStorageType.InMemory },
                },
            },
        };

        var result = _validator.Validate(name: null, options);

        result.Failures.Should().BeNullOrEmpty();
        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_collects_all_failures_in_one_pass()
    {
        var options = ValidOptions();
        options.Providers[AiProviderId.Anthropic].Model = "";
        options.Providers[AiProviderId.Anthropic].ApiKeyEnvVar = "";

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().HaveCountGreaterThanOrEqualTo(2);
        result.Failures.Should().Contain(f => f.Contains(":Model is required"));
        result.Failures.Should().Contain(f => f.Contains(":ApiKeyEnvVar is required"));
    }

    [Fact]
    public void Validate_fails_when_providers_is_null()
    {
        var options = new AiOptions
        {
            DefaultProvider = AiProviderId.Anthropic,
            Providers = null!,
        };

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("Providers is required"));
    }

    [Fact]
    public void Validate_throws_when_options_is_null()
    {
        var act = () => _validator.Validate(name: null, options: null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Validate_fails_when_provider_capability_row_is_missing()
    {
        var options = ValidOptions();
        options.ProviderCapabilities.Clear();

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("ProviderCapabilities:Anthropic is required"));
    }

    [Fact]
    public void Validate_fails_when_no_row_matches_configured_model()
    {
        var options = ValidOptions();
        options.ProviderCapabilities[AiProviderId.Anthropic][0].Model = "claude-something-else";

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("no row matching Model='claude-sonnet-4-5'"));
    }

    [Fact]
    public void Validate_passes_when_wildcard_capability_row_matches()
    {
        var options = ValidOptions();
        options.ProviderCapabilities[AiProviderId.Anthropic][0].Model = "*";

        var result = _validator.Validate(name: null, options);

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_fails_when_capability_mode_is_unknown()
    {
        var options = ValidOptions();
        options.ProviderCapabilities[AiProviderId.Anthropic][0].StructuredOutputMode =
            AiStructuredOutputMode.Unknown;

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("StructuredOutputMode=Unknown"));
    }

    [Fact]
    public void Validate_fails_when_citation_retry_budget_is_negative()
    {
        var options = ValidOptions();
        options.Safety.CitationRetryBudget = -1;

        var result = _validator.Validate(name: null, options);

        // Copilot review (PR #116, round 7, thread PRRT_kwDOF9HAas6AyQlJ):
        // build the expected substring from AiSafetyOptions.CitationRetryBudgetMax
        // so this assertion stays green if the cap ever changes (validator
        // formats the message from the same constant — see AiOptionsValidator.cs:143).
        var expectedRange = $"CitationRetryBudget must be in [0, {AiSafetyOptions.CitationRetryBudgetMax}]";
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains(expectedRange));
    }

    [Fact]
    public void Validate_fails_when_citation_retry_budget_exceeds_max()
    {
        var options = ValidOptions();
        options.Safety.CitationRetryBudget = AiSafetyOptions.CitationRetryBudgetMax + 1;

        var result = _validator.Validate(name: null, options);

        var expectedRange = $"CitationRetryBudget must be in [0, {AiSafetyOptions.CitationRetryBudgetMax}]";
        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains(expectedRange));
    }

    [Fact]
    public void Validate_fails_when_confirm_token_ttl_is_zero_or_negative()
    {
        var options = ValidOptions();
        options.Safety.ConfirmTokenTtl = TimeSpan.Zero;

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("ConfirmTokenTtl must be positive"));
    }

    [Fact]
    public void Validate_fails_when_confirm_storage_type_is_unknown()
    {
        var options = ValidOptions();
        options.Safety.Confirm.Storage.Type = AiConfirmTokenStorageType.Unknown;

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("Confirm:Storage:Type") && f.Contains("required"));
    }

    [Fact]
    public void Validate_fails_when_confirm_inflight_grace_is_zero_or_negative()
    {
        var options = ValidOptions();
        options.Safety.Confirm.InFlightGrace = TimeSpan.Zero;

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("InFlightGrace") && f.Contains("must be positive"));
    }

    [Fact]
    public void Validate_fails_when_confirm_storage_is_inmemory_outside_development()
    {
        var validator = new AiOptionsValidator(new StubEnvironment(Environments.Production));
        var options = ValidOptions();
        options.Safety.Confirm.Storage.Type = AiConfirmTokenStorageType.InMemory;

        var result = validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f =>
            f.Contains("Storage:Type=InMemory") && f.Contains("only permitted in Development"));
    }

    [Fact]
    public void Validate_passes_when_confirm_storage_is_azure_in_production()
    {
        var validator = new AiOptionsValidator(new StubEnvironment(Environments.Production));
        var options = ValidOptions();
        options.Safety.Confirm.Storage.Type = AiConfirmTokenStorageType.Azure;
        options.Safety.Confirm.Storage.ConnectionStringName = "AiConfirmStorage";
        // TableName has a non-blank default ("AiConfirmTokens") — leave as-is.

        var result = validator.Validate(name: null, options);

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_fails_when_confirm_storage_is_azure_without_connection_string_name()
    {
        var validator = new AiOptionsValidator(new StubEnvironment(Environments.Production));
        var options = ValidOptions();
        options.Safety.Confirm.Storage.Type = AiConfirmTokenStorageType.Azure;
        options.Safety.Confirm.Storage.ConnectionStringName = null;

        var result = validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f =>
            f.Contains("Storage:ConnectionStringName") && f.Contains("required"));
    }

    [Fact]
    public void Validate_fails_when_confirm_storage_is_azure_with_blank_table_name()
    {
        var validator = new AiOptionsValidator(new StubEnvironment(Environments.Production));
        var options = ValidOptions();
        options.Safety.Confirm.Storage.Type = AiConfirmTokenStorageType.Azure;
        options.Safety.Confirm.Storage.ConnectionStringName = "AiConfirmStorage";
        options.Safety.Confirm.Storage.TableName = "   ";

        var result = validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f =>
            f.Contains("Storage:TableName") && f.Contains("required"));
    }

    [Theory]
    [InlineData("ab")]                    // too short
    [InlineData("1table")]                // starts with digit
    [InlineData("table-name")]            // contains hyphen
    [InlineData("table_name")]            // contains underscore
    [InlineData("table name")]            // contains whitespace
    [InlineData("aVeryLongTableNameThatExceedsTheSixtyThreeCharacterLimitForAzure")] // 64 chars
    public void Validate_fails_when_confirm_storage_table_name_violates_azure_naming(string invalidName)
    {
        var validator = new AiOptionsValidator(new StubEnvironment(Environments.Production));
        var options = ValidOptions();
        options.Safety.Confirm.Storage.Type = AiConfirmTokenStorageType.Azure;
        options.Safety.Confirm.Storage.ConnectionStringName = "AiConfirmStorage";
        options.Safety.Confirm.Storage.TableName = invalidName;

        var result = validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f =>
            f.Contains("Storage:TableName") && f.Contains("Azure table naming rules"));
    }

    [Fact]
    public void Validate_passes_when_VisionModel_set_with_matching_capability_row()
    {
        var options = ValidOptions();
        options.Providers[AiProviderId.Anthropic].VisionModel = "claude-sonnet-4-5-vision";
        options.ProviderCapabilities[AiProviderId.Anthropic].Add(new AiProviderCapabilityRow
        {
            Model = "claude-sonnet-4-5-vision",
            StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput,
        });

        var result = _validator.Validate(name: null, options);

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_fails_when_VisionModel_set_without_matching_capability_row()
    {
        var options = ValidOptions();
        options.Providers[AiProviderId.Anthropic].VisionModel = "claude-sonnet-4-5-vision";

        var result = _validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f =>
            f.Contains("VisionModel='claude-sonnet-4-5-vision'")
            && f.Contains("no matching row")
            && f.Contains("ProviderCapabilities:Anthropic"));
    }

    [Fact]
    public void Validate_passes_when_VisionModel_set_with_wildcard_capability_row()
    {
        var options = new AiOptions
        {
            DefaultProvider = AiProviderId.Anthropic,
            Providers = new Dictionary<AiProviderId, AiProviderOptions>
            {
                [AiProviderId.Anthropic] = new()
                {
                    Model = "claude-sonnet-4-5",
                    VisionModel = "claude-sonnet-4-5-vision",
                    ApiKeyEnvVar = "ANTHROPIC_API_KEY",
                },
            },
            ProviderCapabilities = new Dictionary<AiProviderId, List<AiProviderCapabilityRow>>
            {
                [AiProviderId.Anthropic] =
                [
                    new AiProviderCapabilityRow
                    {
                        Model = "*",
                        StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput,
                    },
                ],
            },
            Safety =
            {
                Confirm =
                {
                    Storage = { Type = AiConfirmTokenStorageType.InMemory },
                },
            },
        };

        var result = _validator.Validate(name: null, options);

        result.Succeeded.Should().BeTrue();
    }
}
