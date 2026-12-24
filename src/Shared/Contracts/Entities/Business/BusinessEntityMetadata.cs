using System.Text.Json;
using System.Text.Json.Serialization;
using MemoryPack;

namespace RajFinancial.Shared.Contracts.Entities.Business;

/// <summary>
///     Business-specific metadata stored as a JSON column on the Entity table.
/// </summary>
[MemoryPackable]
public sealed partial record BusinessEntityMetadata
{
    /// <summary>Legal formation type (LLC, S-Corp, etc.).</summary>
    public BusinessFormationType EntityFormationType { get; init; }

    /// <summary>
    ///     Retired. Read from requests only so that they can be refused; it is never stored or returned.
    ///     The Employer Identification Number is sent as <c>sensitive.ein</c>.
    /// </summary>
    [JsonPropertyName("ein")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RetiredEin { get; init; }

    /// <summary>
    ///     An EIN that an earlier API version stored in the metadata JSON as <c>Ein</c>. Read from the
    ///     database only, so it can be moved to the protected values or removed. It is internal, so no
    ///     serializer binds or writes it.
    /// </summary>
    [MemoryPackIgnore]
    [JsonIgnore]
    internal string? LegacyEin { get; set; }

    /// <summary>Dun &amp; Bradstreet DUNS number.</summary>
    public string? DunsNumber { get; init; }

    /// <summary>North American Industry Classification System code.</summary>
    public string? NaicsCode { get; init; }

    /// <summary>Industry description.</summary>
    public string? Industry { get; init; }

    /// <summary>State where the entity was formed.</summary>
    public string? StateOfFormation { get; init; }

    /// <summary>Date of formation or incorporation.</summary>
    public DateTimeOffset? FormationDate { get; init; }

    /// <summary>Fiscal year-end month (1–12). Null defaults to December.</summary>
    public int? FiscalYearEnd { get; init; }

    /// <summary>Registered agent name.</summary>
    public string? RegisteredAgentName { get; init; }

    /// <summary>Annual revenue (for classification purposes).</summary>
    public decimal? AnnualRevenue { get; init; }

    /// <summary>Number of employees.</summary>
    public int? NumberOfEmployees { get; init; }

    /// <summary>IRS tax classification.</summary>
    public TaxClassification? TaxClassification { get; init; }

    /// <summary>State registrations (SOS filings, annual reports).</summary>
    public List<StateRegistration>? Registrations { get; init; }

    /// <summary>JSON members the metadata does not define. A protected value among them is refused.</summary>
    [MemoryPackIgnore]
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnrecognizedMembers { get; init; }

    /// <summary>Names the type only, so no value reaches a log through formatting.</summary>
    public override string ToString() => nameof(BusinessEntityMetadata);
}
