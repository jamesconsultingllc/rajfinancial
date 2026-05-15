using System.Net;
using FluentAssertions;
using RajFinancial.Client.Core.Services.Api;

namespace RajFinancial.Client.Core.Tests.Services.Api;

/// <summary>
/// Unit tests for <see cref="ApiClientException"/>. The exception is the single typed
/// failure surface from the API client, so its constructors and properties are part
/// of the public contract that callers pattern-match against.
/// </summary>
public sealed class ApiClientExceptionTests
{
    [Fact]
    public void Constructor_Defaults_Have_Null_Status_And_Excerpt()
    {
        var ex = new ApiClientException("boom");

        ex.Message.Should().Be("boom");
        ex.StatusCode.Should().BeNull();
        ex.BodyExcerpt.Should().BeNull();
        ex.InnerException.Should().BeNull();
    }

    [Fact]
    public void Constructor_Captures_Status_Body_And_Inner_Exception()
    {
        var inner = new InvalidOperationException("inner");

        var ex = new ApiClientException(
            message: "remote failure",
            statusCode: HttpStatusCode.BadGateway,
            bodyExcerpt: "<html>...</html>",
            inner: inner);

        ex.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        ex.BodyExcerpt.Should().Be("<html>...</html>");
        ex.InnerException.Should().BeSameAs(inner);
    }

    [Fact]
    public void BodyExcerpt_Can_Be_Null_When_Not_Provided()
    {
        var ex = new ApiClientException("msg", statusCode: HttpStatusCode.NotFound);

        ex.BodyExcerpt.Should().BeNull();
    }
}
