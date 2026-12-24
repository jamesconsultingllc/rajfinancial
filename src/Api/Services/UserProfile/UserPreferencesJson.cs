using System.Text.Json;
using System.Text.Json.Nodes;
using RajFinancial.Shared.Contracts.Auth;

namespace RajFinancial.Api.Services.UserProfile;

/// <summary>
/// Reads and writes the JSON stored in <c>UserProfile.PreferencesJson</c>.
/// </summary>
public static class UserPreferencesJson
{
    private const string LOCALE_PROPERTY = "locale";
    private const string TIMEZONE_PROPERTY = "timezone";
    private const string CURRENCY_PROPERTY = "currency";
    private const string DISPLAY_NAME_SET_BY_USER_PROPERTY = "displayNameSetByUser";
    private const string DEFAULT_LOCALE = "en-US";
    private const string DEFAULT_TIMEZONE = "America/New_York";
    private const string DEFAULT_CURRENCY = "USD";

    // A repeated property would otherwise throw on first access rather than on parse.
    private static readonly JsonDocumentOptions ParseOptions = new() { AllowDuplicateProperties = false };

    /// <summary>
    /// Returns the saved locale, time zone and currency, with the defaults
    /// ("en-US", "America/New_York", "USD") for anything missing or unreadable.
    /// </summary>
    public static (string Locale, string Timezone, string Currency) Read(string? preferencesJson)
    {
        var preferences = ParseObject(preferencesJson);

        return (
            ReadString(preferences, LOCALE_PROPERTY, DEFAULT_LOCALE),
            ReadString(preferences, TIMEZONE_PROPERTY, DEFAULT_TIMEZONE),
            ReadString(preferences, CURRENCY_PROPERTY, DEFAULT_CURRENCY));
    }

    /// <summary>
    /// Returns <c>true</c> once the user has changed their display name, after which
    /// the token's <c>name</c> claim no longer replaces it.
    /// </summary>
    public static bool IsDisplayNameSetByUser(string? preferencesJson) =>
        ParseObject(preferencesJson)[DISPLAY_NAME_SET_BY_USER_PROPERTY] is JsonValue value
        && value.TryGetValue(out bool setByUser)
        && setByUser;

    /// <summary>
    /// Applies the preferences the request carries to the stored JSON, keeping
    /// every other one.
    /// </summary>
    public static string Merge(
        string? preferencesJson, UpdateProfileRequest request, bool displayNameSetByUser)
    {
        var preferences = ParseObject(preferencesJson);
        foreach (var (property, value) in new[]
        {
            (LOCALE_PROPERTY, request.Locale),
            (TIMEZONE_PROPERTY, request.Timezone),
            (CURRENCY_PROPERTY, request.Currency)
        })
        {
            if (value is not null)
            {
                preferences[property] = value;
            }
        }

        preferences[DISPLAY_NAME_SET_BY_USER_PROPERTY] = displayNameSetByUser;

        return preferences.ToJsonString();
    }

    private static string ReadString(JsonObject preferences, string property, string fallback) =>
        preferences[property] is JsonValue value && value.TryGetValue(out string? text) ? text : fallback;

    private static JsonObject ParseObject(string? preferencesJson)
    {
        if (string.IsNullOrWhiteSpace(preferencesJson))
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(preferencesJson, documentOptions: ParseOptions) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
