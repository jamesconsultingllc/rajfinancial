using FluentAssertions;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Services.Ai.Ask;

namespace RajFinancial.Api.Tests.Services.Ai.Ask;

public class AiAskMultimodalOptionsValidatorTests
{
    private static readonly AiAskMultimodalOptionsValidator Validator = new();

    private static AiAskMultimodalOptions Defaults() => new();

    [Fact]
    public void Defaults_validate_successfully()
    {
        Validator.Validate(null, Defaults()).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void MaxAttachmentBytes_must_be_positive(long bytes)
    {
        var opts = Defaults();
        opts.MaxAttachmentBytes = bytes;
        Validator.Validate(null, opts).Failed.Should().BeTrue();
    }

    [Fact]
    public void MaxTotalBytes_must_be_at_least_MaxAttachmentBytes()
    {
        var opts = Defaults();
        opts.MaxAttachmentBytes = 10_000_000;
        opts.MaxTotalBytes = 5_000_000;
        var result = Validator.Validate(null, opts);
        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("MaxTotalBytes");
    }

    [Fact]
    public void MaxAttachmentCount_must_be_positive()
    {
        var opts = Defaults();
        opts.MaxAttachmentCount = 0;
        Validator.Validate(null, opts).Failed.Should().BeTrue();
    }

    [Fact]
    public void AllowedMediaTypes_must_be_non_empty()
    {
        var opts = Defaults();
        opts.AllowedMediaTypes = new List<string>();
        Validator.Validate(null, opts).Failed.Should().BeTrue();
    }

    [Theory]
    [InlineData("not-a-mime-type")]
    [InlineData("image-png")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("image/png; charset=utf-8")]
    [InlineData("image/*")]
    [InlineData("*/*")]
    public void AllowedMediaTypes_entries_must_be_bare_type_subtype(string entry)
    {
        var opts = Defaults();
        opts.AllowedMediaTypes = new List<string> { entry };
        Validator.Validate(null, opts).Failed.Should().BeTrue();
    }
}
