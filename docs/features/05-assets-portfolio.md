# 05 — Assets & Portfolio

> Asset entity hierarchy, 12 asset types with typed metadata, depreciation, disposal, valuation, documents, sensitive field handling, and tier limits.

**ADO Tracking:** [Epic #331 — 05 - Assets & Portfolio Management](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/331)

| # | Feature | State |
|---|---------|-------|
| [332](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/332) | Assets Page UI | In Progress |
| [333](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/333) | Asset Form & CRUD UI | New |
| [334](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/334) | Asset Service & API | Done |

---

## Overview

RAJ Financial tracks **12 asset types** with typed metadata. Each type has its own `sealed record` metadata class. The hierarchy enables:

- **FinancialAccount** intermediate layer sharing `accountNumber` + `institutionName`
- **Per-type validation** with one validator per metadata record
- **Per-type forms** in the UI (each asset type renders its own metadata section)
- **Type-safe serialization** via discriminated `AssetType` enum

---

## Type Hierarchy

```
BaseAsset (abstract — core fields + depreciation, disposal, valuation, audit)
├── Vehicle               → VehicleMetadata
├── RealEstate            → RealEstateMetadata
├── Business              → BusinessMetadata
├── PersonalProperty      → PersonalPropertyMetadata
├── Collectible           → CollectibleMetadata
├── IntellectualProperty  → IntellectualPropertyMetadata
├── Other                 → OtherAssetMetadata
└── FinancialAccount (abstract — accountNumber, institutionName)
    ├── Investment        → InvestmentMetadata (with Holding, VestingEvent)
    ├── Retirement        → RetirementMetadata (with EmployerMatchTier)
    ├── BankAccount       → BankAccountMetadata
    ├── Insurance         → InsuranceMetadata (with PolicyRider)
    └── Cryptocurrency    → CryptocurrencyMetadata (with CryptoHolding)
```

### AssetType Enum

```csharp
public enum AssetType
{
    RealEstate           = 0,
    Vehicle              = 1,
    Investment           = 2,
    Retirement           = 3,
    BankAccount          = 4,
    Insurance            = 5,
    Business             = 6,
    PersonalProperty     = 7,
    Collectible          = 8,
    Cryptocurrency       = 9,
    IntellectualProperty = 10,
    Other                = 99   // Values 11–98 reserved
}
```

---

## BaseAsset (Abstract)

EF Core maps all 12 types using **TPH (Table-Per-Hierarchy)** with `AssetType` as discriminator.

### Tenant Isolation

BaseAsset carries **both** `UserId` and `TenantId` (unlike Contact which uses `UserId` only). This enables future advisor-client data sharing within a tenant.

### Core Fields

| Field | C# Type | Required | Notes |
|-------|---------|----------|-------|
| `id` | `Guid` | Auto | Primary key |
| `userId` | `string` | Yes | Owner (Entra Object ID) |
| `tenantId` | `string` | Yes | Tenant scope |
| `name` | `string` | **Yes** | Max 200 chars |
| `type` | `AssetType` | **Yes** | Enum discriminator |
| `currentValue` | `decimal?` | No | ≥ 0. UI shows "Value Unknown" when null |
| `description` | `string?` | No | Max 2000 chars |
| `purchasePrice` | `decimal?` | No | ≥ 0 |
| `purchaseDate` | `DateTimeOffset?` | No | |
| `location` | `string?` | No | Max 500 chars |
| `isDepreciable` | `bool` | Yes | Computed from type + user toggle |
| `isDisposed` | `bool` | Yes | Default: false |
| `hasBeneficiaries` | `bool` | Yes | Computed from AssetContactLink records where Role == Beneficiary |
| `createdAt` | `DateTimeOffset` | Auto | |
| `updatedAt` | `DateTimeOffset?` | Auto | |

### Depreciation Fields (only when `isDepreciable`)

| Field | C# Type | Notes |
|-------|---------|-------|
| `depreciationMethod` | `DepreciationMethod?` | None, StraightLine, DecliningBalance, Macrs |
| `salvageValue` | `decimal?` | ≥ 0 |
| `usefulLifeMonths` | `int?` | > 0 |
| `inServiceDate` | `DateTimeOffset?` | |
| `accumulatedDepreciation` | `decimal?` | Computed at read time |
| `bookValue` | `decimal?` | Computed at read time |
| `monthlyDepreciation` | `decimal?` | Computed at read time |
| `depreciationPercentComplete` | `decimal?` | 0.0–1.0, computed |

```csharp
public enum DepreciationMethod
{
    None             = 0,
    StraightLine     = 1,
    DecliningBalance = 2,
    Macrs            = 3
}
```

**Depreciable asset types** (user can toggle):

| Type | Default Depreciable | Rationale |
|------|---------------------|-----------|
| Vehicle | Yes | Standard auto depreciation |
| RealEstate | Yes (rental/commercial) | IRS schedules |
| PersonalProperty | Yes (some) | Electronics, furniture depreciate; jewelry doesn't |
| IntellectualProperty | Yes | Patents amortize over useful life |
| Business | No | Business value isn't depreciated directly |
| Other | Toggle | Depends on what it is |
| All Financial types | No | Financial instruments don't depreciate |

### Disposal Fields (only when `isDisposed`)

| Field | C# Type | Notes |
|-------|---------|-------|
| `disposalDate` | `DateTimeOffset?` | Not before `purchaseDate` |
| `disposalPrice` | `decimal?` | |
| `disposalNotes` | `string?` | |

### Valuation Fields

| Field | C# Type | Notes |
|-------|---------|-------|
| `marketValue` | `decimal?` | ≥ 0 |
| `lastValuationDate` | `DateTimeOffset?` | |

### Navigation Properties

```csharp
/// <summary>Navigation to AssetContactLink records (beneficiaries, co-owners, etc.).</summary>
public ICollection<AssetContactLink> ContactLinks { get; set; } = [];

/// <summary>Navigation to AssetDocument records.</summary>
public ICollection<AssetDocument> Documents { get; set; } = [];
```

---

## FinancialAccount (Abstract)

Intermediate abstract type for asset types that represent accounts at financial institutions.

**Inheritors**: Investment, Retirement, BankAccount, Insurance, Cryptocurrency

| Field | C# Type | Required | Notes |
|-------|---------|----------|-------|
| `sensitive.accountNumber` | protected value | No | Max 100. Masked in API responses; see [Sensitive Field Handling](#sensitive-field-handling) |
| `institutionName` | `string` | **Yes** (for financial types) | Max 200. e.g. Fidelity, Chase, Coinbase |

---

## 12 Asset Types — Metadata Records

Each type has a `sealed record` metadata class. Metadata is stored as a **typed property** on the DTO, discriminated by `AssetType`. See the full field listings and C# class definitions in [ASSET_TYPE_SPECIFICATIONS.md](../ASSET_TYPE_SPECIFICATIONS.md).

### Summary Table

| # | Type | Metadata Record | Inherits From | Key Fields | Depreciable |
|---|------|-----------------|---------------|------------|-------------|
| 1 | Vehicle | `VehicleMetadata` | BaseAsset | make, model, year, mileage | Yes |
| 2 | RealEstate | `RealEstateMetadata` | BaseAsset | address, propertyType, sqft, beds/baths | Yes |
| 3 | Investment | `InvestmentMetadata` | FinancialAccount | accountType, holdings[], RSU vesting | No |
| 4 | Retirement | `RetirementMetadata` | FinancialAccount | accountType, employerMatchTiers[], vesting% | No |
| 5 | BankAccount | `BankAccountMetadata` | FinancialAccount | bankAccountType, apy, maturityDate, term | No |
| 6 | Insurance | `InsuranceMetadata` | FinancialAccount | policyType, cashValue, deathBenefit, riders[] | No |
| 7 | Business | `BusinessMetadata` | BaseAsset | entityType, ownership%, registrations[] | No |
| 8 | PersonalProperty | `PersonalPropertyMetadata` | BaseAsset | category, condition, brand, insuredValue | Toggle |
| 9 | Collectible | `CollectibleMetadata` | BaseAsset | category, condition, grade, provenance | No |
| 10 | Cryptocurrency | `CryptocurrencyMetadata` | FinancialAccount | walletType, cryptoHoldings[] | No |
| 11 | IntellectualProperty | `IntellectualPropertyMetadata` | BaseAsset | ipType, registrationNumber, royaltyRate | Yes |
| 12 | Other | `OtherAssetMetadata` | BaseAsset | category, customFields (key-value) | Toggle |

### Metadata Architecture

Metadata records are **immutable DTOs** (`sealed record`), not EF entities. The API has one `metadata` property of type `IAssetMetadata?` on both requests and both responses. In the database it is one JSON column, `Assets.MetadataJson`.

In JSON, `type` inside `metadata` selects the record. Its value is the `AssetType` name:

```json
{
  "name": "Sample",
  "type": "Vehicle",
  "currentValue": 1000,
  "metadata": { "type": "Vehicle", "make": "Test Motors", "model": "Sample", "year": 2024 }
}
```

MemoryPack uses the union tags on `IAssetMetadata` instead.

- `metadata.type` must match the asset's `type`.
- Metadata is optional. An update that sends it replaces all of it, so a single detail is removed by leaving it out of `metadata`. An update without `metadata` (or with `null`) keeps the stored details, unless the asset type changes: then the details of the earlier type are removed.
- Dates must be from 1000-01-01 to 9998-12-31. This also applies to `purchaseDate`, `inServiceDate` and `lastValuationDate`.
- Stored metadata that cannot be read is left out of the response, and the asset ID is logged.
- An unknown `type`, an unknown member or a missing required member is answered with 400 `VALIDATION_FAILED`.

### Nested Records (Arrays within Metadata)

Several metadata types contain nested arrays of sub-records:

| Metadata | Nested Record | Purpose |
|----------|---------------|---------|
| `InvestmentMetadata` | `Holding` | Brokerage positions (ticker, shares, costBasis, currentPrice) |
| `InvestmentMetadata` | `VestingEvent` | RSU vesting schedule entries (date, shares) |
| `RetirementMetadata` | `EmployerMatchTier` | Tiered employer match (matchPercent, onFirst) |
| `InsuranceMetadata` | `PolicyRider` | Policy add-ons (riderType, value, annualCost) |
| `BusinessMetadata` | `StateRegistration` | State filings (state, sosNumber, isFormationState) |
| `CryptocurrencyMetadata` | `CryptoHolding` | Coin/token positions (symbol, quantity, staking) |

### Shared Enum

```csharp
/// <summary>
/// Shared condition enum for PersonalProperty and Collectible types.
/// </summary>
public enum ItemCondition
{
    Mint, Excellent, Good, Fair, Poor
}
```

---

## Sensitive Field Handling

### Principle

The API never returns a full protected value. It returns a masked form and whether a value is stored. The names and other text a user types are not written to logs.

### Sensitive Fields Registry

| Asset Type | Field | Visible | Example |
|------------|-------|---------|---------|
| Any | `accountNumber` | Last 4 characters | `••••1234` |
| Insurance | `accountNumber` (policy number) | Last 4 characters | `••••A789` |
| BankAccount | `routingNumber` | Last 4 digits | `••••6780` |
| Business | `ein` | Last 4 digits | `••••1234` |
| Vehicle | `vin` | Last 6 characters | `•••••••••••123456` |

Nothing of a value shorter than 8 characters is shown (`••••`). License plates, serial numbers and certificate numbers are ordinary metadata.

### API Pattern

Responses (create, update, list and detail) carry a `sensitive` block with all four fields, in JSON and in MemoryPack, whoever the caller is:

```json
{
  "sensitive": {
    "accountNumber": { "hasValue": true, "masked": "••••1234" },
    "routingNumber": { "hasValue": false },
    "ein": { "hasValue": false },
    "vin": { "hasValue": false }
  }
}
```

Requests change a value with an explicit operation:

```json
{
  "sensitive": {
    "accountNumber": { "op": "replace", "value": "TEST-0000-1234" },
    "routingNumber": { "op": "clear" }
  }
}
```

| `op` | Effect | `value` |
|------|--------|---------|
| `keep` (default) | The stored value stays | Not allowed |
| `replace` | The value is stored | Required |
| `clear` | The stored value is removed | Not allowed |

- A field that is left out is kept, so an update that sends a response back changes nothing. `hasValue` and `masked` are ignored in a request.
- Any other unknown member of `sensitive` is rejected.
- `accountNumber`, `policyNumber`, `routingNumber`, `ein` and `vin` beside `sensitive`, at the top level of a request, are rejected with 400 and the name of the `sensitive` field to use.
- Create accepts `replace` only.
- A value that looks masked is rejected: any mask symbol (such as `•`, `●`, `·`, `*`, also full-width), `##`, `...`, four `X` in a row or three at the start. Spaces and hyphens are ignored in this check.
- A new routing number, EIN or VIN is accepted only on its own asset type. A type change keeps stored values until they are cleared, and `clear` works on every type.
- Formats: account number up to 100 characters; routing number 9 digits with a valid ABA checksum; EIN `XX-XXXXXXX`; VIN 17 letters and digits without I, O and Q.
- Protected values are not accepted inside `metadata`.
- Custom fields of type Other are checked for protected values: names such as account, policy, routing, tax ID or VIN, and names or values that contain a routing number (valid checksum, also with spaces between the digits), an EIN or Social Security number with its hyphens, or a VIN. The error says which `sensitive` field to use. This guards against mistakes; it is not a guarantee, and other free-text fields are not checked.

### Reveal Endpoint (planned, not available)

`GET /api/assets/{id}/sensitive/{fieldName}`

- Same authorization as parent asset (tenant + ownership)
- Returns decrypted, unmasked value
- **Audit-logged**: userId, assetId, fieldName, timestamp
- Response: `{ "fieldName": "accountNumber", "value": "123456781234" }`

### Storage

- `Assets.ProtectedValues` holds the full values as one JSON document. `Assets.ProtectedValueSuffixes` holds only the visible parts. Lists read the suffix column and never the full values.
- **The full values are not yet encrypted at rest by the application.** The registered `UnencryptedSensitiveValueProtector` returns them unchanged. `ISensitiveValueProtector` is the single place that converts to and from the stored form; encryption is added there by replacing that one registration.
- The earlier `Assets.AccountNumber` column keeps the values it had when `ProtectedValues` was added. The API does not read it, and replacing or clearing an account number empties it. It must be dropped before encryption is considered complete.
- An account number written by an earlier API version after the migration is only in the earlier column. `scripts/sql/copy-late-asset-account-numbers.sql` copies it to the new columns. Follow the release steps below; run it in each environment after the new version is live and no instance of the earlier version is running, and before the values are encrypted. It can be repeated and prints `RowsFound`.
- **The earlier column may be dropped only when a run of that script finds 0 rows.** An account number that was removed with the earlier version after the migration can't be recognized this way; it stays in `ProtectedValues` until it is cleared.
- Reverting the `AddAssetTypeDetailsAndProtectedValues` migration writes an account number back only where `Assets.AccountNumber` is empty, so a number saved by an earlier API version after the migration stays. A number cleared with such a version after the migration comes back and must be cleared again. If `ProtectEntityEin` is in the database too, it has to be reverted first: see [Reverting the asset and entity EIN migrations](#reverting-the-asset-and-entity-ein-migrations).
- Planned: application-level or column-level encryption with keys in Azure Key Vault.

### Release steps for `AddAssetTypeDetailsAndProtectedValues`

Stop the earlier version **before the migration starts**. If it is still running, a number removed with it comes back, and an older number saved with it can replace a newer one when the script runs.

1. Follow [Releasing while the Function App is stopped](12-entity-structure.md#releasing-while-the-function-app-is-stopped) to its end. The release isn't done until `Integration Tests (Dev)` has run.
2. As soon as the app has been started in those steps, run `scripts/sql/count-late-asset-account-numbers.sql`, which changes nothing, and expect `RowsFound` to be 0. Any other number means that an earlier version wrote after the migration. Check those assets with their owners before you run `copy-late-asset-account-numbers.sql`, because it overwrites the protected number.

If other migrations of the same release also ask for a stopped app, stop it once for all of them.

### Reverting the asset and entity EIN migrations

An earlier API version runs with the added columns in place, but it doesn't read them:

- A version from before `ProtectEntityEin` shows no protected EIN of an entity. Revert `ProtectEntityEin` first, before that version starts, if it has to show or use the EINs, or if it is going to stay: see [Reverting ProtectEntityEin](12-entity-structure.md#reverting-protectentityein).
- A version from before `AddAssetTypeDetailsAndProtectedValues` shows only what is in `Assets.AccountNumber`. Account numbers saved since the migration, the other protected values and the type details are unavailable in it.

The values stay in the database, and this version shows them again when it returns. Look for values written in the meantime then: run `scripts/sql/copy-late-entity-eins.sql` and `scripts/sql/count-late-asset-account-numbers.sql`, and ask the owners about each difference before you run `copy-late-asset-account-numbers.sql`, which overwrites the protected number. Revert when the earlier version needs the values, or when the columns have to go.

EF Core reverts the newest migration first, so the order is fixed. The asset migrations can't be reverted while `ProtectEntityEin` is still applied.

| Order | Migration | What the revert does |
|-------|-----------|----------------------|
| 1 | `AddEntityRowVersion` | Drops the versions of the entities. A version that a client read before is stale afterwards |
| 2 | `ProtectEntityEin` | Writes each EIN back into the entity's metadata, then drops the columns. It stops without changes when an EIN can't be written back |
| 3 | `AddAssetNameIndex` | Drops the index. No data is lost |
| 4 | `AddAssetRowVersion` | Drops the versions of the assets. A version that a client read before is stale afterwards |
| 5 | `AddAssetTypeDetailsAndProtectedValues` | Writes account numbers back where `Assets.AccountNumber` is empty, then drops the columns. Where `Assets.AccountNumber` holds a different number, that one stays and **the protected account number is lost**. **The type details (`metadata`) and the protected routing numbers, EINs, VINs and other values without an earlier column are lost** |

1. While the app is still running, resolve what would stop a revert or lose a value:
   - The entities that would stop the revert of `ProtectEntityEin`: see [Reverting ProtectEntityEin](12-entity-structure.md#reverting-protectentityein).
   - If you revert the asset migrations too, run `scripts/sql/count-late-asset-account-numbers.sql`, which changes nothing, and expect `RowsFound` to be 0. Any other number means that `Assets.AccountNumber` holds a number that is missing from the protected value or differs from it. The revert keeps the one in `Assets.AccountNumber` and drops the protected one without a message. Ask the owners of those assets which number is right. A `PUT` replaces the whole asset, so read it first with `GET /api/assets/{id}`, and send all its fields back to `PUT /api/assets/{id}` with its version in `If-Match` and the number in `sensitive.accountNumber` with `"op": "replace"`, or with `"op": "clear"` if there is none. Both empty the earlier column. Then run the script again.
2. Stop the Function App and check that no instance is running. This version doesn't work without the columns.
3. Repeat the checks of step 1, because data can have changed until the app stopped. If something has to be changed through the API, start the app, change it, and go on from step 2 again.
4. Take a backup, or note the restore point, just before the first revert. It is the only copy of the values that the reverts drop. **If the app is started again before the reverts are done, go back to step 2 and take a new one**: data saved in between isn't in the old one.
5. Revert `AddEntityRowVersion` and `ProtectEntityEin`, by going back to `AddAssetNameIndex`, and check that both succeeded. If `ProtectEntityEin` stopped, it changed nothing, but `AddEntityRowVersion` is already reverted. Resolve what it reports. If you need the app for that, apply the migrations again before you start it, and go back to step 2 afterwards. You can end here and go on with step 7: the version before `ProtectEntityEin` works with the asset columns.
6. Revert the three asset migrations, by going back to `AddUserProfileSubscriptionTier`.
7. Deploy the API version that matches the remaining migrations, then start the app.

The backup, and any database restored from it, holds full account numbers and EINs that the application doesn't encrypt. Give access only to the people who do the revert, and delete it when it is no longer needed.

When you run a generated script, use `Invoke-Sqlcmd` with `-AbortOnError -ErrorAction Stop`, so that nothing runs after an error. Try the steps on a copy of the database first.

### UI Pattern (planned with the reveal endpoint)

- **Eye icon** (👁) → fetch & reveal via separate API call
- Auto-hides after 30s (configurable)
- **Lock icon** (🔒) → re-mask immediately
- Opt-in "always show" per field in Settings > Privacy
- Full value never persisted in client state beyond active viewport

---

## Asset Documents

Any asset type can have N linked documents.

### AssetDocument Entity

```csharp
public sealed record AssetDocument
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid AssetId { get; init; }
    public required AssetDocumentType DocumentType { get; init; }
    public required string FileName { get; init; }
    public required string ContentType { get; init; }
    public required long FileSize { get; init; }
    public required string StorageUrl { get; init; }
    public string? Description { get; init; }
    public DateTimeOffset UploadedAt { get; init; }
}
```

### AssetDocumentType Enum

```csharp
public enum AssetDocumentType
{
    OperatingAgreement, ArticlesOfIncorporation, Amendment,
    SOSRegistration, Deed, Title, Registration, BillOfSale,
    PolicyDocument, BeneficiaryDesignation, AccountStatement,
    TaxDocument, Appraisal, Survey, ClosingDisclosure,
    PatentFiling, TrademarkCertificate, LicenseAgreement,
    Receipt, Warranty, Other
}
```

**Storage**: Azure Blob Storage. URLs not exposed to client — generated SAS tokens for download.

### Document API Endpoints

| Method | Route | Description |
|--------|-------|-------------|
| `GET` | `/api/assets/{id}/documents` | List documents for an asset |
| `POST` | `/api/assets/{id}/documents` | Upload document |
| `GET` | `/api/assets/{id}/documents/{docId}` | Get document metadata |
| `GET` | `/api/assets/{id}/documents/{docId}/download` | Download (SAS URL redirect) |
| `DELETE` | `/api/assets/{id}/documents/{docId}` | Delete document |

---

## API Endpoints

### Asset CRUD

| Method | Route | Description |
|--------|-------|-------------|
| `GET` | `/api/assets` | One page of assets, see [Lists and Pages](#lists-and-pages) |
| `GET` | `/api/assets/summary` | Counts and totals, see [Summary](#summary) |
| `GET` | `/api/assets/{id}` | Get asset detail with metadata |
| `POST` | `/api/assets` | Create asset (includes metadata by type) |
| `PUT` | `/api/assets/{id}` | Update asset + metadata |
| `DELETE` | `/api/assets/{id}` | Delete asset (cascades to AssetContactLink + Documents) |
| `POST` | `/api/assets/{id}/dispose` | Mark an asset as disposed, see [Disposal](#disposal) |
| `POST` | `/api/assets/{id}/restore` | Make a disposed asset active again, see [Disposal](#disposal) |

#### Lists and Pages

`GET /api/assets` returns `{ "items": [...], "nextCursor": "..." }`. `nextCursor` is missing on the last page.
All query parameters are optional:

| Parameter | Values | Default |
|-----------|--------|---------|
| `ownerUserId` | A user ID | The caller |
| `type` | Names or numbers of `AssetType`s, separated by commas, for example `Vehicle,RealEstate` | All types |
| `disposed` | `false` (active assets), `true` (disposed assets) or `all` | `false` |
| `sort` | `name`, `value` (current value) or `purchaseDate`; `-` in front for descending, as in `-value` | `name` |
| `limit` | 1 to 200 | 50 |
| `cursor` | `nextCursor` of the previous page, with the same filters and sort | The first page |

Assets that are equal in the sort column are ordered by ID, in the same direction. Assets without a
purchase date come last in both `purchaseDate` and `-purchaseDate`. `value` compares the stored amounts, which
have two decimal places.

A parameter that is unknown, repeated or empty, or has another value, is refused with `400` and never
ignored. Several types go in one `type`: an asset of any of them is returned, the order makes no difference,
a type given twice counts once, and more values than there are types are refused. Assets that are added,
changed or removed between two pages do not make a page repeat or skip any other asset. An asset that is
itself changed between two pages can move in the order, so it can appear twice or not at all. If the last
asset of a page has changed or been deleted, its cursor is refused with `400` `ASSET_CURSOR_INVALID`, and
so is a cursor sent with another sort: start again from the first page. A cursor used with other filters is
not refused; assets that sort before it are left out.

The cursor is opaque. It holds the sort and the ID and version of the last asset, never its name, value or
date, because URLs are logged.

#### Summary

`GET /api/assets/summary` takes only `ownerUserId` and has the same access rules as the list. It returns
[PortfolioSummaryDto](#portfoliosummarydto), added up in the database. As in the
[dashboard](07-dashboard-reporting.md), money totals cover active assets only: `totalValue`, `totalAssets` and
`byType` leave disposed assets out, and `disposedAssets` counts them.

#### Breaking Changes

A client written for the earlier API must change these requests:

| Request | Before | Now |
|---------|--------|-----|
| `GET /api/assets` | An array of all assets | One page, `{ "items": [...], "nextCursor": "..." }`, of 50 assets by default; see [Lists and Pages](#lists-and-pages) |
| `GET /api/assets?includeDisposed=true` | Adds disposed assets | Refused with `400`, like every unknown parameter; use `disposed=all` |
| `GET /api/assets` with an invalid `type` or `ownerUserId` | The value is ignored | Refused with `400` |
| `PUT` and `DELETE /api/assets/{id}` | No version | `If-Match` is required, otherwise `428`; see [Versions](#versions) |
| `POST /api/assets`, `PUT /api/assets/{id}` | `accountNumber` at the top level | Refused with `400`; send it in `sensitive`, see [Sensitive Field Handling](#sensitive-field-handling) |
| `PUT /api/assets/{id}` without an account number | Removes the number | Keeps it; to remove it, send `"op": "clear"` in `sensitive.accountNumber` |
| Dates and amounts outside the documented limits | Not checked | Refused with `400` |
| Every asset response | `accountNumber` in full | `sensitive.accountNumber`, masked |
| MemoryPack bodies | | The members changed, so use the regenerated types |

#### Versions

Every asset in a response has an opaque `version`. Responses for one asset also carry it as `ETag`,
in quotes. A change must send the version it is based on: `If-Match: "<version>"`.

| Status | Code | When |
|--------|------|------|
| `428` | `ASSET_VERSION_REQUIRED` | `If-Match` is missing: send the change again with the version |
| `400` | `ASSET_VERSION_INVALID` | `If-Match` is not one quoted version as the API returned it (`*`, weak tags and lists are refused) |
| `400` | `ASSET_DISPOSAL_BEFORE_PURCHASE` | See [Disposal](#disposal); the key in `details` is the date that was sent, `DisposalDate` or `PurchaseDate` |
| `409` | `ASSET_ALREADY_DISPOSED` | The asset to dispose of is already disposed |
| `409` | `ASSET_NOT_DISPOSED` | The asset to restore is not disposed |
| `412` | `ASSET_VERSION_STALE` | The asset has changed since that version: reload it before trying again |

`404` comes before `412`: a caller who may not change the asset cannot tell a stale version from a
missing asset. The version is the SQL `rowversion` of the row. It is checked again in the statement that
saves the change, so of several changes sent at once with the same version only one succeeds.

A change between depreciable and other assets updates the row in place. The ID, the creation time, the
disposal details and the protected values stay; the depreciation details are filled in or emptied.

The website offers depreciation for Vehicle, RealEstate, PersonalProperty, IntellectualProperty and Other.
Stored depreciation is always shown: an asset of any type that already has a method, useful life, salvage
value or in-service date shows them, and they stay through a change of type until the person clears them.

A `412` does not prove that an own change failed. When a change was saved but its answer was lost, sending
it again also gives `412`. Reload the asset and compare it instead of assuming that nothing was saved.

#### Disposal

`POST /api/assets/{id}/dispose` takes `disposalDate` (required), `disposalPrice` and `disposalNotes`.
`POST /api/assets/{id}/restore` has no body; it makes the asset active and removes all three values. Both need
`If-Match` and write access like an update, and return the asset detail with its new version.

- Disposing of a disposed asset, or restoring an active one, is refused with `409`.
- The disposal date may be the purchase date, but not before it. Only the calendar dates in UTC are compared.
  An update of a disposed asset cannot move the purchase date past the disposal date either.
- The disposal date may not be in the future. One extra day is allowed for time zones ahead of UTC.
- An update leaves the disposal as it is. To correct its details, restore the asset and dispose of it again.

#### Errors and Limits

An error body has `code`, `message` and, for a rejected body, `details`: the messages by field, for example
`"details": { "PurchaseDate": ["..."] }`. Field names are paths such as `Name`, `Metadata.MaturityDate` or
`Sensitive.AccountNumber`. The body never repeats a protected value.

| Status | Code | When |
|--------|------|------|
| `400` | `VALIDATION_FAILED` | The asset ID is not a GUID, or the body is missing, cannot be read or breaks a rule below; see `details` |
| `400` | `ASSET_QUERY_PARAMETER_UNKNOWN` | The query has a parameter that is not supported; the message lists the supported ones |
| `400` | `ASSET_QUERY_VALUE_INVALID` | A query parameter has an unsupported value; its name is the key in `details` |
| `400` | `ASSET_CURSOR_INVALID` | See [Lists and Pages](#lists-and-pages) |
| `400` | `ASSET_VERSION_INVALID` | See [Versions](#versions) |
| `401` | `AUTH_REQUIRED` | Not signed in |
| `404` | `ASSET_NOT_FOUND` | The asset does not exist, or the caller may not see or change it |
| `404` | `USER_NOT_FOUND` | The caller may not see the assets of `ownerUserId` in the list or the summary |
| `412` | `ASSET_VERSION_STALE` | See [Versions](#versions) |
| `428` | `ASSET_VERSION_REQUIRED` | See [Versions](#versions) |

The rules of a body, all answered with `VALIDATION_FAILED`:

| Members | Rule | Key in `details` |
|---------|------|------------------|
| `currentValue`, `purchasePrice`, `salvageValue`, `marketValue` | 0 to 1,000,000,000,000,000 | The member, such as `CurrentValue` |
| `purchaseDate`, `inServiceDate`, `lastValuationDate` | 1000-01-01 to 9998-12-31 | The member, such as `PurchaseDate` |
| `disposalDate` | Required, from 1000-01-01, not in the future | `DisposalDate` |
| `disposalPrice` | 0 to 1,000,000,000,000,000 | `DisposalPrice` |
| `disposalNotes` | At most 2000 characters | `DisposalNotes` |
| Dates in `metadata` | 1000-01-01 to 9998-12-31 | The path, such as `Metadata.MaturityDate` |
| `accountNumber`, `policyNumber`, `routingNumber`, `ein`, `vin` at the top level | Not accepted; the message names the `sensitive` field to use | The member, such as `AccountNumber` |
| Unknown members of `sensitive` | Not accepted | `Sensitive`, or the field, such as `Sensitive.AccountNumber` |

Each rule also has its own code in `AssetErrorCodes`, such as `ASSET_DATE_OUT_OF_RANGE`. These codes are for
the server and its tests; a response does not contain them. See [Validation Rules](#validation-rules) and
[Sensitive Field Handling](#sensitive-field-handling) for the full list of rules.

### Sensitive Fields

| Method | Route | Description |
|--------|-------|-------------|
| `GET` | `/api/assets/{id}/sensitive/{fieldName}` | Reveal masked field value (planned, not available) |

### Asset-Contact Links

Defined in [04-contacts-beneficiaries.md](04-contacts-beneficiaries.md) — included here for cross-reference:

| Method | Route | Description |
|--------|-------|-------------|
| `GET` | `/api/assets/{id}/contacts` | List contacts linked to asset |
| `POST` | `/api/assets/{id}/contacts` | Link contact to asset |

### Depreciation

| Method | Route | Description |
|--------|-------|-------------|
| `GET` | `/api/assets/{id}/depreciation` | Get computed depreciation schedule |

Read access is the same as for the asset detail: without it the answer is the same `404` as for a missing asset.

#### Response

| Member | Meaning |
|--------|---------|
| `assetId`, `method`, `usefulLifeMonths` | As stored |
| `costBasis` | The purchase price |
| `salvageValue` | The salvage value, or 0 |
| `inServiceDate` | The in-service date, or the purchase date when there is none |
| `disposalDate` | Set for a disposed asset |
| `accumulatedDepreciation`, `bookValue` | As of now, equal to the asset detail |
| `years` | One entry per calendar year (UTC): `year`, `months`, `openingBookValue`, `depreciation`, `accumulatedDepreciation`, `closingBookValue` |

#### Calculation

The asset detail and the schedule use the same calculation.

- Depreciation is booked per calendar month, starting with the month the asset is placed in service. A month
  counts once the next one has begun. The day of the month does not matter.
- `StraightLine`: each month books (purchase price - salvage value) / useful life.
- `DecliningBalance`: each month books book value x 2 / useful life. Once the depreciable amount left,
  spread over the months left, is more than that, it is booked instead. The book value never goes below
  the salvage value, and the last month ends at it.
- Money is rounded to cents, halves away from zero. The running total is rounded, not each year, so the
  years add up to exactly the total depreciation.
- A disposed asset books nothing from the month of disposal on. Its schedule ends there, above the salvage
  value when it was disposed early, and has no years when it was disposed in or before the month it was
  placed in service.
- `monthlyDepreciation` is the constant monthly rate for `StraightLine`. For `DecliningBalance` it is the amount
  of the last month booked: the rounded running total after that month less the one before it. It is 0 once the asset is fully depreciated or disposed. Before any month
  is booked, `StraightLine` already gives its rate and `DecliningBalance` gives 0.
- A date in the future gives the planned schedule, with nothing booked yet.
- The useful life is at most 1200 months, so there are at most 101 years.

The detail's `accumulatedDepreciation`, `bookValue`, `monthlyDepreciation` and `depreciationPercentComplete`
are `null` when no schedule can be calculated.

`Macrs` is accepted when an asset is created or updated, but it is not calculated. Such an asset shows:

- `isDepreciable: true` and `depreciationMethod` `Macrs`, with the salvage value, useful life and in-service date
  as stored
- `null` for the four values above, so no book value. A client must not show that as 0
- `currentValue`, `purchasePrice` and `marketValue` as for any other asset. `currentValue` is the value the user
  entered, not a book value
- `422` `ASSET_DEPRECIATION_METHOD_UNSUPPORTED` instead of a schedule

#### Errors

`404` `ASSET_NOT_FOUND` as above, `400` `VALIDATION_FAILED` for an ID that is not a GUID, and `422`:

| Code | When |
|------|------|
| `ASSET_NOT_DEPRECIABLE` | The asset has no depreciation method |
| `ASSET_DEPRECIATION_METHOD_UNSUPPORTED` | The method is `Macrs`. It needs tax tables and conventions that are not specified here |
| `ASSET_DEPRECIATION_DATA_MISSING` | No purchase price above 0, no useful life, or neither an in-service nor a purchase date; the message says which |
| `ASSET_DEPRECIATION_LIFE_TOO_LONG` | The useful life is over 1200 months |
| `ASSET_DEPRECIATION_SALVAGE_NOT_BELOW_COST` | The salvage value is not below the purchase price |

---

## MCP Endpoint (off by default)

`POST /api/mcp` lets an approved MCP client read the signed-in user's assets through the
official MCP C# SDK (Streamable HTTP, stateless). It is off unless `Mcp:Enabled` is `true`,
and no environment turns it on. While off, both routes answer 404.

### Routes

| Method | Route | Description |
|--------|-------|-------------|
| `POST` | `/api/mcp` | One JSON-RPC message; no batches. Answers as `text/event-stream`. |
| `GET` | `/api/mcp/.well-known/oauth-protected-resource` | Protected resource metadata (RFC 9728), public |

### Tools

Exactly `assets_list` (`assetType`, `page`) and `assets_summary`, the same registry tools
and the same caller-owned rule as Ask. Results hold an opaque reference, type, value, dates
and counts: no names and no free text. Both only read.

### Who may call

A token from the configured issuer, for the MCP audience (never an API audience), signed
with RS256 and not expired, for a signed-in user, with the `Assets.Read` scope, from a
client on the allow-list. App-only tokens are refused. Data-access grants and roles widen
nothing. The API's unsigned development validator does not apply here.

The token must also be of the directory that owns the user IDs: exactly one `tid`, equal to
`EntraExternalId:TenantId`. The signing keys are used only if the discovery document names
`Mcp:Issuer`, character for character, as its issuer.

### Status codes

| Status | When |
|--------|------|
| 200 | An answer, including a tool's own error and a JSON-RPC error such as an unknown method or tool |
| 202 | A notification |
| 400 | Not a single JSON object; a message that cannot be read, such as a charset other than UTF-8, a repeated member or nesting over 64 levels (empty body); or one the protocol layer refuses, such as a session ID or a bad JSON-RPC envelope (the SDK's own error body) |
| 401 | No token, or one that is not a signed-in user's valid token for this endpoint, another directory's included. `WWW-Authenticate` names the resource metadata. A token that cannot be read gets it without the signing keys being asked for. |
| 403 | Missing scope (`error="insufficient_scope"`), unknown client, or an `Origin` or host that is not allowed |
| 404 | The endpoint is off |
| 405 | `GET` or `DELETE` on `/api/mcp` |
| 413 | Body over the limit (64 KiB by default) |
| 415 | Not `application/json` |
| 429 | Over the rate limit (30 a minute and 300 an hour per user and client by default), with `Retry-After` |
| 500 | A fault of the server |
| 503 | The rate-limit store or the signing keys are unavailable, or the discovery document names another issuer (it is then asked for again); nothing runs. Until the document has loaded, all requests wait for one load of it. A load calls for the discovery document and for the keys, and may repeat a call; each call is given ten seconds. After a first load of the document fails, no request fetches it for five seconds. |
| 504 | The call passed the time limit (30 seconds by default, 40 at most) |

### Settings

| Setting | Meaning |
|---------|---------|
| `Mcp:Enabled` | `true` turns the endpoint on. Also needs `Ai:Tools:Assets:Enabled`. |
| `Mcp:ResourceUrl` | Public https URL of the endpoint, ending in `/api/mcp` |
| `Mcp:AuthorizationServer` | Issuer URL that clients sign in with |
| `Mcp:Issuer` | Expected `iss` of a token |
| `Mcp:MetadataAddress` | https discovery document holding the signing keys |
| `EntraExternalId:TenantId` | The API's own setting. A token's `tid` must equal it. |
| `Mcp:Audience` | Expected `aud`, matched as written; must differ from the API's audiences by more than a trailing slash |
| `Mcp:AllowedClientIds:n` | Client applications that may call (`azp`) |
| `Mcp:AllowedOrigins:n` | Browser origins that may call; empty refuses every `Origin` |
| `Mcp:AllowedHosts:n` | Further host names the function sees, for example behind a proxy. The resource URL's host is always allowed. |
| `Mcp:RequestsPerMinute`, `Mcp:RequestsPerHour`, `Mcp:TimeoutSeconds`, `Mcp:MaxRequestBodyBytes` | Optional limits |

Turning it on with a required setting missing or unusable stops the host at startup.

### What is recorded

Each tool call writes its tool, outcome, duration, caller hash, client ID and protocol date
at Information. `appsettings.Production.json` keeps the API's logs at Warning, with this one
category at Information so that the line is kept: the one exception to the production log
level in `AGENTS.md`.

A refusal has one of these fixed reasons:
`host_not_allowed`, `origin_not_allowed`, `method_not_allowed`, `no_token`,
`invalid_token`, `token_expired`, `token_check_failed`, `signing_keys_unavailable`,
`issuer_mismatch`, `not_a_user`, `wrong_tenant`, `unknown_client`, `missing_scope`, `rate_limited`,
`rate_limit_unavailable`, `unsupported_media_type`, `body_too_large`, `not_one_message`,
`unreadable_message`, `protocol_refused`, `protocol_error`, `unknown_tool` or `timed_out`.

`token_check_failed` means that the check of a token stopped on an unexpected failure, whose
type is in `errorType`: a token the library cannot cope with, or a fault on the server. It
answers 401 as a bad token does. A fault that the library catches itself while it checks a
signature still shows as `invalid_token`.

Once the token's signature is verified, each refusal writes one Warning. The first nine
reasons come before that, and so can `timed_out`, when the time runs out before the call is
admitted (token check and rate limit). Anyone can cause these. Each such refusal is counted in
`mcp.refusals.anonymous.count`, tagged with its reason, and each instance writes at most one
Warning per reason per minute. Its `notLogged` says how many of that reason wrote no line
since the one before, so it appears only when a later refusal writes. A fault of the server
while a message is handled writes an Error with the exception's type.

In the endpoint's audit and refusal lines, the caller hash and client ID are written only
after the token's signature was verified, and the client ID only if it is a listed one or a
GUID. Those lines hold nothing else from a request: not the token, a tool name or an
exception's message, only the exception's type. The rate-limit counters count these calls
under the `McpToolCalling` policy, with the subscription tier `unknown`.

That covers the audit and refusal lines only. The services behind a tool keep their own telemetry, the same
as for an API call, and it names the user by ID, not by hash: traces carry it in
`owner.user.id` (asset reads) and `resource.owner.id` (authorization checks), and the
authorization check also logs it at Debug.

### Before it is turned on

- The MCP C# SDK must be at 2.5.x. The endpoint is built and tested on 2.4.1.
- The two switched-on scenarios of `McpEndpoint.feature` must pass on a real Functions host
  at the commit being turned on; CI runs with the endpoint off and skips them (see the
  integration test README). Last result: 2026-12-24 at `245bdf62`, 2 of 2 passed on a local
  Functions host with Azurite and LocalDB. They cover a call without a token (401 with the
  challenge) and the public metadata. Neither sends a token. **Run again after the SDK
  update and any later change.**
- A preview check with real Entra tokens through the website's proxy. Not done. A listed
  client's call succeeds; a token with another audience, directory, scope or client is
  refused; and the proxy passes what is listed under Website below.
- The tool call audit line and `mcp.refusals.anonymous.count` must be seen to arrive in
  Application Insights. Not checked.
- Alerts for the refusal reasons `token_check_failed`, `signing_keys_unavailable` and
  `issuer_mismatch`, which can mean that the server or its settings are at fault. Not set up.
  Each is counted in `mcp.refusals.anonymous.count`, tagged with its reason.
- Decide about requests refused before a token is verified. Open: they are not rate
  limited. Only their log lines are bounded, per instance, so a limit would have to sit in
  front of the API.
- Accepted for now: refusals of a verified token have no line limit. A caller with one validly
  signed token for this endpoint but the wrong scope or client, or a caller over the rate
  limit, can write one Warning per request. Each line carries a caller hash when the token has
  a valid object ID, so the caller can be traced and blocked. If it matters in practice,
  limit the lines per caller and reason with a bounded cache.

### Website, for when it is turned on

Not added yet, because a static file is served whether or not the endpoint is on.

- A static copy of the resource metadata at
  `/.well-known/oauth-protected-resource/api/mcp` on the website, with the same content as
  the metadata route.
- `"/.well-known/*"` in `navigationFallback.exclude` of `staticwebapp.config.json`, so the
  file is not rewritten to `index.html`.

To be checked on a preview: that the website's proxy passes `Authorization`,
`WWW-Authenticate`, `Origin`, the `MCP-*` headers and the event stream unchanged, and which
host name the function sees. Browser clients also need preflight (`OPTIONS`) support, which
is not built.

---

## Service Interface

```csharp
public interface IAssetService
{
    // CRUD
    Task<AssetPageDto> GetAssetsAsync(Guid requestingUserId, Guid ownerUserId, AssetListQuery query);
    Task<AssetDto> GetAssetByIdAsync(string userId, Guid assetId);
    Task<AssetDto> CreateAssetAsync(string userId, CreateAssetRequest request);
    Task<AssetDto> UpdateAssetAsync(string userId, Guid assetId, UpdateAssetRequest request, string expectedVersion);
    Task DeleteAssetAsync(string userId, Guid assetId, string expectedVersion);

    // Documents
    Task<IEnumerable<AssetDocumentDto>> GetDocumentsAsync(string userId, Guid assetId);
    Task<AssetDocumentDto> UploadDocumentAsync(string userId, Guid assetId, UploadDocumentRequest request);
    Task<string> GetDownloadUrlAsync(string userId, Guid assetId, Guid documentId);
    Task DeleteDocumentAsync(string userId, Guid assetId, Guid documentId);

    // Sensitive fields
    Task<SensitiveFieldValue> RevealSensitiveFieldAsync(string userId, Guid assetId, string fieldName);

    // Depreciation
    Task<DepreciationScheduleDto> GetDepreciationScheduleAsync(string userId, Guid assetId);

    // Portfolio summary
    Task<PortfolioSummaryDto> GetSummaryAsync(Guid requestingUserId, Guid ownerUserId);
}

public interface IAssetDisposalService
{
    Task<AssetDetailDto> DisposeAsync(Guid requestingUserId, Guid assetId, DisposeAssetRequest request, string expectedVersion);
    Task<AssetDetailDto> RestoreAsync(Guid requestingUserId, Guid assetId, string expectedVersion);
}
```

---

## Request/Response DTOs

### CreateAssetRequest

```csharp
public sealed record CreateAssetRequest
{
    public required string Name { get; init; }
    public required AssetType Type { get; init; }
    public decimal? CurrentValue { get; init; }
    public string? Description { get; init; }
    public decimal? PurchasePrice { get; init; }
    public DateTimeOffset? PurchaseDate { get; init; }
    public string? Location { get; init; }

    // Protected values: each field is { op: keep | replace | clear, value }
    public AssetSensitiveChanges? Sensitive { get; init; }

    // Required when Type is a financial type
    public string? InstitutionName { get; init; }

    // Depreciation
    public bool? IsDepreciable { get; init; }
    public DepreciationMethod? DepreciationMethod { get; init; }
    public decimal? SalvageValue { get; init; }
    public int? UsefulLifeMonths { get; init; }
    public DateTimeOffset? InServiceDate { get; init; }

    // The metadata record matching Type
    public IAssetMetadata? Metadata { get; init; }
}
```

### DisposeAssetRequest

```csharp
public sealed record DisposeAssetRequest
{
    public DateTime? DisposalDate { get; init; }  // required
    public double? DisposalPrice { get; init; }
    public string? DisposalNotes { get; init; }
}
```

### AssetSummaryDto (List View)

```csharp
public sealed record AssetSummaryDto
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public AssetType Type { get; init; }
    public decimal? CurrentValue { get; init; }
    public bool IsDisposed { get; init; }
    public bool HasBeneficiaries { get; init; }
    public int DocumentCount { get; init; }
    public int ContactLinkCount { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}
```

### PortfolioSummaryDto

```csharp
public sealed record PortfolioSummaryDto
{
    public required double TotalValue { get; init; }
    public required int TotalAssets { get; init; }
    public required int DisposedAssets { get; init; }
    public required AssetTypeSummaryDto[] ByType { get; init; }  // types without active assets are left out
}

public sealed record AssetTypeSummaryDto
{
    public required AssetType Type { get; init; }
    public required int Count { get; init; }
    public required double TotalValue { get; init; }
}
```

---

## Validation Rules

### Base Asset Validation

| Rule | Level |
|------|-------|
| `name` is required, max 200 chars | Error |
| `type` must be a valid `AssetType` enum value | Error |
| `currentValue` must be ≥ 0 when provided | Error |
| `purchasePrice` must be ≥ 0 when provided | Error |
| `currentValue`, `purchasePrice`, `salvageValue` and `marketValue` must be ≤ 1,000,000,000,000,000 | Error |
| `purchaseDate`, `inServiceDate` and `lastValuationDate` must be from 1000-01-01 to 9998-12-31 | Error |
| Financial types require `institutionName` | Error |
| Metadata, when provided, must belong to the declared `type` and pass its validator | Error |
| A protected value must satisfy the rules in [Sensitive Field Handling](#sensitive-field-handling) | Error |

### Depreciation Validation

| Rule | Level |
|------|-------|
| `usefulLifeMonths` must be > 0 when provided | Error |
| `salvageValue` must be ≥ 0 when provided | Error |
| Depreciation fields only valid when `isDepreciable` | Warning |
| Non-depreciable types (all financial) cannot enable depreciation | Error |

### Document Validation

| Rule | Level |
|------|-------|
| File size ≤ 20MB per document | Error |
| ContentType must be allowed (PDF, PNG, JPG, DOCX, XLSX) | Error |
| Free tier: ≤ 5 document uploads per month | Error |

---

## Liabilities (Future)

A `Liability` entity linked to assets via `linkedAssetId` FK. Enables net-worth calculations.

| Type | Example Link |
|------|-------------|
| Mortgage | → RealEstate |
| AutoLoan | → Vehicle |
| PolicyLoan | → Insurance |
| CreditCard | (no asset link) |
| StudentLoan | (no asset link) |
| PersonalLoan | (varies) |
| HELOC | → RealEstate |

**Not in MVP** — Asset detail pages show an empty "Linked Liabilities" card with "Coming Soon".

```csharp
public enum LiabilityType
{
    Mortgage, AutoLoan, StudentLoan, CreditCard,
    PolicyLoan, PersonalLoan, HELOC, Other
}
```

---

## UI Patterns

### Asset List Page

- Grid/table with: Name, Type (icon + label), Value, Status (Active/Disposed)
- Filter by type, sort by value/name/date
- Card layout on mobile, table on desktop

### Asset Detail Page

- **Header**: Name, type badge, current value, edit/dispose/delete actions
- **Metadata card**: Type-specific fields rendered by per-type form component
- **Contacts card**: Linked beneficiaries, co-owners, etc. (from [04-contacts-beneficiaries.md](04-contacts-beneficiaries.md))
- **Documents card**: Upload, view, download, delete
- **Depreciation card** (when applicable): Schedule, book value, chart
- **Liabilities card** (future): Linked debts

### Per-Type Form Sections

Each asset type renders its own metadata form section. The UI selects the component based on `AssetType`:

```tsx
const METADATA_FORMS: Record<AssetType, React.ComponentType> = {
  Vehicle: VehicleForm,
  RealEstate: RealEstateForm,
  Investment: InvestmentForm,
  // ... etc.
};
```

---

## Tier Limits

| Limit | Free | Premium |
|-------|------|---------|
| Total assets | 10 | Unlimited |
| Document uploads | 5/month | Unlimited |
| Document storage | 100 MB | Unlimited |

When limits are reached, API returns `429` with error code `TIER_LIMIT_REACHED`.

---

## Cross-References

- Per-type field definitions & C# metadata records: [../ASSET_TYPE_SPECIFICATIONS.md](../ASSET_TYPE_SPECIFICATIONS.md)
- Contact linking & beneficiary designations: [04-contacts-beneficiaries.md](04-contacts-beneficiaries.md)
- Sensitive field masking (shared with contacts): [04-contacts-beneficiaries.md](04-contacts-beneficiaries.md) § Sensitive Field Handling
- Data sharing (Assets category in DataAccessGrant): [03-authorization-data-access.md](03-authorization-data-access.md)
- Platform infrastructure & tech stack: [01-platform-infrastructure.md](01-platform-infrastructure.md)

---

*Last Updated: February 2026*
