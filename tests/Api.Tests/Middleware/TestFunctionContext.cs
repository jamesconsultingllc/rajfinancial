using System.Collections;
using System.Collections.Specialized;
using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

using RajFinancial.Api.Middleware;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// Minimal test implementation of FunctionContext for unit testing.
/// Provides fluent builder methods for setting up authentication, request
/// bodies, query parameters, and HTTP response creation for function-level tests.
/// </summary>
internal class TestFunctionContext : FunctionContext
{
    private readonly Dictionary<object, object> items = new();
    private readonly TestInvocationFeatures features = new();
    private IServiceProvider instanceServices = null!;

    public TestFunctionContext()
    {
        // Register a no-op IHttpRequestDataFeature so GetHttpRequestDataAsync()
        // returns null instead of throwing NRE via DefaultHttpRequestDataFeature.
        features.Set<IHttpRequestDataFeature>(new NullHttpRequestDataFeature());
    }

    /// <summary>Enables tracing and the worker's mutable invocation result for pipeline tests.</summary>
    /// <param name="traceContext">Trace metadata supplied by the simulated host.</param>
    /// <param name="definition">Definition available to the worker during binding setup.</param>
    /// <param name="services">Services for this invocation.</param>
    /// <exception cref="InvalidOperationException">The worker SDK changed its internal binding types.</exception>
    public TestFunctionContext(TraceContext traceContext, FunctionDefinition definition, IServiceProvider services) : this()
    {
        TraceContextValue = traceContext;
        FunctionDefinitionValue = definition;
        InstanceServices = services;

        // GetInvocationResult() reads an internal worker feature. Construct the real gRPC
        // implementation only for tests that need it; the feature's interface type comes
        // from RecordingFunctionBindingsFeature.FeatureType.
        const string BINDINGS = "Microsoft.Azure.Functions.Worker.Grpc.Features.GrpcFunctionBindingsFeature, Microsoft.Azure.Functions.Worker.Grpc";
        const string REQUEST = "Microsoft.Azure.Functions.Worker.Grpc.Messages.InvocationRequest, Microsoft.Azure.Functions.Worker.Grpc";
        const string PROVIDER = "Microsoft.Azure.Functions.Worker.OutputBindings.DefaultOutputBindingsInfoProvider";
        var core = typeof(FunctionContext).Assembly;
        try
        {
            var request = Activator.CreateInstance(Type.GetType(REQUEST, throwOnError: true)!);
            var provider = Activator.CreateInstance(core.GetType(PROVIDER, throwOnError: true)!);
            var bindings = Activator.CreateInstance(Type.GetType(BINDINGS, throwOnError: true)!, this, request, provider);
            features.Set(RecordingFunctionBindingsFeature.FeatureType, bindings!);
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMethodException or FileNotFoundException
                                   or FileLoadException or TargetInvocationException or TypeInitializationException)
        {
            throw new InvalidOperationException(
                $"Update {nameof(TestFunctionContext)} binding setup for {core.FullName}.", ex);
        }
    }

    public override string InvocationId => Guid.NewGuid().ToString();
    public override string FunctionId => "test-function";
    /// <summary>
    /// Gets or sets the value returned by <see cref="TraceContext"/>. Defaults to null, as before;
    /// set it for middleware that reads <c>TraceContext.TraceParent</c>.
    /// </summary>
    public TraceContext? TraceContextValue { get; set; }

    public override TraceContext TraceContext => TraceContextValue!;
    public override BindingContext BindingContext => null!;
#pragma warning disable CS8764 // Nullability of return type doesn't match overridden member
    public override RetryContext? RetryContext => null;

#pragma warning disable S2292 // Backing field is initialized with null-forgiving; explicit accessors make the pattern visible.
    public override IServiceProvider InstanceServices
    {
        get => instanceServices;
        set => instanceServices = value;
    }
#pragma warning restore S2292
#pragma warning restore CS8764
    /// <summary>
    /// Gets or sets the value returned by <see cref="FunctionDefinition"/>. It has a name by default,
    /// as in the host: middleware reads it once any test is listening to its spans.
    /// Set a custom one to test middleware that resolves target methods through
    /// <see cref="FunctionDefinition.EntryPoint"/>.
    /// </summary>
    public FunctionDefinition? FunctionDefinitionValue { get; set; } =
        Mock.Of<FunctionDefinition>(definition => definition.Name == "test-function");

    public override FunctionDefinition FunctionDefinition => FunctionDefinitionValue!;
    public override IDictionary<object, object> Items
    {
        get => items;
        set => _ = value; // Items is read-only in this test implementation
    }
    public override IInvocationFeatures Features => features;

    private CancellationToken cancellationToken = CancellationToken.None;
    public override CancellationToken CancellationToken => cancellationToken;

    /// <summary>
    /// Test helper: sets the value returned by <see cref="CancellationToken"/>
    /// so middleware that forwards request cancellation can be exercised.
    /// </summary>
    public void SetCancellationToken(CancellationToken token) => cancellationToken = token;

