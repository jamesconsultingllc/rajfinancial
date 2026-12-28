using System.Diagnostics;
using AwesomeAssertions;
using RajFinancial.Api.Observability;
using Xunit;

namespace RajFinancial.Api.Tests.Observability;

/// <summary>
///     Unit tests for <see cref="CrossCuttingActivityEnricher" /> verifying:
///     listener tags new activities from <c>RajFinancial.*</c> sources, ignores
///     out-of-family sources, retroactively tags ancestors via
///     <see cref="CrossCuttingActivityEnricher.EnrichAlreadyActiveAncestors" />,
///     and that <see cref="CrossCuttingActivityEnricher.Register" /> is idempotent.
/// </summary>
public class CrossCuttingActivityEnricherTests
{
    private static readonly ActivitySource DomainSource = new("RajFinancial.Tests");
    private static readonly ActivitySource ForeignSource = new("Other.Vendor.Foo");

    // Ensures the test ActivitySources are sampled. Without this, StartActivity
    // returns null because no listener voted to record.
#pragma warning disable IDE0052, S1144 // Field is intentionally kept alive to root the ActivityListener for the lifetime of the test class.
    private static readonly ActivityListener AlwaysOn = RegisterAlwaysOnListener();
#pragma warning restore IDE0052, S1144

    public CrossCuttingActivityEnricherTests()
    {
        // Ensure the production listener is registered for every test in this class.
        CrossCuttingActivityEnricher.Register();
    }

    [Fact]
    public void NewActivity_FromDomainSource_ReceivesAmbientTags()
    {
        var userId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var routeValues = new Dictionary<string, string> { ["id"] = "abc-123" };
        var ambient = new AmbientRequestContextValue(
            UserId: userId,
            TenantId: tenantId,
            UserRole: "Advisor",
            RouteTemplate: "GetAssetById",
            RouteValues: routeValues);

        using var _ = AmbientRequestContext.Push(ambient);

        using var activity = DomainSource.StartActivity("Test.Op");

        activity.Should().NotBeNull("the always-on listener must record this activity");
        activity!.GetTagItem("user.id").Should().Be(userId.ToString());
        activity.GetTagItem("user.tenant_id").Should().Be(tenantId.ToString());
        activity.GetTagItem("user.role").Should().Be("Advisor");
        activity.GetTagItem("route.template").Should().Be("GetAssetById");
        activity.GetTagItem("route.id").Should().Be("abc-123");
    }

    [Fact]
    public void NewActivity_FromForeignSource_DoesNotReceiveAmbientTags()
    {
        var ambient = new AmbientRequestContextValue(
            UserId: Guid.NewGuid(),
            TenantId: null,
            UserRole: null,
            RouteTemplate: null,
            RouteValues: null);

        using var _ = AmbientRequestContext.Push(ambient);

        using var activity = ForeignSource.StartActivity("Foreign.Op");

        activity.Should().NotBeNull();
        activity!.GetTagItem("user.id").Should().BeNull(
            "the cross-cutting enricher must not tag activities outside the RajFinancial.* family");
    }

    [Fact]
    public void NoAmbientContext_NewActivity_HasNoUserTags()
    {
        using var activity = DomainSource.StartActivity("Test.NoAmbient");

        activity.Should().NotBeNull();
        activity!.GetTagItem("user.id").Should().BeNull();
        activity.GetTagItem("user.tenant_id").Should().BeNull();
    }

    [Fact]
    public void EnrichAlreadyActiveAncestors_TagsCurrentAndParents()
    {
        using var parent = DomainSource.StartActivity("Parent.Op");
        parent.Should().NotBeNull();
        parent!.GetTagItem("user.id").Should().BeNull("ambient was empty when parent started");

        var userId = Guid.NewGuid();
        var ambient = new AmbientRequestContextValue(
            UserId: userId, TenantId: null, UserRole: null,
            RouteTemplate: null, RouteValues: null);
        using var _ = AmbientRequestContext.Push(ambient);

        CrossCuttingActivityEnricher.EnrichAlreadyActiveAncestors();

        parent.GetTagItem("user.id").Should().Be(userId.ToString());
    }

    [Fact]
    public void Push_RestoresPriorValueOnDispose()
    {
        AmbientRequestContext.Current.Should().BeNull();

        var first = new AmbientRequestContextValue(Guid.NewGuid(), null, null, null, null);
        using (AmbientRequestContext.Push(first))
        {
            AmbientRequestContext.Current.Should().Be(first);

            var second = new AmbientRequestContextValue(Guid.NewGuid(), null, null, null, null);
            using (AmbientRequestContext.Push(second))
            {
                AmbientRequestContext.Current.Should().Be(second);
            }

            AmbientRequestContext.Current.Should().Be(first, "inner scope must restore prior on dispose");
        }

        AmbientRequestContext.Current.Should().BeNull("outer scope must restore null on dispose");
    }

    [Fact]
    public void Register_IsIdempotent()
    {
        var attachedBefore = CrossCuttingActivityEnricher.ListenersAttached;

        CrossCuttingActivityEnricher.Register();
        CrossCuttingActivityEnricher.Register();
        CrossCuttingActivityEnricher.Register();

        var attachedAfter = CrossCuttingActivityEnricher.ListenersAttached;
        (attachedAfter - attachedBefore).Should().BeLessThanOrEqualTo(1,
            "Register() must attach at most one ActivityListener regardless of how many times it is called");

        var userId = Guid.NewGuid();
        var ambient = new AmbientRequestContextValue(userId, null, null, null, null);
        using var _ = AmbientRequestContext.Push(ambient);
        using var activity = DomainSource.StartActivity("Test.Idempotent");

        activity.Should().NotBeNull();
        var tagCount = 0;
        foreach (var tag in activity!.TagObjects)
        {
            if (tag.Key == "user.id") tagCount++;
        }
        tagCount.Should().Be(1, "exactly one user.id tag entry must remain regardless of how many times Register is called");
    }

    private static ActivityListener RegisterAlwaysOnListener()
    {
        var listener = new ActivityListener
        {
            // Scope strictly to this test class's sources. A wide listener would
            // enable real activities on production ActivitySources elsewhere in
            // the test process and break tests that rely on activities being
            // null (e.g., AuthenticationMiddlewareTests' mock FunctionContext
            // does not populate FunctionDefinition).
            ShouldListenTo = source =>
                source.Name == "RajFinancial.Tests" ||
                source.Name == "Other.Vendor.Foo",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }
}
