using System.Reflection;
using FluentAssertions;
using RajFinancial.Client.Core.Configuration;

namespace RajFinancial.Client.Core.Tests.Configuration;

// ============================================================================
// Drift guard for ClientObservabilityDomains. Mirrors the API-side guard in
// tests/Architecture.Tests/ObservabilityDomainsTests.cs:24-37 by reflecting
// over the const string fields and asserting set-equality with the public
// `All` registry. Adding a new domain without updating `All` will fail this
// test instead of silently dropping the domain from OTel registration.
// ============================================================================

/// <summary>
/// Tests for <see cref="ClientObservabilityDomains"/>. Ensures the registry is
/// in lockstep with the declared const fields and that names follow the
/// documented convention.
/// </summary>
public sealed class ClientObservabilityDomainsTests
{
    [Fact]
    public void All_Reflects_Every_Declared_Const_String_Field()
    {
        var declared = typeof(ClientObservabilityDomains)
            .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        ClientObservabilityDomains.All
            .ToHashSet(StringComparer.Ordinal)
            .SetEquals(declared)
            .Should().BeTrue(
                "ClientObservabilityDomains.All must stay in lockstep with the declared const fields. " +
                "Declared: {0}. In .All: {1}.",
                string.Join(", ", declared.OrderBy(x => x)),
                string.Join(", ", ClientObservabilityDomains.All.OrderBy(x => x)));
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

