using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using RajFinancial.Api.Services.Auth;

namespace RajFinancial.Api.Services.Mcp;

internal enum McpTokenOutcome
{
    /// <summary>Not a valid token of a signed-in user for this endpoint: 401.</summary>
    Invalid,

    /// <summary>A valid token of an application that is not on the list: 403.</summary>
    UnknownClient,

    /// <summary>A valid token without the read scope, which includes app-only tokens: 403.</summary>
    InsufficientScope,

    /// <summary>The signing keys could not be loaded, so nothing can be verified: 503.</summary>
    Unavailable,

    Accepted,
}

/// <summary>An accepted caller: the user's object id and the client application.</summary>
internal sealed record McpCaller(string ObjectId, string ClientId);

/// <summary>
///     The MCP endpoint's own authentication policy, separate from the API's: its issuer, its
///     audience, one read scope, a list of client applications and a signed-in user of the API's own
///     directory. There is no unsigned or development variant.
/// </summary>
internal sealed partial class McpTokenValidator(
    McpOptions options,
    IConfigurationManager<OpenIdConnectConfiguration> signingKeys,
    ILogger<McpTokenValidator> logger)
{
    private const int MAXIMUM_TOKEN_CHARACTERS = 16 * 1024;
    private const string ISSUER_MISMATCH = "issuer_mismatch";
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    private readonly JwtSecurityTokenHandler handler = new()
    {
        MapInboundClaims = false,
        MaximumTokenSizeInBytes = MAXIMUM_TOKEN_CHARACTERS,
    };

    public async Task<(McpTokenOutcome Outcome, McpCaller? Caller)> ValidateAsync(
        string token, CancellationToken cancellationToken)
    {
        ClaimsPrincipal principal;
        try
        {
            var configuration = await signingKeys.GetConfigurationAsync(cancellationToken);
            if (!IsOfTheIssuer(configuration))
            {
                return Refuse(McpTokenOutcome.Unavailable, ISSUER_MISMATCH);
            }

            try
            {
                principal = Validate(token, configuration);
            }
            catch (SecurityTokenSignatureKeyNotFoundException)
            {
                // The issuer may have rotated its keys since they were cached.
                signingKeys.RequestRefresh();
                configuration = await signingKeys.GetConfigurationAsync(cancellationToken);
                if (!IsOfTheIssuer(configuration))
                {
                    return Refuse(McpTokenOutcome.Unavailable, ISSUER_MISMATCH);
                }

                principal = Validate(token, configuration);
            }
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            return Refuse(McpTokenOutcome.Invalid, ex.GetType().Name);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException)
        {
            return Refuse(McpTokenOutcome.Unavailable, ex.GetType().Name);
        }

        var objectId = Single(principal, JwtClaimNames.Oid);
        if (!Guid.TryParseExact(objectId, "D", out var user) || user == Guid.Empty
            || principal.HasClaim("idtyp", "app"))
        {
            return Refuse(McpTokenOutcome.Invalid, "not_a_user");
        }

        // The object id names a user of one directory only, so the token must be of that one.
        if (!Guid.TryParse(Single(principal, "tid"), out var tenant) || tenant != options.TenantId)
        {
            return Refuse(McpTokenOutcome.Invalid, "wrong_tenant");
        }

        var clientId = Single(principal, "azp");
        if (clientId is null || !options.AllowedClientIds.Contains(clientId))
        {
            return Refuse(McpTokenOutcome.UnknownClient, "unknown_client");
        }

        var scopes = Single(principal, "scp")?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return scopes?.Contains(McpOptions.Scope, StringComparer.Ordinal) == true
            ? (McpTokenOutcome.Accepted, new McpCaller(user.ToString("D"), clientId))
            : Refuse(McpTokenOutcome.InsufficientScope, "missing_scope");
    }

    // The keys must come from the configured issuer's own document, or nothing is verified.
    private bool IsOfTheIssuer(OpenIdConnectConfiguration configuration) =>
        string.Equals(configuration.Issuer, options.Issuer, StringComparison.Ordinal);

    private ClaimsPrincipal Validate(string token, OpenIdConnectConfiguration configuration) =>
        handler.ValidateToken(
            token,
            new TokenValidationParameters
            {
                ValidIssuer = options.Issuer,
                ValidAudience = options.Audience,
                IssuerSigningKeys = configuration.SigningKeys,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                ValidateIssuerSigningKey = true,
                ClockSkew = ClockSkew,
            },
            out _);

    private static string? Single(ClaimsPrincipal principal, string type)
    {
        var values = principal.FindAll(type).Take(2).ToList();
        return values.Count == 1 ? values[0].Value : null;
    }

    private (McpTokenOutcome, McpCaller?) Refuse(McpTokenOutcome outcome, string reason)
    {
        LogRefused(outcome, reason);
        return (outcome, null);
    }

    [LoggerMessage(EventId = 5601, Level = LogLevel.Warning,
        Message = "MCP token refused: outcome={Outcome} reason={Reason}")]
    private partial void LogRefused(McpTokenOutcome outcome, string reason);
}
