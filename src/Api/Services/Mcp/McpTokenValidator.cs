using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using RajFinancial.Api.Services.Ai.Safety;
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
internal sealed class McpTokenValidator(
    McpOptions options,
    IConfigurationManager<OpenIdConnectConfiguration> signingKeys,
    McpRefusalLog refusals)
{
    private const int MAXIMUM_TOKEN_CHARACTERS = 16 * 1024;
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    private readonly JwtSecurityTokenHandler handler = new()
    {
        MapInboundClaims = false,
        MaximumTokenSizeInBytes = MAXIMUM_TOKEN_CHARACTERS,
    };

    public async Task<(McpTokenOutcome Outcome, McpCaller? Caller)> ValidateAsync(
        string token, CancellationToken cancellationToken)
    {
        ClaimsPrincipal? principal;
        try
        {
            principal = await VerifyAsync(token, cancellationToken);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            var reason = ex is SecurityTokenExpiredException
                ? McpRefusalReason.TokenExpired
                : McpRefusalReason.InvalidToken;
            return RefuseUnverified(McpTokenOutcome.Invalid, reason, ex.GetType().Name);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException)
        {
            return RefuseUnverified(
                McpTokenOutcome.Unavailable, McpRefusalReason.SigningKeysUnavailable, ex.GetType().Name);
        }

        return principal is null
            ? RefuseUnverified(McpTokenOutcome.Unavailable, McpRefusalReason.IssuerMismatch)
            : Authorize(principal);
    }

    /// <summary>
    ///     The token's claims once its signature and lifetime are verified, or <c>null</c> when the keys
    ///     come from a document of another issuer and nothing was verified.
    /// </summary>
    private async Task<ClaimsPrincipal?> VerifyAsync(string token, CancellationToken cancellationToken)
    {
        var configuration = await signingKeys.GetConfigurationAsync(cancellationToken);
        if (!VerifyIssuer(configuration))
        {
            return null;
        }

        try
        {
            return Validate(token, configuration);
        }
        catch (SecurityTokenSignatureKeyNotFoundException)
        {
            // The issuer may have rotated its keys since they were cached.
            signingKeys.RequestRefresh();
            configuration = await signingKeys.GetConfigurationAsync(cancellationToken);
            return VerifyIssuer(configuration) ? Validate(token, configuration) : null;
        }
    }

    // Who the verified token names, and whether that caller may use this endpoint.
    private (McpTokenOutcome Outcome, McpCaller? Caller) Authorize(ClaimsPrincipal principal)
    {
        // The signature is verified from here on, so a refusal may say whose token it was. The client
        // is written down only as a listed one or an ID, never as free text.
        var hasObjectId = Guid.TryParseExact(Single(principal, JwtClaimNames.Oid), "D", out var user)
                          && user != Guid.Empty;
        var callerHash = hasObjectId ? CallerSubjectHasher.Hash(user.ToString("D")) : null;
        var clientId = Single(principal, "azp");
        var namedClient = clientId is not null
                          && (options.AllowedClientIds.Contains(clientId) || Guid.TryParseExact(clientId, "D", out _))
            ? clientId
            : null;

        if (!hasObjectId || principal.HasClaim("idtyp", "app"))
        {
            return Refuse(McpTokenOutcome.Invalid, McpRefusalReason.NotAUser, callerHash, namedClient);
        }

        // The object id names a user of one directory only, so the token must be of that one.
        if (!Guid.TryParse(Single(principal, "tid"), out var tenant) || tenant != options.TenantId)
        {
            return Refuse(McpTokenOutcome.Invalid, McpRefusalReason.WrongTenant, callerHash, namedClient);
        }

        if (clientId is null || !options.AllowedClientIds.Contains(clientId))
        {
            return Refuse(McpTokenOutcome.UnknownClient, McpRefusalReason.UnknownClient, callerHash, namedClient);
        }

        var scopes = Single(principal, "scp")?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return scopes?.Contains(McpOptions.Scope, StringComparer.Ordinal) == true
            ? (McpTokenOutcome.Accepted, new McpCaller(user.ToString("D"), clientId))
            : Refuse(McpTokenOutcome.InsufficientScope, McpRefusalReason.MissingScope, callerHash, namedClient);
    }

    // The keys must come from the configured issuer's own document, or nothing is verified. Another
    // one is asked for again, so a corrected document is picked up; the manager limits how often.
    private bool VerifyIssuer(OpenIdConnectConfiguration configuration)
    {
        if (string.Equals(configuration.Issuer, options.Issuer, StringComparison.Ordinal))
        {
            return true;
        }

        signingKeys.RequestRefresh();
        return false;
    }

    private ClaimsPrincipal Validate(string token, OpenIdConnectConfiguration configuration)
    {
        var parameters = new TokenValidationParameters
        {
            ValidIssuer = options.Issuer,
            ValidAudience = options.Audience,
            IssuerSigningKeys = configuration.SigningKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            ClockSkew = ClockSkew,
        };
        try
        {
            return handler.ValidateToken(token, parameters, out _);
        }
        // For a header member of the wrong JSON type the library throws exceptions of other kinds, a
        // JsonException or a NullReferenceException among them. The keys are loaded by now, so
        // whatever fails here is the token's fault.
        catch (Exception ex) when (ex is not (SecurityTokenException or ArgumentException))
        {
            throw new SecurityTokenMalformedException("The token could not be read.");
        }
    }

    private static string? Single(ClaimsPrincipal principal, string type)
    {
        var values = principal.FindAll(type).Take(2).ToList();
        return values.Count == 1 ? values[0].Value : null;
    }

    private (McpTokenOutcome, McpCaller?) RefuseUnverified(
        McpTokenOutcome outcome, string reason, string? errorType = null)
    {
        refusals.RecordAnonymous(reason, errorType);
        return (outcome, null);
    }

    private (McpTokenOutcome, McpCaller?) Refuse(
        McpTokenOutcome outcome, string reason, string? callerHash, string? clientId)
    {
        refusals.Record(reason, callerHash, clientId);
        return (outcome, null);
    }
}
