using System.Collections.Immutable;
using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.Azure.Functions.Worker;
using Moq;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Observability;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
///     Unit tests for <see cref="TelemetryEnrichmentMiddleware"/> against the
///     ActivityListener-based architecture: the middleware pushes route fields
///     into <see cref="AmbientRequestContext"/> and retro-tags
///     <see cref="Activity.Current"/>; <see cref="CrossCuttingActivityEnricher"/>
///     applies the tags. User-identity tags are owned by
///     <c>AuthenticationMiddleware</c> and covered by
///     <c>CrossCuttingActivityEnricherTests</c>.
/// </summary>
public sealed class TelemetryEnrichmentMiddlewareTests
{
    // The production CrossCuttingActivityEnricher listens to the RajFinancial.*
    // family, so we name our test source accordingly to exercise the real path.
    private static readonly ActivitySource TestActivitySource = new("RajFinancial.TelemetryEnrichmentTests");

    static TelemetryEnrichmentMiddlewareTests()
    {
        // Register the production enricher (idempotent).
        CrossCuttingActivityEnricher.Register();

        // Provide a sampling listener so our test source produces real activities.
        ActivitySource.AddActivityListener(new ActivityListener
        {
            ShouldListenTo = source => source.Name == TestActivitySource.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = _ => { },
            ActivityStopped = _ => { },
        });
    }

    [Fact]
    public async Task Tags_route_template_with_function_name_for_http_triggers()
    {
        var context = new BindingDataFunctionContext()
            .WithFunctionDefinition("GetAssetById", "httpTrigger");

        using var activity = TestActivitySource.StartActivity("test");
        activity.Should().NotBeNull();

        var middleware = new TelemetryEnrichmentMiddleware();
        await middleware.Invoke(context, _ => Task.CompletedTask);

        activity!.GetTagItem("route.template").Should().Be("GetAssetById");
    }

    [Fact]
    public async Task Skips_route_template_for_non_http_triggers()
    {
        var context = new BindingDataFunctionContext()
            .WithFunctionDefinition("OnTimerTick", "timerTrigger");

        using var activity = TestActivitySource.StartActivity("test");
        var middleware = new TelemetryEnrichmentMiddleware();
        await middleware.Invoke(context, _ => Task.CompletedTask);

        activity!.GetTagItem("route.template").Should().BeNull();
    }

    [Fact]
    public async Task Skips_route_values_for_non_http_triggers()
    {
        // Non-HTTP triggers (queue/timer/blob) may expose binding data with
        // keys that collide with our HTTP route allow-list (`id`, `roleId`,
        // `userId`), but those values are not route parameters. Tagging
        // them as `route.id` etc. would mislead dashboards into joining
        // unrelated message-id values onto HTTP route metrics.
        var context = new BindingDataFunctionContext(new Dictionary<string, object?>
        {
            ["id"] = Guid.NewGuid(),
            ["userId"] = Guid.NewGuid(),
        }).WithFunctionDefinition("OnQueueMessage", "queueTrigger");

        using var activity = TestActivitySource.StartActivity("test");
        var middleware = new TelemetryEnrichmentMiddleware();
        await middleware.Invoke(context, _ => Task.CompletedTask);

        activity!.GetTagItem("route.id").Should().BeNull();
        activity.GetTagItem("route.userId").Should().BeNull();
    }

    [Fact]
    public async Task Tags_allow_listed_route_values_from_binding_data()
    {
        // Real Azure Functions HTTP triggers populate `id` and `roleId` from
        // route templates like `entities/{id}/roles/{roleId}`. Earlier
        // semantic names (assetId/entityId/grantId) never appear in BindingData.
        var id = Guid.NewGuid();
        var roleId = Guid.NewGuid();
        var context = new BindingDataFunctionContext(new Dictionary<string, object?>
        {
            ["id"] = id,
            ["roleId"] = roleId,
            ["someUnrelatedKey"] = "ignored",
            ["assetId"] = "should-be-ignored",
        }).WithFunctionDefinition("GetEntityRole", "httpTrigger");

        using var activity = TestActivitySource.StartActivity("test");
        var middleware = new TelemetryEnrichmentMiddleware();
        await middleware.Invoke(context, _ => Task.CompletedTask);

        activity!.GetTagItem("route.id").Should().Be(id.ToString());
        activity.GetTagItem("route.roleId").Should().Be(roleId.ToString());
        activity.GetTagItem("route.someUnrelatedKey").Should().BeNull();
        activity.GetTagItem("route.assetId").Should().BeNull();
    }

