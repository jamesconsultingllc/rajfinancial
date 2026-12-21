using System.Text;
using FluentAssertions;
using MemoryPack;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Configuration;
using RajFinancial.Api.Middleware.Content;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// Unit tests for <see cref="SerializationFactory"/>.
/// Tests JSON/MemoryPack content negotiation logic.
/// </summary>
public partial class SerializationFactoryTests
{
    private readonly Mock<ILogger<SerializationFactory>> loggerMock = new();

    private const string MEMORYPACK_ONLY = "application/x-memorypack";
    private const string JSON_ONLY = "application/json";
    private const string MEMORYPACK_THEN_JSON = "application/x-memorypack, application/json;q=0.9";
    private const string ANY_TYPE = "*/*";
    private const string JSON_THEN_MEMORYPACK = "application/json, application/x-memorypack";

    /// <summary>
    /// Builds a factory from in-memory configuration. Pass <c>environment: null</c> to leave
    /// <c>AZURE_FUNCTIONS_ENVIRONMENT</c> unset, and leave <paramref name="preferMemoryPackInDevelopment"/>
    /// null to leave the Development switch unset.
    /// </summary>
    private SerializationFactory CreateFactory(
        string? environment = "Development",
        bool useMemoryPackInProduction = true,
        bool? preferMemoryPackInDevelopment = null,
        string? websiteSiteName = null)
    {
        var configData = new Dictionary<string, string?>
        {
            { ConfigurationKeys.SerializationUseMemoryPackInProduction, useMemoryPackInProduction.ToString() }
        };

        if (environment is not null)
        {
            configData[ConfigurationKeys.AzureFunctionsEnvironment] = environment;
        }

        if (preferMemoryPackInDevelopment is { } prefer)
        {
            configData[ConfigurationKeys.SerializationPreferMemoryPackInDevelopment] = prefer.ToString();
        }

        if (websiteSiteName is not null)
        {
            configData[EnvironmentVariableNames.WebsiteSiteName] = websiteSiteName;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(configData)
            .Build();

        return new SerializationFactory(configuration, loggerMock.Object);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(JSON_ONLY)]
    [InlineData(MEMORYPACK_ONLY)]
    [InlineData(MEMORYPACK_THEN_JSON)]
    [InlineData(ANY_TYPE)]
    public void GetPreferredContentType_InDevelopment_WhenSwitchUnset_AlwaysReturnsJson(string? accept)
    {
        var factory = CreateFactory();

        factory.GetPreferredContentType(accept).Should().Be(SerializationFactory.JsonContentType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(JSON_ONLY)]
    [InlineData(MEMORYPACK_ONLY)]
    [InlineData(MEMORYPACK_THEN_JSON)]
    [InlineData(ANY_TYPE)]
    public void GetPreferredContentType_InDevelopment_WhenSwitchFalse_AlwaysReturnsJson(string? accept)
    {
        var factory = CreateFactory(preferMemoryPackInDevelopment: false);

        factory.GetPreferredContentType(accept).Should().Be(SerializationFactory.JsonContentType);
    }

    [Theory]
    [InlineData("Development", MEMORYPACK_ONLY)]
    [InlineData("Development", "APPLICATION/X-MEMORYPACK")]
    [InlineData("development", MEMORYPACK_ONLY)]
    [InlineData("DEVELOPMENT", MEMORYPACK_ONLY)]
    public void GetPreferredContentType_InDevelopment_WhenSwitchTrue_AndOnlyMemoryPackAccepted_ReturnsMemoryPack(
        string environment, string accept)
    {
        var factory = CreateFactory(environment, preferMemoryPackInDevelopment: true);

        factory.GetPreferredContentType(accept).Should().Be(SerializationFactory.MemoryPackContentType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(JSON_ONLY)]
    [InlineData(MEMORYPACK_THEN_JSON)]
    [InlineData(JSON_THEN_MEMORYPACK)]
    [InlineData(ANY_TYPE)]
    public void GetPreferredContentType_InDevelopment_WhenSwitchTrue_AndAcceptNotMemoryPackOnly_ReturnsJson(string? accept)
    {
        var factory = CreateFactory(preferMemoryPackInDevelopment: true);

        factory.GetPreferredContentType(accept).Should().Be(SerializationFactory.JsonContentType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(JSON_ONLY)]
    [InlineData(MEMORYPACK_ONLY)]
    [InlineData(ANY_TYPE)]
    public void GetPreferredContentType_WhenEnvironmentUnset_AndSwitchUnset_TreatsAsDevelopmentAndReturnsJson(string? accept)
    {
        var factory = CreateFactory(environment: null);

        factory.GetPreferredContentType(accept).Should().Be(SerializationFactory.JsonContentType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(JSON_ONLY)]
    [InlineData(MEMORYPACK_ONLY)]
    [InlineData(MEMORYPACK_THEN_JSON)]
    [InlineData(ANY_TYPE)]
    public void GetPreferredContentType_WhenEnvironmentUnset_AndSwitchTrue_IgnoresSwitchAndReturnsJson(string? accept)
    {
        // The opt-in fails closed: only an explicit Development value enables it, so a deployed
        // app with AZURE_FUNCTIONS_ENVIRONMENT unset can't change its responses (see AB#1228).
        var factory = CreateFactory(environment: null, preferMemoryPackInDevelopment: true);

        factory.GetPreferredContentType(accept).Should().Be(SerializationFactory.JsonContentType);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData(null)]
    public void GetPreferredContentType_OnAppService_WhenSwitchTrue_IgnoresSwitchAndReturnsJson(string? environment)
    {
        var factory = CreateFactory(
            environment,
            preferMemoryPackInDevelopment: true,
            websiteSiteName: "func-rajfinancial-dev");

        factory.GetPreferredContentType(MEMORYPACK_ONLY).Should().Be(SerializationFactory.JsonContentType);
    }

    [Fact]
    public void GetPreferredContentType_InProduction_DefaultsToMemoryPack()
    {
        // Arrange
        var factory = CreateFactory("Production", useMemoryPackInProduction: true);

        // Act
        var result = factory.GetPreferredContentType(null);

        // Assert
        result.Should().Be(SerializationFactory.MemoryPackContentType);
    }

    [Fact]
    public void GetPreferredContentType_InProduction_WhenClientRequestsOnlyJson_ReturnsJson()
    {
        // Arrange
        var factory = CreateFactory("Production", useMemoryPackInProduction: true);

        // Act
        var result = factory.GetPreferredContentType("application/json");

        // Assert
        result.Should().Be(SerializationFactory.JsonContentType);
    }

    [Fact]
    public void GetPreferredContentType_InProduction_WhenClientRequestsMemoryPack_ReturnsMemoryPack()
    {
        // Arrange
        var factory = CreateFactory("Production", useMemoryPackInProduction: true);

        // Act
        var result = factory.GetPreferredContentType("application/x-memorypack");

        // Assert
        result.Should().Be(SerializationFactory.MemoryPackContentType);
    }

    [Fact]
    public void GetPreferredContentType_InProduction_WhenMemoryPackDisabled_ReturnsJson()
    {
        // Arrange
        var factory = CreateFactory("Production", useMemoryPackInProduction: false);

        // Act
        var result = factory.GetPreferredContentType(null);

        // Assert
        result.Should().Be(SerializationFactory.JsonContentType);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(JSON_ONLY, null)]
    [InlineData(MEMORYPACK_ONLY, null)]
    [InlineData(MEMORYPACK_THEN_JSON, null)]
    [InlineData(ANY_TYPE, null)]
    [InlineData(MEMORYPACK_ONLY, true)]
    [InlineData(null, true)]
    [InlineData(MEMORYPACK_ONLY, false)]
    public void GetPreferredContentType_InProduction_WhenMemoryPackDisabled_ReturnsJsonForEveryAccept(
        string? accept, bool? preferMemoryPackInDevelopment)
    {
        var factory = CreateFactory(
            "Production",
            useMemoryPackInProduction: false,
            preferMemoryPackInDevelopment: preferMemoryPackInDevelopment);

        factory.GetPreferredContentType(accept).Should().Be(SerializationFactory.JsonContentType);
    }

    [Theory]
    [InlineData("Production", null, SerializationFactory.MemoryPackContentType)]
    [InlineData("Production", JSON_ONLY, SerializationFactory.JsonContentType)]
    [InlineData("Production", MEMORYPACK_THEN_JSON, SerializationFactory.MemoryPackContentType)]
    [InlineData("Production", JSON_THEN_MEMORYPACK, SerializationFactory.MemoryPackContentType)]
    [InlineData("Production", MEMORYPACK_ONLY, SerializationFactory.MemoryPackContentType)]
    [InlineData("Production", "", SerializationFactory.MemoryPackContentType)]
    [InlineData("Production", ANY_TYPE, SerializationFactory.MemoryPackContentType)]
    [InlineData("Production", "application/json;q=0.5", SerializationFactory.JsonContentType)]
    [InlineData("Staging", null, SerializationFactory.MemoryPackContentType)]
    [InlineData("Staging", JSON_ONLY, SerializationFactory.JsonContentType)]
    public void GetPreferredContentType_OutsideDevelopment_IgnoresDevelopmentSwitch(
        string environment, string? accept, string expected)
    {
        var withSwitch = CreateFactory(environment, preferMemoryPackInDevelopment: true);
        var withoutSwitch = CreateFactory(environment);

        withSwitch.GetPreferredContentType(accept).Should().Be(expected);
        withoutSwitch.GetPreferredContentType(accept).Should().Be(expected);
    }

    [Fact]
    public async Task SerializeAsync_WithJsonContentType_ReturnsJsonBytes()
    {
        // Arrange
        var factory = CreateFactory();
        var testData = new TestDto { Name = "Test", Value = 42 };

        // Act
        var bytes = await factory.SerializeAsync(testData, SerializationFactory.JsonContentType);

        // Assert
        bytes.Should().NotBeEmpty();
        var json = Encoding.UTF8.GetString(bytes);
        json.Should().Contain("name");
        json.Should().Contain("Test");
    }

    [Fact]
    public async Task DeserializeAsync_WithJsonContentType_ReturnsObject()
    {
        // Arrange
        var factory = CreateFactory();
        var json = """{"name":"Test","value":42}""";
        var bytes = Encoding.UTF8.GetBytes(json);

        // Act
        var result = await factory.DeserializeAsync<TestDto>(bytes, SerializationFactory.JsonContentType);

        // Assert
        result.Should().NotBeNull();
        result.Name.Should().Be("Test");
        result.Value.Should().Be(42);
    }

    [Fact]
    public async Task DeserializeAsync_WithEmptyBytes_ReturnsDefault()
    {
        // Arrange
        var factory = CreateFactory();

        // Act
        var result = await factory.DeserializeAsync<TestDto>([], SerializationFactory.JsonContentType);

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public async Task SerializeAsync_WithMemoryPackContentType_ReturnsMemoryPackBytes()
    {
        // Arrange
        var factory = CreateFactory();
        var testData = new TestDto { Name = "Test", Value = 42 };

        // Act
        var bytes = await factory.SerializeAsync(testData, SerializationFactory.MemoryPackContentType);

        // Assert
        bytes.Should().NotBeEmpty();
        // MemoryPack uses binary format, so we can't easily verify content
        // but we can verify it's different from JSON
        var jsonBytes = await factory.SerializeAsync(testData, SerializationFactory.JsonContentType);
        bytes.Should().NotBeEquivalentTo(jsonBytes);
    }

    [Fact]
    public async Task SerializeAndDeserializeAsync_WithMemoryPack_RoundTripsCorrectly()
    {
        // Arrange
        var factory = CreateFactory();
        var testData = new TestDto { Name = "RoundTrip", Value = 123 };

        // Act
        var bytes = await factory.SerializeAsync(testData, SerializationFactory.MemoryPackContentType);
        var result = await factory.DeserializeAsync<TestDto>(bytes, SerializationFactory.MemoryPackContentType);

        // Assert
        result.Should().NotBeNull();
        result.Name.Should().Be("RoundTrip");
        result.Value.Should().Be(123);
    }

    [Fact]
    public void ContentTypeConstants_ShouldBeCorrect()
    {
        // Assert
        SerializationFactory.JsonContentType.Should().Be("application/json");
        SerializationFactory.MemoryPackContentType.Should().Be("application/x-memorypack");
    }

    /// <summary>
    /// Test DTO for serialization tests.
    /// </summary>
    [MemoryPackable]
    public partial class TestDto
    {
        public string? Name { get; set; }
        public int Value { get; set; }
    }
}
