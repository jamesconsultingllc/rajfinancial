using Microsoft.Azure.Functions.Worker.Http;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.Versioning;
using RajFinancial.Shared.Contracts.Assets;
using RajFinancial.Shared.Contracts.Entities;

namespace RajFinancial.Api.Functions;

/// <summary>
///     Reads the version that a change is based on.
/// </summary>
internal static class VersionPreconditions
{
    private const string VERSION_INVALID_MESSAGE =
        "The If-Match header must hold one quoted version exactly as the API returned it.";

    /// <summary>The version of an asset in <c>If-Match</c>.</summary>
    /// <inheritdoc cref="Require" path="/exception"/>
    public static string RequireAssetVersion(HttpRequestData request) =>
        Require(request, "asset", AssetErrorCodes.VersionRequired, AssetErrorCodes.VersionInvalid);

    /// <summary>The version of an entity in <c>If-Match</c>.</summary>
    /// <inheritdoc cref="Require" path="/exception"/>
    public static string RequireEntityVersion(HttpRequestData request) =>
        Require(request, "entity", EntityErrorCodes.VersionRequired, EntityErrorCodes.VersionInvalid);

    /// <summary>
    ///     Returns the version in <c>If-Match</c>. The header is checked before any record is read, so
    ///     the answer says nothing about whether the record exists.
    /// </summary>
    /// <exception cref="PreconditionException">The header is missing.</exception>
    /// <exception cref="ValidationException">The header does not hold one version.</exception>
    private static string Require(HttpRequestData request, string record, string requiredCode, string invalidCode)
    {
        if (!request.Headers.TryGetValues(HttpHeaderNames.IfMatch, out var values))
        {
            throw new PreconditionException(
                requiredCode, $"Send the {record}'s version in the If-Match header, as a quoted entity tag.")
            {
                IsMissing = true
            };
        }

        if (values.ToArray() is not [var value] || !RecordVersion.TryParseEntityTag(value, out var version))
        {
            throw new ValidationException(
                VERSION_INVALID_MESSAGE,
                new Dictionary<string, object> { [HttpHeaderNames.IfMatch] = new List<string> { VERSION_INVALID_MESSAGE } })
            {
                ErrorCode = invalidCode
            };
        }

        return version;
    }
}
