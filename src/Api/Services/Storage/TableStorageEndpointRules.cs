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
    // The one public-cloud Table service host suffix: the diagnostic, the exact-text check and the endpoint handed to
    // the SDK all use this constant, so the host that validation accepts is the host the client contacts.
    private const string PUBLIC_TABLE_HOST_SUFFIX = ".table.core.windows.net";
    private const string ACCOUNT_GROUP = "account";
    private const string HOST_SUFFIX_GROUP = "suffix";

    // Storage account names are 3-24 letters and digits, and the only explicit port allowed is the https default. Strings,
    // because the generated regex needs a constant pattern.
    private const string MIN_ACCOUNT_NAME_LENGTH = "3";
    private const string MAX_ACCOUNT_NAME_LENGTH = "24";
    private const string HTTPS_DEFAULT_PORT = "443";

    /// <summary>Value-free validation message, appended to the setting key by callers.</summary>
    public const string InvalidEndpointMessage =
        "must be a bare Azure Table Storage endpoint of the form 'https://<account>" + PUBLIC_TABLE_HOST_SUFFIX + "/' " +
        "(public cloud, https, default port, no path, query, SAS, fragment or user info). " + TableStorageAuthenticationRules.ValueNotShown;

    // Account names are case-insensitive, matched with ASCII classes only and no IgnoreCase, so no Unicode case folding
    // can map other characters onto the account. The account ends at the first dot, and everything from there to the
    // optional port and slash is the host suffix, which TryNormalize compares ordinally with PUBLIC_TABLE_HOST_SUFFIX.
    [GeneratedRegex(
        @"^https://(?<" + ACCOUNT_GROUP + @">[A-Za-z0-9]{" + MIN_ACCOUNT_NAME_LENGTH + "," + MAX_ACCOUNT_NAME_LENGTH + @"})" +
        @"(?<" + HOST_SUFFIX_GROUP + @">(?:\.[a-z]+)+)(?::" + HTTPS_DEFAULT_PORT + @")?/?\z",
        RegexOptions.CultureInvariant)]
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
        if (!match.Success || !string.Equals(match.Groups[HOST_SUFFIX_GROUP].Value, PUBLIC_TABLE_HOST_SUFFIX, StringComparison.Ordinal))
            return false;

        var account = match.Groups[ACCOUNT_GROUP].Value.ToLowerInvariant();
        endpoint = new Uri($"{Uri.UriSchemeHttps}{Uri.SchemeDelimiter}{account}{PUBLIC_TABLE_HOST_SUFFIX}/", UriKind.Absolute);
        return true;
    }
}