    [Fact]
    public async Task Preserves_user_fields_from_outer_ambient_scope()
    {
        // AuthenticationMiddleware pushes user fields before TelemetryEnrichmentMiddleware
        // runs. AugmentRoute must preserve them.
        var userId = Guid.NewGuid();
        var outer = new AmbientRequestContextValue(
            UserId: userId,
            TenantId: null,
            UserRole: "Advisor",
            RouteTemplate: null,
            RouteValues: null);
        using var outerScope = AmbientRequestContext.Push(outer);

        var context = new BindingDataFunctionContext()
            .WithFunctionDefinition("GetThing", "httpTrigger");

        using var activity = TestActivitySource.StartActivity("test");
        var middleware = new TelemetryEnrichmentMiddleware();
        await middleware.Invoke(context, _ => Task.CompletedTask);

        // After Invoke returns, the inner Augment scope has been disposed,
        // but the tags on the activity persist. Assert on the activity.
        activity!.GetTagItem("user.id").Should().Be(userId.ToString());
        activity.GetTagItem("user.role").Should().Be("Advisor");
        activity.GetTagItem("route.template").Should().Be("GetThing");
    }

    [Fact]
    public async Task Is_no_op_when_no_active_activity_or_route()
    {
        // No StartActivity → Activity.Current null. With no HTTP trigger, no
        // route values, the middleware must pass through cleanly.
        Activity.Current = null;
        var context = new BindingDataFunctionContext();

        var middleware = new TelemetryEnrichmentMiddleware();
        var act = async () => await middleware.Invoke(context, _ => Task.CompletedTask);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Calls_next_exactly_once()
    {
        var context = new BindingDataFunctionContext();
        var callCount = 0;

        using var activity = TestActivitySource.StartActivity("test");
        var middleware = new TelemetryEnrichmentMiddleware();
        await middleware.Invoke(context, _ =>
        {
            callCount++;
            return Task.CompletedTask;
        });

        callCount.Should().Be(1);
    }
}

/// <summary>
///     Test FunctionContext that exposes an in-memory <see cref="BindingContext"/>
///     so route-value tagging can be exercised.
/// </summary>
internal sealed class BindingDataFunctionContext : FunctionContext
{
    private readonly Dictionary<object, object> items = new();
    private readonly TestBindingContext bindingContext;
    private FunctionDefinition? functionDefinition;

    public BindingDataFunctionContext(IReadOnlyDictionary<string, object?>? bindingData = null)
    {
        bindingContext = new TestBindingContext(bindingData ?? new Dictionary<string, object?>());
    }

    public BindingDataFunctionContext WithFunctionDefinition(string name, string triggerType)
    {
        var binding = new Mock<BindingMetadata>();
        binding.SetupGet(b => b.Name).Returns("req");
        binding.SetupGet(b => b.Type).Returns(triggerType);
        binding.SetupGet(b => b.Direction).Returns(BindingDirection.In);

        var inputBindings = new Dictionary<string, BindingMetadata>
        {
            ["req"] = binding.Object,
        }.ToImmutableDictionary();

        var def = new Mock<FunctionDefinition>();
        def.SetupGet(d => d.Name).Returns(name);
        def.SetupGet(d => d.InputBindings).Returns(inputBindings);

        functionDefinition = def.Object;
        return this;
    }

    public override IDictionary<object, object> Items
    {
        get => items;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            items.Clear();
            foreach (var pair in value)
            {
                items[pair.Key] = pair.Value;
            }
        }
    }

    public override BindingContext BindingContext => bindingContext;

    public override string InvocationId => Guid.NewGuid().ToString();
    public override string FunctionId => "test-fn";
    public override TraceContext TraceContext => null!;
#pragma warning disable CS8764
    public override RetryContext? RetryContext => null;
#pragma warning restore CS8764
    public override IServiceProvider InstanceServices { get; set; } = null!;
    public override FunctionDefinition FunctionDefinition => functionDefinition!;
    public override IInvocationFeatures Features => null!;
    public override CancellationToken CancellationToken => CancellationToken.None;

    private sealed class TestBindingContext(IReadOnlyDictionary<string, object?> data) : BindingContext
    {
        public override IReadOnlyDictionary<string, object?> BindingData => data;
    }
}
