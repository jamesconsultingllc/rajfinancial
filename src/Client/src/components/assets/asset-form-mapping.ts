/**
 * The one place that knows how the form's text values relate to the asset
 * requests and responses, and to the API's errors.
 */
import type {
  AssetDetailDto, AssetDto, AssetType, CreateAssetRequest, DepreciationMethod,
} from "@/types/assets";
import { ApiError } from "@/types/api";
import { ASSET_TYPES, detailGroup, fieldsFor, isFieldShown, TYPE_LAYOUT } from "./asset-form-layout";
import { DEPRECIATION_TYPES, type FieldDef } from "./type-specific-fields";
import { formatDate, formatNumber, parseDate, parseNumber } from "./asset-form-values";
import type { AssetFormValues } from "./asset-form-schema";

type Metadata = Record<string, unknown>;
type StoredAsset = AssetDto & Partial<AssetDetailDto>;

/** Form field names that differ from the metadata names in `types/assets.ts`. */
const METADATA_NAMES: Partial<Record<AssetType, Record<string, string>>> = {
  RealEstate: { zip: "zipCode", sqFeet: "squareFeet" },
  Investment: { brokerage: "brokerageName" },
  Retirement: { vestedPercent: "vestingPercent", annualContribution: "projectedAnnualContribution" },
  BankAccount: { accountType: "bankAccountType" },
  Cryptocurrency: { exchangeWallet: "exchange" },
};

/** Numbers that the type definitions hold as text. */
const TEXT_NUMBERS = new Set(["lotSize"]);

const metadataName = (type: AssetType, name: string) => METADATA_NAMES[type]?.[name] ?? name;
const sharesInstitution = (type: AssetType) => !!TYPE_LAYOUT[type]?.some(([name]) => name === "institutionName");
const numberStyle = (field: FieldDef) => field.money ? "money" : field.grouped ? "grouped" : "plain";
const amountText = (value: number | undefined) => value === undefined ? "" : formatNumber(value, "money");

function fieldText(field: FieldDef, value: unknown): string {
  if (value === undefined || value === null || value === "") return "";
  if (field.type === "date") return formatDate(String(value));
  if (field.type === "number") return formatNumber(Number(value), numberStyle(field));
  return String(value);
}

/** Form values for a stored asset, or blank ones for a new asset of `type`. */
export function fromAsset(asset: StoredAsset | undefined, type: AssetType): AssetFormValues {
  const details: AssetFormValues["details"] = {};
  const metadata = (asset?.metadata ?? {}) as Metadata;
  for (const candidate of ASSET_TYPES) {
    const group = detailGroup(candidate);
    const stored = !!asset && detailGroup(asset.type) === group;
    details[group] = Object.fromEntries(fieldsFor(candidate).map(field =>
      [field.name, stored ? fieldText(field, metadata[metadataName(candidate, field.name)]) : ""]));
  }
  return {
    type: asset?.type ?? type,
    name: asset?.name ?? "",
    currentValue: amountText(asset?.currentValue),
    description: asset?.description ?? "",
    institutionName: asset?.institutionName ?? "",
    accountNumber: asset?.accountNumber ?? "",
    purchasePrice: amountText(asset?.purchasePrice),
    purchaseDate: formatDate(asset?.purchaseDate),
    marketValue: amountText(asset?.marketValue),
    lastValuationDate: formatDate(asset?.lastValuationDate),
    depreciationMethod: asset?.depreciationMethod ?? "None",
    usefulLifeMonths: asset?.usefulLifeMonths === undefined ? "" : String(asset.usefulLifeMonths),
    salvageValue: amountText(asset?.salvageValue),
    inServiceDate: formatDate(asset?.inServiceDate),
    details,
  };
}

/** Keeps the stored date-time when the day was not changed. */
function requestDate(text: string, stored?: string): string | undefined {
  const day = parseDate(text);
  if (!day) return undefined;
  return stored?.startsWith(day) ? stored : `${day}T00:00:00Z`;
}

function requestMetadata(values: AssetFormValues, original?: StoredAsset): Metadata | undefined {
  const { type } = values;
  const sameType = original?.type === type;
  // Stored details the form has no field for are kept while the type is unchanged.
  const metadata: Metadata = sameType ? { ...(original?.metadata as Metadata | undefined) } : {};
  for (const field of fieldsFor(type)) {
    const key = metadataName(type, field.name);
    const text = values.details[detailGroup(type)]?.[field.name] ?? "";
    delete metadata[key];
    if (!text.trim() || !isFieldShown(type, field.name, values)) continue;
    if (field.type === "date") metadata[key] = parseDate(text) ?? undefined;
    else if (field.type !== "number") metadata[key] = text;
    else {
      const number = parseNumber(text);
      metadata[key] = TEXT_NUMBERS.has(field.name) ? String(number) : number;
    }
  }
  return Object.keys(metadata).length ? metadata : undefined;
}

/**
 * Every optional property is present, so that emptying a field clears the
 * stored value instead of leaving it.
 */
