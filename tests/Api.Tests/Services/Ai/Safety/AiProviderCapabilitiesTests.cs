using AwesomeAssertions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety;

public class AiProviderCapabilitiesTests
{
    private static IOptionsMonitor<AiOptions> Monitor(AiOptions options) =>
        new TestOptionsMonitor<AiOptions>(options);

    [Fact]
    public void GetStructuredOutputMode_returns_exact_match_first()
    {
        var options = new AiOptions
        {
            ProviderCapabilities = new()
            {
                [AiProviderId.Anthropic] =
                [
                    new() { Model = "*", StructuredOutputMode = AiStructuredOutputMode.JsonModeWithValidationRetry },
                    new() { Model = "claude-sonnet-4-5", StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput },
                ],
            },
        };
        var sut = new AiProviderCapabilities(Monitor(options));

        var mode = sut.GetStructuredOutputMode(AiProviderId.Anthropic, "claude-sonnet-4-5");

        mode.Should().Be(AiStructuredOutputMode.SchemaBoundStructuredOutput);
    }

    [Fact]
    public void GetStructuredOutputMode_falls_back_to_wildcard()
    {
        var options = new AiOptions
        {
            ProviderCapabilities = new()
            {
                [AiProviderId.Anthropic] =
                [
                    new() { Model = "*", StructuredOutputMode = AiStructuredOutputMode.JsonModeWithValidationRetry },
                ],
            },
        };
        var sut = new AiProviderCapabilities(Monitor(options));

        var mode = sut.GetStructuredOutputMode(AiProviderId.Anthropic, "claude-anything");

        mode.Should().Be(AiStructuredOutputMode.JsonModeWithValidationRetry);
    }

    [Fact]
    public void GetStructuredOutputMode_throws_when_provider_missing()
    {
        var sut = new AiProviderCapabilities(Monitor(new AiOptions()));

        var act = () => sut.GetStructuredOutputMode(AiProviderId.Anthropic, "claude-sonnet-4-5");

        act.Should().Throw<InvalidOperationException>().WithMessage("*Anthropic*");
    }

    [Fact]
    public void GetStructuredOutputMode_throws_when_no_row_matches()
    {
        var options = new AiOptions
        {
            ProviderCapabilities = new()
            {
                [AiProviderId.Anthropic] =
                [
                    new() { Model = "claude-something-else", StructuredOutputMode = AiStructuredOutputMode.SchemaBoundStructuredOutput },
                ],
            },
        };
        var sut = new AiProviderCapabilities(Monitor(options));

        var act = () => sut.GetStructuredOutputMode(AiProviderId.Anthropic, "claude-sonnet-4-5");

        act.Should().Throw<InvalidOperationException>().WithMessage("*claude-sonnet-4-5*");
    }

    [Fact]
    public void GetStructuredOutputMode_throws_for_blank_model()
    {
        var sut = new AiProviderCapabilities(Monitor(new AiOptions()));

        var act = () => sut.GetStructuredOutputMode(AiProviderId.Anthropic, "  ");

        act.Should().Throw<ArgumentException>();
    }

    private sealed class TestOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;
        public T Get(string? name) => CurrentValue;
        public IDisposable OnChange(Action<T, string?> listener) => NoopDisposable.Instance;
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }
}
