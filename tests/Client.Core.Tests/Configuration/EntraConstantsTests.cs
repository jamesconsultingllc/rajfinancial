using FluentAssertions;
using RajFinancial.Client.Core.Configuration;

namespace RajFinancial.Client.Core.Tests.Configuration;

/// <summary>
/// Smoke tests for the <see cref="EntraConstants"/> registry. These guard against
/// accidental edits that break OAuth — the values must parse as valid identifiers
/// and the scope list must include the OIDC basics.
/// </summary>
public sealed class EntraConstantsTests
{
    [Fact]
    public void Authority_IsAbsoluteHttpsUri()
    {
        Uri.TryCreate(EntraConstants.Authority, UriKind.Absolute, out var uri)
            .Should().BeTrue("authority must be an absolute URI");
        uri!.Scheme.Should().Be(Uri.UriSchemeHttps);
    }

    [Fact]
    public void TenantId_IsValidGuid()
    {
        Guid.TryParse(EntraConstants.TenantId, out _).Should().BeTrue();
    }

    [Fact]
    public void ClientId_IsValidGuid()
    {
        Guid.TryParse(EntraConstants.ClientId, out _).Should().BeTrue();
    }

    [Fact]
    public void RedirectUri_IsLoopback()
    {
        Uri.TryCreate(EntraConstants.RedirectUri, UriKind.Absolute, out var uri)
            .Should().BeTrue();
        uri!.Host.Should().Be("localhost");
    }

    [Fact]
    public void LoginScopes_IncludeOidcBasics()
    {
        EntraConstants.LoginScopes.Should().Contain("openid")
            .And.Contain("profile")
            .And.Contain("offline_access");
    }

    [Fact]
    public void ApiScope_IsAbsoluteApiUri()
    {
        EntraConstants.ApiScope.Should().StartWith("api://");
    }
}
