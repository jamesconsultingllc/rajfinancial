using FluentAssertions;
using RajFinancial.Client.Core.Services.Auth;

namespace RajFinancial.Client.Core.Tests.Services.Auth;

/// <summary>Unit tests for the <see cref="AuthState"/> record.</summary>
public sealed class AuthStateTests
{
    [Fact]
    public void SignedOut_HasExpectedDefaults()
    {
        AuthState.SignedOut.IsAuthenticated.Should().BeFalse();
        AuthState.SignedOut.DisplayName.Should().BeEmpty();
        AuthState.SignedOut.Username.Should().BeEmpty();
        AuthState.SignedOut.ObjectId.Should().BeEmpty();
    }

    [Fact]
    public void Equality_TreatsRecordsWithSameFieldsAsEqual()
    {
        var a = new AuthState(true, "Jane Doe", "jane@example.com", "oid-123");
        var b = new AuthState(true, "Jane Doe", "jane@example.com", "oid-123");

        a.Should().Be(b);
        (a == b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Fact]
    public void Equality_DifferentFieldsAreNotEqual()
    {
        var a = new AuthState(true, "Jane", "jane@example.com", "oid-1");
        var b = new AuthState(true, "Jane", "jane@example.com", "oid-2");

        a.Should().NotBe(b);
    }

    [Fact]
    public void SignedOut_IsSharedInstance()
    {
        var first = AuthState.SignedOut;
        var second = AuthState.SignedOut;
        ReferenceEquals(first, second).Should().BeTrue();
    }
}
