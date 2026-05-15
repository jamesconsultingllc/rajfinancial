using FluentAssertions;
using RajFinancial.Client.Core.Configuration;

namespace RajFinancial.Client.Core.Tests.Configuration;

/// <summary>
/// Tests for <see cref="ClientObservabilityDomains"/>. Mirrors the pattern used by
/// the API-side <c>ObservabilityDomainsTests</c>: ensures the registry is in sync
/// with the listed constants and that names follow the documented convention.
/// </summary>
public sealed class ClientObservabilityDomainsTests
{
    [Fact]
    public void All_ContainsEveryDeclaredDomain()
    {
        ClientObservabilityDomains.All.Should().Contain(new[]
        {
            ClientObservabilityDomains.Bootstrap,
            ClientObservabilityDomains.Auth,
            ClientObservabilityDomains.Http,
        });
    }

    [Fact]
    public void All_ContainsNoDuplicates()
    {
        ClientObservabilityDomains.All.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void DomainNames_StartWithExpectedPrefix()
    {
        ClientObservabilityDomains.All.Should().OnlyContain(name =>
            name.StartsWith("RajFinancial.Client.", StringComparison.Ordinal));
    }
}