export function toRequest(values: AssetFormValues, original?: StoredAsset): CreateAssetRequest {
  const { type } = values;
  const sameType = original?.type === type;
  const institution = sharesInstitution(type);
  const depreciable = DEPRECIATION_TYPES.includes(type);
  const depreciating = depreciable && values.depreciationMethod !== "None";
  const kept = sameType ? original : undefined;

  return {
    name: values.name,
    type,
    currentValue: parseNumber(values.currentValue)!,
    description: values.description || undefined,
    location: original?.location,
    purchasePrice: parseNumber(values.purchasePrice),
    purchaseDate: requestDate(values.purchaseDate, original?.purchaseDate),
    marketValue: parseNumber(values.marketValue),
    lastValuationDate: requestDate(values.lastValuationDate, original?.lastValuationDate),
    institutionName: institution ? values.institutionName || undefined : kept?.institutionName,
    accountNumber: institution ? values.accountNumber || undefined : kept?.accountNumber,
    depreciationMethod: depreciable
      ? values.depreciationMethod as DepreciationMethod
      : kept?.depreciationMethod,
    usefulLifeMonths: depreciable
      ? depreciating ? parseNumber(values.usefulLifeMonths) : undefined
      : kept?.usefulLifeMonths,
    salvageValue: depreciable
      ? depreciating ? parseNumber(values.salvageValue) : undefined
      : kept?.salvageValue,
    inServiceDate: depreciable
      ? depreciating ? requestDate(values.inServiceDate, original?.inServiceDate) : undefined
      : kept?.inServiceDate,
    metadata: requestMetadata(values, original) as CreateAssetRequest["metadata"],
  };
}

/**
 * Whether a detail must be filled in. An existing asset may have none stored,
 * and that must not block saving a new value.
 */
export function isRequired(type: AssetType, field: FieldDef, original?: StoredAsset): boolean {
  if (!field.required) return false;
  if (!original || original.type !== type) return true;
  const metadata = (original.metadata ?? {}) as Metadata;
  const stored = metadata[metadataName(type, field.name)];
  return stored !== undefined && stored !== null && stored !== "";
}

/** The stored type, when saving the form would drop details that only it has. */
export function removedDetailsType(values: AssetFormValues, original?: StoredAsset): AssetType | undefined {
  if (!original || original.type === values.type) return undefined;
  const sameGroup = detailGroup(original.type) === detailGroup(values.type);
  const losesDetails = !sameGroup && Object.keys(original.metadata ?? {}).length > 0;
  const losesInstitution = !sharesInstitution(values.type) && !!(original.institutionName || original.accountNumber);
  const losesDepreciation = !DEPRECIATION_TYPES.includes(values.type)
    && !!original.depreciationMethod && original.depreciationMethod !== "None";
  return losesDetails || losesInstitution || losesDepreciation ? original.type : undefined;
}

/* ------------------------------------------------------------------ */
/*  Errors                                                             */
/* ------------------------------------------------------------------ */

/** API validation codes (`AssetErrorCodes`) that belong to a field. */
const CODE_FIELDS: Record<string, { field: keyof AssetFormValues; messageKey: string }> = {
  ASSET_NAME_REQUIRED: { field: "name", messageKey: "errors.required.name" },
  ASSET_NAME_MAX_LENGTH: { field: "name", messageKey: "errors.maxLength.name|200" },
  ASSET_DESCRIPTION_MAX_LENGTH: { field: "description", messageKey: "errors.maxLength.description|2000" },
  ASSET_ACCOUNT_NUMBER_MAX_LENGTH: { field: "accountNumber", messageKey: "errors.maxLength.accountNumber|100" },
  ASSET_INSTITUTION_NAME_MAX_LENGTH: { field: "institutionName", messageKey: "errors.maxLength.institutionName|200" },
  ASSET_VALUE_NEGATIVE: { field: "currentValue", messageKey: "errors.currentValue" },
  ASSET_PURCHASE_PRICE_NEGATIVE: { field: "purchasePrice", messageKey: "errors.number" },
  ASSET_MARKET_VALUE_NEGATIVE: { field: "marketValue", messageKey: "errors.number" },
  ASSET_SALVAGE_VALUE_NEGATIVE: { field: "salvageValue", messageKey: "errors.number" },
  ASSET_USEFUL_LIFE_REQUIRED: { field: "usefulLifeMonths", messageKey: "errors.usefulLife" },
  ASSET_USEFUL_LIFE_INVALID: { field: "usefulLifeMonths", messageKey: "errors.usefulLifeInvalid" },
  ASSET_DEPRECIATION_METHOD_INVALID: { field: "depreciationMethod", messageKey: "errors.method" },
  ASSET_TYPE_INVALID: { field: "type", messageKey: "errors.type" },
};

export function describeSaveError(error: unknown): { messageKey: string; field?: keyof AssetFormValues } {
  if (error instanceof ApiError) {
    if (error.status === 0) return { messageKey: "errors.save.offline" };
    if (error.status === 401) return { messageKey: "errors.save.signedOut" };
    if (error.status === 403) return { messageKey: "errors.save.forbidden" };
    if (CODE_FIELDS[error.code]) return CODE_FIELDS[error.code];
  }
  return { messageKey: "errors.save.server" };
}

export function isAssetNotFound(error: unknown): boolean {
  if (error instanceof ApiError) return error.status === 404 || error.code === "ASSET_NOT_FOUND";
  return error instanceof Error && error.message === "ASSET_NOT_FOUND";
}
