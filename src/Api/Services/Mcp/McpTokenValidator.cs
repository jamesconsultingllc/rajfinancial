using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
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
    McpSigningKeys signingKeys,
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
        Verification verified;
        try
        {
            verified = await VerifyAsync(token, cancellationToken);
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

        if (verified.FailureType is { } failureType)
        {
            return RefuseUnverified(McpTokenOutcome.Invalid, McpRefusalReason.TokenCheckFailed, failureType);
        }

        return verified.Principal is null
            ? RefuseUnverified(McpTokenOutcome.Unavailable, McpRefusalReason.IssuerMismatch)
            : Authorize(verified.Principal);
    }

    private async Task<Verification> VerifyAsync(string token, CancellationToken cancellationToken)
    {
        var configuration = await signingKeys.GetAsync(cancellationToken);
        if (!VerifyIssuer(configuration))
        {
            return default;
        }

        try
        {
            return Validate(token, configuration);
        }
        catch (SecurityTokenSignatureKeyNotFoundException)
        {
            // The issuer may have rotated its keys since they were cached.
            signingKeys.RequestRefresh();
            configuration = await signingKeys.GetAsync(cancellationToken);
            return VerifyIssuer(configuration) ? Validate(token, configuration) : default;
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

    private Verification Validate(string token, OpenIdConnectConfiguration configuration)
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
            return new Verification(handler.ValidateToken(token, parameters, out _));
        }
        // A header member of the wrong JSON type: the token's fault.
        catch (JsonException)
        {
            throw new SecurityTokenMalformedException("The token could not be read.");
        }
        // The library throws other kinds for some tokens, a NullReferenceException among them, and so
        // does a fault of our own, a disposed key for one. They cannot be told apart here, so the
        // token is refused and the kind of failure is recorded under a reason of its own.
        catch (Exception ex) when (ex is not (SecurityTokenException or ArgumentException))
        {
            return new Verification(FailureType: ex.GetType().Name);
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

    // The claims of a verified token, or the kind of failure that stopped the check. Neither when the
    // keys come from a document of another issuer and nothing was checked.
    private readonly record struct Verification(ClaimsPrincipal? Principal = null, string? FailureType = null);
}
