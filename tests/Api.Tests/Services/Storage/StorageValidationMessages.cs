namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>Fragments of the storage settings' validation messages that the tests pin, kept independent of the production text.</summary>
internal static class StorageValidationMessages
{
    public const string NotADefinedValue = "not a defined value";
    public const string HalfAppliedSwitch = "half-applied switch";
    public const string ValueNotShown = "The configured value is not shown.";

    /// <summary>The message for a key configured as a section, after the key itself.</summary>
    public const string SectionShapedSuffix = " must be a single value, not a section with child keys. " + ValueNotShown;
}
