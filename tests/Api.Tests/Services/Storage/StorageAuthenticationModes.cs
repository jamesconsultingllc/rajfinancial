namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Values the tests configure for either store's <c>Authentication</c> selector. The mode names are
/// literals on purpose, independent of the production enum, so renaming a mode fails these tests
/// instead of silently orphaning configured values.
/// </summary>
internal static class StorageAuthenticationModes
{
    public const string ConnectionString = "ConnectionString";
    public const string SystemAssignedManagedIdentity = "SystemAssignedManagedIdentity";

    /// <summary>A number that is not a defined mode; <see cref="UndefinedNumberText"/> is the same number as configured text.</summary>
    public const int UndefinedNumber = 7;

    /// <summary>The configured text of <see cref="UndefinedNumber"/>.</summary>
    public const string UndefinedNumberText = "7";

    /// <summary>A defined number followed by an embedded NUL, which must not bind.</summary>
    public const string NumberWithTrailingNul = "1\u0000";
}
