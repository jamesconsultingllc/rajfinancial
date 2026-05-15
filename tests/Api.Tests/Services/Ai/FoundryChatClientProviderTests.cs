using Azure.Core;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RajFinancial.Api.Services.Ai.Providers;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai;

// ============================================================================
// FoundryChatClientProvider unit tests (Task #683, Feature #679).
// ----------------------------------------------------------------------------
// These tests construct the provider and exercise CreateClient without making
// network calls. AzureOpenAIClient construction is side-effect-free; the SDK
// only contacts Azure when an actual chat request is issued. Tests inject a
// stub TokenCredential via CredentialFactory so DefaultAzureCredential is
// never resolved in unit-test runs (which would attempt to read az-cli /
// IMDS endpoints in CI).
// ============================================================================
public class FoundryChatClientProviderTests
{
    private const string ValidEndpoint = "https://test-resource.openai.azure.com/";

    private static FoundryChatClientProvider CreateSut(TokenCredential? credential = null)
    {
        var stub = credential ?? Mock.Of<TokenCredential>();
        return new FoundryChatClientProvider(NullLogger<FoundryChatClientProvider>.Instance)
        {
            CredentialFactory = () => stub,
        };
    }

    private static AiProviderOptions ValidOptions(string? baseUrl = ValidEndpoint) => new()
    {
        Model = "gpt-4o-mini",
        ApiKeyEnvVar = null,
        BaseUrl = baseUrl,
    };

    [Fact]
    public void Id_returns_Foundry()
    {
        CreateSut().Id.Should().Be(AiProviderId.Foundry);
    }

    [Fact]
    public void CreateClient_with_valid_options_returns_non_null_IChatClient()
    {
        var client = CreateSut().CreateClient(ValidOptions());

        client.Should().NotBeNull();
        client.Should().BeAssignableTo<IChatClient>();
    }

    [Fact]
    public void CreateClient_does_not_require_ApiKeyEnvVar()
    {
        // Foundry is keyless (Managed Identity / DefaultAzureCredential). Construction must
        // succeed with ApiKeyEnvVar == null after AiOptionsValidator.ProvidersRequiringApiKey
        // gate (Foundry intentionally absent from that set).
        var options = ValidOptions();
        options.ApiKeyEnvVar = null;

        var client = CreateSut().CreateClient(options);

        client.Should().NotBeNull();
    }

    [Fact]
    public void CreateClient_throws_when_options_null()
    {
        var sut = CreateSut();

        var act = () => sut.CreateClient(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void CreateClient_throws_when_Model_is_blank(string? model)
    {
        var sut = CreateSut();
        var options = ValidOptions();
        options.Model = model!;

        var act = () => sut.CreateClient(options);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Model*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateClient_throws_when_BaseUrl_is_blank(string? baseUrl)
    {
        // Foundry has no SDK default endpoint — every Azure OpenAI resource has a
        // unique hostname, so BaseUrl is required.
        var sut = CreateSut();
        var options = ValidOptions(baseUrl: baseUrl);

        var act = () => sut.CreateClient(options);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*BaseUrl*required*");
    }

    [Theory]
    [InlineData("test-resource.openai.azure.com")]            // missing scheme
    [InlineData("/proxy")]                                       // relative
    [InlineData("ftp://test.openai.azure.com")]                  // wrong scheme
    [InlineData("http://test-resource.openai.azure.com/")]       // http not https
    [InlineData("not a url")]
    public void CreateClient_throws_when_BaseUrl_is_invalid(string badUrl)
    {
        var sut = CreateSut();
        var options = ValidOptions(baseUrl: badUrl);

        var act = () => sut.CreateClient(options);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*BaseUrl*https*");
    }

    [Theory]
    [InlineData(null, "<unset>")]
    [InlineData("", "<unset>")]
    [InlineData("not a url", "<invalid>")]
    public void RedactBaseUrlForLog_returns_sentinel_for_unset_or_invalid_input(
        string? input,
        string expected)
    {
        FoundryChatClientProvider.RedactBaseUrlForLog(input).Should().Be(expected);
    }

    [Fact]
    public void RedactBaseUrlForLog_strips_userinfo_and_query()
    {
        var redacted = FoundryChatClientProvider.RedactBaseUrlForLog(
            "https://user:pass@test.openai.azure.com/openai/deployments/d?api-key=secret");

        redacted.Should().NotContain("user:pass");
        redacted.Should().NotContain("api-key");
        redacted.Should().NotContain("secret");
        redacted.Should().StartWith("https://test.openai.azure.com");
    }
}