    // =========================================================================
    // Legacy method – kept for backward compatibility with existing tests
    // =========================================================================

    /// <summary>
    /// Configures the test context to return an <see cref="HttpRequestData"/>
    /// with the specified headers. Used for testing middleware that reads
    /// the Authorization header (e.g., JWT parsing path).
    /// </summary>
    public void SetHttpRequestHeaders(HttpHeadersCollection headers)
    {
        var mockContext = new Mock<FunctionContext>();
        var mockRequest = new Mock<HttpRequestData>(mockContext.Object);
        mockRequest.SetupGet(r => r.Url).Returns(new Uri("https://localhost/api/test"));
        mockRequest.SetupGet(r => r.Headers).Returns(headers);

        features.Set<IHttpRequestDataFeature>(new TestHttpRequestDataFeature(mockRequest.Object));
    }

    // =========================================================================
    // Fluent builder methods for function-level unit tests
    // =========================================================================

    /// <summary>
    /// Configures the context as an authenticated user with the specified user ID.
    /// Sets <c>Items[FunctionContextKeys.UserIdGuid]</c>, <c>Items[FunctionContextKeys.UserId]</c>, and
    /// <c>Items[FunctionContextKeys.IsAuthenticated]</c> so that <c>GetUserIdAsGuid()</c>
    /// and <c>IsAuthenticated()</c> return the expected values.
    /// </summary>
    /// <param name="userId">The authenticated user's ID.</param>
    /// <param name="email">Optional email address stored in <c>Items[FunctionContextKeys.UserEmail]</c>.</param>
    /// <param name="name">Optional display name stored in <c>Items[FunctionContextKeys.UserName]</c>.</param>
    /// <param name="roles">Optional roles stored in <c>Items[FunctionContextKeys.UserRoles]</c>.</param>
    /// <returns>This context for fluent chaining.</returns>
    public TestFunctionContext WithAuthentication(
        Guid userId,
        string? email = null,
        string? name = null,
        params string[] roles)
    {
        Items[FunctionContextKeys.UserIdGuid] = userId;
        Items[FunctionContextKeys.UserId] = userId.ToString();
        Items[FunctionContextKeys.IsAuthenticated] = true;

        if (email is not null)
            Items[FunctionContextKeys.UserEmail] = email;
        if (name is not null)
            Items[FunctionContextKeys.UserName] = name;
        if (roles.Length > 0)
            Items[FunctionContextKeys.UserRoles] = roles;

        return this;
    }

