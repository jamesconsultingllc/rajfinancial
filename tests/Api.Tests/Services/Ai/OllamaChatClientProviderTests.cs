using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using OllamaSharp;
using RajFinancial.Api.Services.Ai.Providers;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai;

// ============================================================================
// OllamaChatClientProvider unit tests (Task #681, Feature #679).
// ----------------------------------------------------------------------------
// These tests construct the provider and exercise CreateClient without making
// network calls — OllamaApiClient is constructed but not invoked. End-to-end
// behavior was validated by the manual spike (PR #129 spike commit) and is
// re-verifiable via `RAJFIN_RUN_MANUAL_TESTS=1 dotnet test tests/Manual.Tests`
// when needed. Per tests/Manual.Tests/AGENTS.md the manual spike is deleted
// once equivalent coverage exists here.
// ============================================================================
public class OllamaChatClientProviderTests
{
    private static OllamaChatClientProvider CreateSut() =>
        new(NullLogger<OllamaChatClientProvider>.Instance);

    private static AiProviderOptions ValidOptions(string? baseUrl = null) => new()
    {
        Model = "llama3.1:8b",
        ApiKeyEnvVar = null,
        BaseUrl = baseUrl,
    };

    [Fact]
    public void Id_returns_Ollama()
    {
        CreateSut().Id.Should().Be(AiProviderId.Ollama);
    }

    [Fact]
    public void CreateClient_with_valid_options_returns_non_null_IChatClient()
    {
        var client = CreateSut().CreateClient(ValidOptions());

        client.Should().NotBeNull();
        client.Should().BeAssignableTo<IChatClient>();
    }

    [Fact]
    public void CreateClient_with_null_baseUrl_uses_default_endpoint()
    {
        // Defense: provider must default to localhost:11434 when BaseUrl is omitted
        // from config, matching the documented Ollama daemon default. The expected value
        // is a literal, not DefaultBaseUrl, so a changed default cannot pass unnoticed.
        var client = CreateSut().CreateClient(ValidOptions(baseUrl: null));

        var ollama = client.GetService<OllamaApiClient>();
        ollama.Should().NotBeNull();
        (ollama!.Uri?.AbsoluteUri).Should().Be("http://localhost:11434/");
    }

    [Fact]
    public void CreateClient_does_not_require_ApiKeyEnvVar()
    {
        // Ollama is keyless. Construction must succeed with ApiKeyEnvVar == null
        // (the new contract after AiOptionsValidator.ProvidersRequiringApiKey gate).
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
    [InlineData("localhost:11434")]      // missing scheme
    [InlineData("/proxy")]                 // relative
    [InlineData("ftp://example.com")]      // wrong scheme
    [InlineData("not a url")]
    public void CreateClient_throws_when_BaseUrl_is_invalid(string badUrl)
    {
        var sut = CreateSut();
        var options = ValidOptions(baseUrl: badUrl);

        var act = () => sut.CreateClient(options);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*BaseUrl*");
    }

    [Theory]
    [InlineData(null, "<sdk-default>")]
    [InlineData("", "<sdk-default>")]
    [InlineData("not a url", "<invalid>")]
    public void RedactBaseUrlForLog_returns_sentinel_for_unset_or_invalid_input(
        string? input,
        string expected)
    {
        OllamaChatClientProvider.RedactBaseUrlForLog(input).Should().Be(expected);
    }

    [Fact]
    public void RedactBaseUrlForLog_strips_userinfo_and_query()
    {
        var redacted = OllamaChatClientProvider.RedactBaseUrlForLog(
            "http://user:pass@localhost:11434/api/chat?token=secret");

        // UriPartial.Path drops query+fragment; UriBuilder reset clears userinfo.
        redacted.Should().NotContain("user:pass");
        redacted.Should().NotContain("token");
        redacted.Should().NotContain("secret");
        redacted.Should().StartWith("http://localhost:11434");
    }
}
