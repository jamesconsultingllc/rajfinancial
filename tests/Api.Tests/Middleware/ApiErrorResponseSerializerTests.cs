using System.Text.Json;
using FluentAssertions;
using MemoryPack;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// Regression tests for error bodies: they stay JSON even when the request negotiated
/// MemoryPack, because <see cref="ApiErrorResponse"/> has no MemoryPack formatter.
/// </summary>
public class ApiErrorResponseSerializerTests
{
    private const string ERROR_CODE = "ASSET_NOT_FOUND";
    private const string ERROR_MESSAGE = "Asset not found.";

    /// <summary>
    /// A real factory set up so negotiation picks MemoryPack: Development with the opt-in on.
    /// </summary>
    private static SerializationFactory CreateMemoryPackNegotiatingFactory()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { ConfigurationKeys.AzureFunctionsEnvironment, Environments.Development },
                { ConfigurationKeys.SerializationPreferMemoryPackInDevelopment, "true" }
            })
            .Build();

        return new SerializationFactory(configuration, new Mock<ILogger<SerializationFactory>>().Object);
    }

    private static ApiErrorResponse CreateError() => new()
    {
        Code = ERROR_CODE,
        Message = ERROR_MESSAGE,
        Details = new Dictionary<string, object> { { "id", "not-a-guid" } },
        TraceId = "00-trace-span-01"
    };

    [Fact]
    public void ContentType_IsJson()
    {
        ApiErrorResponseSerializer.ContentType.Should().Be(SerializationFactory.JsonContentType);
    }

    [Fact]
    public async Task SerializeAsync_WhenRequestNegotiatedMemoryPack_WritesJsonErrorBody()
    {
        var factory = CreateMemoryPackNegotiatingFactory();
        factory.GetPreferredContentType(SerializationFactory.MemoryPackContentType)
            .Should().Be(SerializationFactory.MemoryPackContentType, "the request negotiated MemoryPack");

        var bytes = await ApiErrorResponseSerializer.SerializeAsync(factory, CreateError());

        using var json = JsonDocument.Parse(bytes);
        json.RootElement.GetProperty("code").GetString().Should().Be(ERROR_CODE);
        json.RootElement.GetProperty("message").GetString().Should().Be(ERROR_MESSAGE);
        json.RootElement.GetProperty("details").GetProperty("id").GetString().Should().Be("not-a-guid");
    }

    [Fact]
    public async Task MemoryPackSerializationOfApiErrorResponse_Throws()
    {
        // Documents why error bodies can't follow MemoryPack negotiation: the type has no
        // MemoryPack formatter, so serializing it would throw out of the exception handler.
        var factory = CreateMemoryPackNegotiatingFactory();

        var act = () => factory.SerializeAsync(CreateError(), SerializationFactory.MemoryPackContentType);

        await act.Should().ThrowAsync<MemoryPackSerializationException>();
    }
}
