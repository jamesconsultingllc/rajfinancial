namespace RajFinancial.Api.Services.Storage;

/// <summary>Whether a Table Storage store may create its table on first use.</summary>
internal enum TableProvisioning
{
    /// <summary>The table must already exist; a missing table surfaces as a storage failure.</summary>
    RequireExisting = 0,

    /// <summary>Call <c>CreateIfNotExistsAsync</c> once on first use (connection-string path only).</summary>
    CreateIfMissing = 1,
}
