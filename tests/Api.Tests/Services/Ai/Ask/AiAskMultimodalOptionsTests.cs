using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Services.Ai.Ask;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Ask;

/// <summary>
/// Pins the configuration contract of the AB#1137 attachment gate
/// (<c>Ai:Safety:Multimodal:AllowAttachments</c>) through the production DI
/// registration: only an explicit <c>true</c> enables attachments.
/// </summary>
[Collection(AiTestCollections.ToolTelemetry)]
public class AiAskMultimodalOptionsTests
{
    private const string AllowAttachmentsKey =
        $"{AiAskMultimodalOptions.SectionName}:{nameof(AiAskMultimodalOptions.AllowAttachments)}";

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("", false)]
    [InlineData("yes", false)]
    [InlineData("1", false)]
    [InlineData("on", false)]
    [InlineData(" true ", false)]
    [InlineData("true", true)]
    [InlineData("True", true)]
    public void AllowAttachments_requires_explicit_opt_in(string? allowAttachments, bool expected)
    {
        var values = new Dictionary<string, string?>();
        if (allowAttachments is not null)
        {
            values[AllowAttachmentsKey] = allowAttachments;
        }

        using var provider = BuildProvider(values);
        var gate = provider.GetRequiredService<AiAskAttachmentGate>();
        var withAttachment = () => gate.EnsureAllowed(1);

        gate.EnsureAllowed(0);
        if (expected)
        {
            withAttachment.Should().NotThrow();
        }
        else
        {
            withAttachment.Should().Throw<AiSafetyInvariantViolationException>()
                .Which.ErrorCode.Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
        }
    }

    [Theory]
    [InlineData("0", null)]
    [InlineData("enabled", null)]
    [InlineData("enabled", "true")]
    public void Structured_settings_keep_attachments_disabled_without_blocking_text(string child, string? scalar)
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            [AllowAttachmentsKey] = scalar,
            [$"{AllowAttachmentsKey}:{child}"] = bool.TrueString,
        });
        var gate = provider.GetRequiredService<AiAskAttachmentGate>();

        gate.EnsureAllowed(0);
        var withAttachment = () => gate.EnsureAllowed(1);
        withAttachment.Should().Throw<AiSafetyInvariantViolationException>()
            .Which.ErrorCode.Should().Be(AiSafetyErrorCodes.AskAttachmentsDisabled);
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplicationServices(configuration);
        return services.BuildServiceProvider();
    }
}
