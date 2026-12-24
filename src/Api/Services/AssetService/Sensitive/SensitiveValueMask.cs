using RajFinancial.Shared.Contracts.Assets;

namespace RajFinancial.Api.Services.AssetService.Sensitive;

/// <summary>
///     Computes the visible suffix of protected values and renders the masked form from it. Responses
///     are built from suffixes only.
/// </summary>
internal static class SensitiveValueMask
{
    /// <summary>How many characters of an account number, routing number or EIN stay visible.</summary>
    public const int DefaultVisibleCharacters = 4;

    /// <summary>How many characters of a VIN stay visible.</summary>
    public const int VinVisibleCharacters = 6;

    /// <summary>Nothing of a value shorter than this is shown.</summary>
    public const int MinimumLengthToShow = 8;

    private const string DEFAULT_MASK = "••••";
    private const string VIN_MASK = "•••••••••••";

    /// <summary>
    ///     Reduces full values to their visible suffixes. A value that is too short leaves an empty
    ///     text: it exists, but nothing of it is shown.
    /// </summary>
    public static SensitiveValueSet ToSuffixes(SensitiveValueSet values) => new()
    {
        AccountNumber = Suffix(values.AccountNumber, DefaultVisibleCharacters),
        RoutingNumber = Suffix(values.RoutingNumber, DefaultVisibleCharacters),
        Ein = Suffix(values.Ein, DefaultVisibleCharacters),
        Vin = Suffix(values.Vin, VinVisibleCharacters)
    };

    /// <summary>Renders the stored suffixes as the masked values of a response.</summary>
    public static AssetSensitiveDto ToDto(string? suffixesJson)
    {
        var suffixes = SensitiveValueSet.FromJson(suffixesJson);
        return new AssetSensitiveDto
        {
            AccountNumber = Render(suffixes.AccountNumber, DEFAULT_MASK),
            RoutingNumber = Render(suffixes.RoutingNumber, DEFAULT_MASK),
            Ein = Render(suffixes.Ein, DEFAULT_MASK),
            Vin = Render(suffixes.Vin, VIN_MASK)
        };
    }

    private static string? Suffix(string? value, int visible)
    {
        if (value is null)
            return null;

        var text = value.Trim();
        return text.Length >= MinimumLengthToShow ? text[^visible..] : string.Empty;
    }

    private static SensitiveValueDto Render(string? suffix, string mask) =>
        suffix is null ? new SensitiveValueDto() : new SensitiveValueDto { HasValue = true, Masked = mask + suffix };
}