    /// <summary>
    /// Sets the request body in the context as a JSON-serialized string.
    /// The <see cref="RajFinancial.Api.Middleware.ValidationExtensions.GetValidatedBodyAsync{T}"/>
    /// extension reads from <c>Items[FunctionContextKeys.RequestBody]</c>.
    /// </summary>
    /// <typeparam name="T">The type of the request body.</typeparam>
    /// <param name="body">The object to serialize as the request body.</param>
    /// <returns>This context for fluent chaining.</returns>
    public TestFunctionContext WithRequestBody<T>(T body)
    {
        Items[FunctionContextKeys.RequestBody] = JsonSerializer.Serialize(body, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        // Ensure InstanceServices is set so GetValidatedBodyAsync can resolve
        // IValidator<T> without throwing ArgumentNullException.
        // ReSharper disable once NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract
        instanceServices ??= new ServiceCollection().BuildServiceProvider();

        return this;
    }

    /// <summary>
    /// Sets the response content type for content negotiation.
    /// Defaults to <c>application/json</c> if not called.
    /// </summary>
    /// <param name="contentType">The response content type.</param>
    /// <returns>This context for fluent chaining.</returns>
    public TestFunctionContext WithResponseContentType(string contentType = "application/json")
    {
        Items[FunctionContextKeys.ResponseContentType] = contentType;
        return this;
    }

    /// <summary>
    /// Registers a recording stand-in for the SDK's internal bindings feature, so code that calls
    /// <c>context.GetInvocationResult()</c> works in tests, and returns a function that reads
    /// the value that code published as the invocation result.
    /// </summary>
    /// <returns>A function returning the published invocation result, or null if none was set.</returns>
    public Func<object?> RecordInvocationResult()
    {
        var feature = RecordingFunctionBindingsFeature.Create();
        features.Set(RecordingFunctionBindingsFeature.FeatureType, feature);
        return () => RecordingFunctionBindingsFeature.GetInvocationResult(feature);
    }

    /// <summary>
    /// Configures <see cref="InstanceServices"/> with the specified service provider.
    /// Use this when the function under test resolves services from DI
    /// (e.g., <c>IValidator&lt;T&gt;</c> for body validation).
    /// </summary>
    /// <param name="provider">The service provider to use.</param>
    /// <returns>This context for fluent chaining.</returns>
    public TestFunctionContext WithServices(IServiceProvider provider)
    {
        InstanceServices = provider;
        return this;
    }

    /// <summary>
    /// Builds a <see cref="ServiceCollection"/>, registers the given services,
    /// and configures <see cref="InstanceServices"/>.
    /// </summary>
    /// <param name="configure">Action to register services.</param>
    /// <returns>This context for fluent chaining.</returns>
    public TestFunctionContext WithServices(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        configure(services);
        InstanceServices = services.BuildServiceProvider();
        return this;
    }

    /// <summary>
    /// Creates a fully configured <see cref="Mock{HttpRequestData}"/> with support
    /// for query parameters, headers, and <see cref="HttpRequestData.CreateResponse"/>.
    /// The returned mock's <c>CreateResponse(statusCode)</c> produces a
    /// <see cref="TestHttpResponseData"/> that has a writable <c>Body</c> stream,
    /// settable <c>StatusCode</c>, and a real <c>Headers</c> collection.
    /// </summary>
    /// <param name="queryParams">Optional query string parameters.</param>
    /// <param name="route">Optional route URL (defaults to <c>https://localhost/api/assets</c>).</param>
    /// <returns>A configured mock request ready for function invocation.</returns>
    public Mock<HttpRequestData> CreateMockHttpRequest(
        NameValueCollection? queryParams = null,
        string route = "https://localhost/api/assets")
    {
        var mockRequest = new Mock<HttpRequestData>(this);

        mockRequest.SetupGet(r => r.Url).Returns(new Uri(route));
        mockRequest.SetupGet(r => r.Query).Returns(queryParams ?? new NameValueCollection());
        mockRequest.SetupGet(r => r.Headers).Returns(new HttpHeadersCollection());

        // CreateResponse(HttpStatusCode) is an extension method that internally
        // calls the abstract CreateResponse() then sets StatusCode on the result.
        // We mock the parameterless version since that's the only virtual member.
        mockRequest
            .Setup(r => r.CreateResponse())
            .Returns(() => new TestHttpResponseData(this, HttpStatusCode.OK));

        // Also register as the IHttpRequestDataFeature so middleware
        // calling GetHttpRequestDataAsync() gets this request.
        features.Set<IHttpRequestDataFeature>(
            new TestHttpRequestDataFeature(mockRequest.Object));

        return mockRequest;
    }
}

// =============================================================================
// TestHttpResponseData
// =============================================================================

/// <summary>
/// Concrete <see cref="HttpResponseData"/> implementation for unit tests.
/// Provides a writable <see cref="MemoryStream"/> body and real
/// <see cref="HttpHeadersCollection"/> so that serialization extensions
/// can write response data without any additional mock setup.
/// </summary>
internal sealed class TestHttpResponseData : HttpResponseData
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TestHttpResponseData"/> class.
    /// </summary>
    /// <param name="context">The function context that owns this response.</param>
    /// <param name="statusCode">The initial HTTP status code.</param>
    public TestHttpResponseData(FunctionContext context, HttpStatusCode statusCode)
        : base(context)
    {
        StatusCode = statusCode;
        Headers = new HttpHeadersCollection();
        Body = new MemoryStream();
    }

    /// <inheritdoc/>
    public override HttpStatusCode StatusCode { get; set; }

    /// <inheritdoc/>
    public override HttpHeadersCollection Headers { get; set; }

    /// <inheritdoc/>
    public override Stream Body { get; set; }

    /// <inheritdoc/>
    public override HttpCookies Cookies => throw new NotImplementedException(
        "Cookies are not supported in TestHttpResponseData");
}

/// <summary>
/// Returns null for HTTP request data, simulating a non-HTTP trigger or missing request.
/// Prevents NullReferenceException when middleware calls GetHttpRequestDataAsync().
/// </summary>
internal class NullHttpRequestDataFeature : IHttpRequestDataFeature
{
    public ValueTask<HttpRequestData?> GetHttpRequestDataAsync(FunctionContext context)
    {
        return ValueTask.FromResult<HttpRequestData?>(null);
    }
}

/// <summary>
/// Returns a pre-configured <see cref="HttpRequestData"/> for testing middleware
/// that reads HTTP request data (e.g., Authorization header for JWT parsing).
/// </summary>
internal class TestHttpRequestDataFeature(HttpRequestData requestData) : IHttpRequestDataFeature
{
    public ValueTask<HttpRequestData?> GetHttpRequestDataAsync(FunctionContext context)
    {
        return ValueTask.FromResult<HttpRequestData?>(requestData);
    }
}

/// <summary>
/// Minimal IInvocationFeatures implementation for unit testing.
/// </summary>
internal class TestInvocationFeatures : IInvocationFeatures
{
    private readonly Dictionary<Type, object> features = new();

    public void Set<T>(T instance)
    {
        features[typeof(T)] = instance!;
    }

    /// <summary>Registers <paramref name="instance"/> as the feature of a type only known at run time.</summary>
    public void Set(Type featureType, object instance)
    {
        features[featureType] = instance;
    }

    public T? Get<T>()
    {
        return features.TryGetValue(typeof(T), out var value) ? (T)value : default;
    }

    public IEnumerator<KeyValuePair<Type, object>> GetEnumerator() => features.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
