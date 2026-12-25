using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using MemoryPack;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Content;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Shared.Contracts.Auth;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// Unit tests for <see cref="ValidationExtensions"/>.
/// Tests request body deserialization and validation logic.
/// </summary>
public class ValidationExtensionsTests
{
    [Fact]
    public void GetBody_WhenValidJson_ReturnsDeserializedObject()
    {
        // Arrange
        var context = new TestFunctionContext();
        var json = """{"name":"Test","value":42}""";
        context.Items[FunctionContextKeys.RequestBody] = json;

        // Act
        var result = context.GetBody<TestRequest>();

        // Assert
        result.Should().NotBeNull();
        result.Name.Should().Be("Test");
        result.Value.Should().Be(42);
    }

    [Fact]
    public void GetBody_WhenNoBody_ReturnsNull()
    {
        // Arrange
        var context = new TestFunctionContext();

        // Act
        var result = context.GetBody<TestRequest>();

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public void GetBody_WhenInvalidJson_ReturnsNull()
    {
        // Arrange
        var context = new TestFunctionContext
        {
            Items =
            {
                [FunctionContextKeys.RequestBody] = "not valid json"
            }
        };

        // Act
        var result = context.GetBody<TestRequest>();

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public void GetBody_WhenEmptyString_ReturnsNull()
    {
        // Arrange
        var context = new TestFunctionContext
        {
            Items =
            {
                [FunctionContextKeys.RequestBody] = ""
            }
        };

        // Act
        var result = context.GetBody<TestRequest>();

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public void GetBody_WithCamelCaseJson_DeserializesCorrectly()
    {
        // Arrange
        var context = new TestFunctionContext();
        var json = """{"name":"CamelCase","value":100}""";
        context.Items[FunctionContextKeys.RequestBody] = json;

        // Act
        var result = context.GetBody<TestRequest>();

        // Assert
        result.Should().NotBeNull();
        result.Name.Should().Be("CamelCase");
    }

    [Fact]
    public void GetBody_WithPascalCaseJson_DeserializesCorrectly()
    {
        // Arrange - JSON has PascalCase, C# properties also PascalCase
        var context = new TestFunctionContext();
        var json = """{"Name":"PascalCase","Value":200}""";
        context.Items[FunctionContextKeys.RequestBody] = json;

        // Act
        var result = context.GetBody<TestRequest>();

        // Assert - PropertyNameCaseInsensitive = true handles this
        result.Should().NotBeNull();
        result.Name.Should().Be("PascalCase");
    }

    [Fact]
    public void GetBodyAsDictionary_WhenValidJson_ReturnsDictionary()
    {
        // Arrange
        var context = new TestFunctionContext();
        var json = """{"key1":"value1","key2":"value2"}""";
        context.Items[FunctionContextKeys.RequestBody] = json;

        // Act
        var result = context.GetBodyAsDictionary();

        // Assert
        result.Should().NotBeNull();
        result.Should().ContainKey("key1");
        result.Should().ContainKey("key2");
    }

    [Fact]
    public async Task GetValidatedBodyAsync_WhenFieldHasWrongJsonType_ThrowsGenericValidationMessage()
    {
        // Arrange - a number where a string is expected makes System.Text.Json throw a
        // JsonException whose message names CLR types and byte positions.
        var context = new TestFunctionContext();
        context.Items[FunctionContextKeys.RequestBody] = """{"name":123,"value":1}""";

        // Act
        var act = () => context.GetValidatedBodyAsync<TestRequest>();

        // Assert - the field is still attributed, but the framework message never reaches the client
        var exception = (await act.Should().ThrowAsync<ValidationException>()).Which;
        exception.Message.Should().Be(ClientErrorMessages.InvalidRequestBody);
        exception.Message.Should().NotContain("System.").And.NotContain("LineNumber").And.NotContain("Path:");
        exception.Errors.Should().ContainKey("name");
        exception.Errors!["name"].Should().BeEquivalentTo(new List<string> { ClientErrorMessages.InvalidRequestBody });
        exception.InnerException.Should().BeOfType<JsonException>("the framework detail is kept for the logs");
    }

    [Theory]
    [InlineData("""{""")]
    [InlineData("""{"name":"Test",""")]
    [InlineData("""not json""")]
    [InlineData("""[1,2]""")]
    public async Task GetValidatedBodyAsync_WhenJsonIsMalformed_AttributesTheErrorToBody(string body)
    {
        var context = new TestFunctionContext();
        context.Items[FunctionContextKeys.RequestBody] = body;

        var act = () => context.GetValidatedBodyAsync<TestRequest>();

        var exception = (await act.Should().ThrowAsync<ValidationException>()).Which;
        exception.Message.Should().Be(ClientErrorMessages.InvalidRequestBody);
        exception.Errors.Should().ContainSingle().Which.Key.Should().Be(BODY_FIELD);
        exception.InnerException.Should().BeOfType<JsonException>();
    }

    [Theory]
    [InlineData("""{"name":"Te""", "name")]
    [InlineData("""{"name":"Test","value":""", "value")]
    public async Task GetValidatedBodyAsync_WhenJsonIsTruncatedInsideAField_AttributesTheErrorToThatField(
        string body, string field)
    {
        var context = new TestFunctionContext();
        context.Items[FunctionContextKeys.RequestBody] = body;

        var act = () => context.GetValidatedBodyAsync<TestRequest>();

        var exception = (await act.Should().ThrowAsync<ValidationException>()).Which;
        exception.Message.Should().Be(ClientErrorMessages.InvalidRequestBody);
        exception.Errors.Should().ContainSingle().Which.Key.Should().Be(field);
    }

    [Fact]
    public async Task GetValidatedBodyAsync_WhenNestedFieldHasWrongType_AttributesTheErrorToTheTopLevelField()
    {
        var context = new TestFunctionContext();
        context.Items[FunctionContextKeys.RequestBody] = """{"inner":{"items":[{"count":"many"}]}}""";

        var act = () => context.GetValidatedBodyAsync<NestedRequest>();

        var exception = (await act.Should().ThrowAsync<ValidationException>()).Which;
        exception.Errors.Should().ContainSingle().Which.Key.Should().Be("inner");
        exception.Message.Should().Be(ClientErrorMessages.InvalidRequestBody);
    }

    [Theory]
    [InlineData("""{"name":"Test","callerTypedName":tfalse}""")]
    [InlineData("""{"callerTypedName":{"a":}}""")]
    public async Task GetValidatedBodyAsync_WhenAnUnknownMemberCannotBeRead_DoesNotNameIt(string body)
    {
        var context = new TestFunctionContext();
        context.Items[FunctionContextKeys.RequestBody] = body;

        var act = () => context.GetValidatedBodyAsync<TestRequest>();

        var exception = (await act.Should().ThrowAsync<ValidationException>()).Which;
        exception.Errors.Should().ContainSingle().Which.Key.Should().Be(BODY_FIELD);
    }

    // =========================================================================
    // Binary (MemoryPack) bodies
    // =========================================================================

    private const string BODY_FIELD = "body";

    private static TestFunctionContext CreateBinaryBodyContext(byte[] body, string contentType)
    {
        var configuration = new ConfigurationBuilder().Build();
        var factory = new SerializationFactory(
            configuration, TestHost.Named("Production"), new Mock<ILogger<SerializationFactory>>().Object);
        var context = new TestFunctionContext()
            .WithServices(services => services.AddSingleton<ISerializationFactory>(factory));
        context.Items[FunctionContextKeys.RequestBodyBytes] = body;
        context.Items[FunctionContextKeys.RequestContentType] = contentType;
        return context;
    }

    private static byte[] SerializeAssignClientRequest() =>
        MemoryPackSerializer.Serialize(new AssignClientRequest
        {
            ClientEmail = "client@example.com",
            AccessType = "Read",
            Categories = ["accounts"],
            RelationshipLabel = "Primary Advisor"
        });

    [Fact]
    public async Task GetValidatedBodyAsync_WithValidMemoryPackBody_ReturnsIt()
    {
        var context = CreateBinaryBodyContext(SerializeAssignClientRequest(), SerializationFactory.MemoryPackContentType);

        var body = await context.GetValidatedBodyAsync<AssignClientRequest>();

        body.ClientEmail.Should().Be("client@example.com");
    }

    public static TheoryData<string> MalformedMemoryPackBodies() => new("Truncated", "Garbage");

    [Theory]
    [MemberData(nameof(MalformedMemoryPackBodies))]
    public async Task GetValidatedBodyAsync_WhenMemoryPackBodyIsMalformed_ThrowsGenericValidationException(string kind)
    {
        var valid = SerializeAssignClientRequest();
        var body = kind == "Truncated"
            ? valid[..(valid.Length / 2)]
            : Enumerable.Repeat((byte)0x7F, valid.Length).ToArray();
        var context = CreateBinaryBodyContext(body, SerializationFactory.MemoryPackContentType);

        var act = () => context.GetValidatedBodyAsync<AssignClientRequest>();

        var exception = (await act.Should().ThrowAsync<ValidationException>(
            "a malformed body is the client's error (400), not a server failure (500)")).Which;
        exception.Message.Should().Be(ClientErrorMessages.InvalidRequestBody);
        exception.Errors.Should().ContainSingle().Which.Key.Should().Be(BODY_FIELD);
        exception.Errors![BODY_FIELD].Should().BeEquivalentTo(new List<string> { ClientErrorMessages.InvalidRequestBody });
        exception.InnerException.Should().BeOfType<MemoryPackSerializationException>();
    }

    [Fact]
    public async Task GetValidatedBodyAsync_WhenNonJsonContentTypeCarriesMalformedJson_ThrowsGenericValidationException()
    {
        // A content type that is neither JSON nor MemoryPack falls back to JSON deserialization.
        var context = CreateBinaryBodyContext(Encoding.UTF8.GetBytes("""{"clientEmail":"""), "text/plain");

        var act = () => context.GetValidatedBodyAsync<AssignClientRequest>();

        var exception = (await act.Should().ThrowAsync<ValidationException>()).Which;
        exception.Message.Should().Be(ClientErrorMessages.InvalidRequestBody);
        exception.InnerException.Should().BeOfType<JsonException>();
    }

    public class NestedRequest
    {
        public NestedInner? Inner { get; set; }
    }

    public class NestedInner
    {
        public List<NestedItem> Items { get; set; } = [];
    }

    public class NestedItem
    {
        public int Count { get; set; }
    }

    public class TestRequest
    {
        public string Name { get; set; } = string.Empty;
        public int Value { get; set; }
    }
}
