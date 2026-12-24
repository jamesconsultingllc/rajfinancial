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

    /// <summary>
    /// Returns <c>true</c> once the user has changed their display name, after which
    /// the token's <c>name</c> claim no longer replaces it.
    /// </summary>
    public static bool IsDisplayNameSetByUser(string? preferencesJson) =>
        ParseObject(preferencesJson)[DISPLAY_NAME_SET_BY_USER_PROPERTY] is JsonValue value
        && value.TryGetValue(out bool setByUser)
        && setByUser;

    /// <summary>
    /// Builds the JSON to store after the user saves their profile.
    /// </summary>
    public static string Write(UpdateProfileRequest request, bool displayNameSetByUser)
    {
        var preferences = new JsonObject
        {
            [LOCALE_PROPERTY] = request.Locale,
            [TIMEZONE_PROPERTY] = request.Timezone,
            [CURRENCY_PROPERTY] = request.Currency,
            [DISPLAY_NAME_SET_BY_USER_PROPERTY] = displayNameSetByUser
        };

        return preferences.ToJsonString();
    }

    private static JsonObject ParseObject(string? preferencesJson)
    {
        if (string.IsNullOrWhiteSpace(preferencesJson))
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(preferencesJson) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
