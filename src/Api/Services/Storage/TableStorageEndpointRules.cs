using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace RajFinancial.Api.Services.Storage;

/// <summary>
/// Validation and normalization for the Table service endpoint used by the keyless
/// (managed-identity) Table Storage path.
/// </summary>
/// <remarks>
/// <para>
/// Only a bare public-cloud endpoint, <c>https://&lt;account&gt;.table.core.windows.net/</c>,
/// is accepted, so a bearer token for <c>https://storage.azure.com</c> can only ever be sent to
/// Azure Table Storage. The configured text itself must have that exact shape (optionally
/// without the trailing slash or with <c>:443</c>), so nothing a URI parser would normalize
/// away is accepted: paths (including dot segments), queries (including SAS tokens), fragments,
/// user info, other ports, whitespace, escapes and non-ASCII characters are all rejected.
/// Sovereign clouds, Cosmos DB Table API and emulators are out of scope for this path (they keep
/// the connection-string mode).
/// </para>
/// <para>
/// <b>Privacy:</b> callers must never echo the configured value in messages — it may carry a
/// SAS signature. <see cref="InvalidEndpointMessage"/> is value-free.
/// </para>
/// </remarks>
internal static partial class TableStorageEndpointRules
{
    /// <summary>Value-free validation message, appended to the setting key by callers.</summary>
    public const string InvalidEndpointMessage =
        "must be a bare Azure Table Storage endpoint of the form 'https://<account>.table.core.windows.net/' " +
        "(public cloud, https, default port, no path, query, SAS, fragment or user info). The configured value is not shown.";

    // Storage account names are 3-24 letters and digits (case-insensitive). ASCII classes only and
    // no IgnoreCase, so no Unicode case folding can map other characters onto the account.
    [GeneratedRegex(@"^https://(?<account>[A-Za-z0-9]{3,24})\.table\.core\.windows\.net(?::443)?/?\z", RegexOptions.CultureInvariant)]
    private static partial Regex BareTableEndpointRegex();

    /// <summary>
    /// Returns <c>true</c> and the normalized <c>https://&lt;account&gt;.table.core.windows.net/</c>
    /// endpoint when <paramref name="value"/> satisfies every rule above; otherwise <c>false</c>.
    /// </summary>
    public static bool TryNormalize(string? value, [NotNullWhen(true)] out Uri? endpoint)
    {
        endpoint = null;

        if (value is null)
            return false;

        var match = BareTableEndpointRegex().Match(value);
        if (!match.Success)
            return false;

        var account = match.Groups["account"].Value.ToLowerInvariant();
        endpoint = new Uri($"{Uri.UriSchemeHttps}://{account}.table.core.windows.net/", UriKind.Absolute);
        return true;
    }
}
