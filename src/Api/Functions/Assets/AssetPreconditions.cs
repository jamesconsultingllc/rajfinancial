using Microsoft.Azure.Functions.Worker.Http;
using RajFinancial.Api.Middleware;
using RajFinancial.Api.Middleware.Exception;
using RajFinancial.Api.Services.AssetService;
using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Functions.Assets;

/// <summary>
///     Reads the asset version that a change is based on.
/// </summary>
internal static class AssetPreconditions
{
    private const string VERSION_REQUIRED_MESSAGE =
        "Send the asset's version in the If-Match header, as a quoted entity tag.";

    private const string VERSION_INVALID_MESSAGE =
        "The If-Match header must hold one quoted version exactly as the API returned it.";

    /// <summary>
    ///     Returns the version in <c>If-Match</c>. The header is checked before any asset is read, so
    ///     the answer says nothing about whether the asset exists.
    /// </summary>
    /// <exception cref="PreconditionException">The header is missing.</exception>
    /// <exception cref="ValidationException">The header does not hold one version.</exception>
    public static string RequireVersion(HttpRequestData request)
    {
        if (!request.Headers.TryGetValues(HttpHeaderNames.IfMatch, out var values))
            throw new PreconditionException(AssetErrorCodes.VersionRequired, VERSION_REQUIRED_MESSAGE) { IsMissing = true };

        if (values.ToArray() is not [var value] || !AssetVersion.TryParseEntityTag(value, out var version))
        {
            throw new ValidationException(
                VERSION_INVALID_MESSAGE,
                new Dictionary<string, object> { [HttpHeaderNames.IfMatch] = new List<string> { VERSION_INVALID_MESSAGE } })
            {
                ErrorCode = AssetErrorCodes.VersionInvalid
            };
        }

        return version;
    }
}
