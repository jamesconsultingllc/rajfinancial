/**
 * The one place that knows how the form's text values relate to the asset
 * requests and responses, and to the API's errors.
 */
import type {
  AssetDetailDto, AssetDto, AssetMetadata, AssetSensitiveChanges, AssetType, CreateAssetRequest,
  DepreciationMethod, SensitiveName,
} from "@/types/assets";
import { ApiError } from "@/types/api";
import { ASSET_TYPES, fieldsFor, isFieldShown } from "./asset-form-layout";
import {
  INSTITUTION_TYPES, SENSITIVE_FIELDS, SENSITIVE_NAMES, showsDepreciation, type FieldDef,
} from "./type-specific-fields";
import { formatDate, formatNumber, parseDate, parseNumber } from "./asset-form-values";
import type { AssetFormValues } from "./asset-form-schema";

type Metadata = Record<string, unknown>;
type StoredAsset = AssetDto & Partial<AssetDetailDto>;

/**
 * Where each detail field is in the metadata, when not under its own name. Two
 * parts name a list whose first entry the form edits; later entries are kept.
 */
const METADATA_PATHS: Partial<Record<AssetType, Record<string, [string] | [string, string]>>> = {
  RealEstate: { zip: ["zipCode"], sqFeet: ["squareFeet"], lotSize: ["lotSizeAcres"] },
  Investment: {
    investmentType: ["holdings", "holdingType"], ticker: ["holdings", "ticker"],
    shares: ["holdings", "shares"], costBasis: ["holdings", "costBasis"],
  },
  Retirement: {
    employerMatch: ["employerMatchTiers", "matchPercent"], employerMatchOnFirst: ["employerMatchTiers", "onFirst"],
    vestedPercent: ["vestingPercent"], annualContribution: ["projectedAnnualContribution"],
  },
  BankAccount: { accountType: ["bankAccountType"], interestRate: ["apy"] },
  Cryptocurrency: {
    coinSymbol: ["holdings", "coinSymbol"], quantity: ["holdings", "quantity"], stakingApy: ["holdings", "stakingApy"],
  },
};

const metadataPath = (type: AssetType, name: string) => METADATA_PATHS[type]?.[name] ?? [name];

function readMetadata(type: AssetType, name: string, metadata: Metadata): unknown {
  const [key, inner] = metadataPath(type, name);
  return inner ? (metadata[key] as Metadata[] | undefined)?.[0]?.[inner] : metadata[key];
}

const hasValue = (value: unknown) => value !== undefined && value !== null && value !== "";
const sharesInstitution = (type: AssetType) => INSTITUTION_TYPES.includes(type);
const offers = (type: AssetType, name: SensitiveName) => !!SENSITIVE_FIELDS[type]?.includes(name);
const numberStyle = (field: FieldDef) => field.money ? "money" : field.grouped ? "grouped" : "plain";
const amountText = (value: number | undefined) => value === undefined ? "" : formatNumber(value, "money");

function fieldText(field: FieldDef, value: unknown): string {
  if (!hasValue(value)) return "";
  if (field.type === "date") return formatDate(String(value));
  if (field.type === "number") return formatNumber(Number(value), numberStyle(field));
  return String(value);
}

/**
 * Form values for a stored asset, or blank ones for a new asset of `type`.
 * Protected values start blank: the form only has their masked form.
 */
export function fromAsset(asset: StoredAsset | undefined, type: AssetType): AssetFormValues {
  const details: AssetFormValues["details"] = Object.fromEntries(
    ASSET_TYPES.map(candidate => [candidate, detailTexts(candidate, carriedDetails(candidate, asset))]),
  );
  const sensitive = Object.fromEntries(
    SENSITIVE_NAMES.map(name => [name, { op: "keep", value: "" }]),
  ) as AssetFormValues["sensitive"];
  return {
    type: asset?.type ?? type,
    name: asset?.name ?? "",
    currentValue: amountText(asset?.currentValue),
    description: asset?.description ?? "",
    institutionName: asset?.institutionName ?? "",
    sensitive,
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

/** Keeps the stored number when its text was not changed, whatever the text rounds off. */
function requestNumber(text: string, stored?: number, style: "money" | "grouped" | "plain" = "money") {
  return stored !== undefined && text === formatNumber(stored, style) ? stored : parseNumber(text);
}

function detailValue(field: FieldDef, text: string, stored: unknown): unknown {
  if (field.type === "date") return requestDate(text, stored as string | undefined);
  if (field.type === "number") return requestNumber(text, stored as number | undefined, numberStyle(field));
  return text;
}

/**
 * Stored metadata is the starting point, and only what the person changed is
 * rebuilt from the form, so that everything else goes back exactly as it was.
 */
function requestMetadata(values: AssetFormValues, original?: StoredAsset): AssetMetadata | undefined {
  const { type } = values;
  const stored = carriedDetails(type, original);
  const initial: AssetFormValues = { ...values, details: { ...values.details, [type]: detailTexts(type, stored) } };
  const metadata: Metadata = { ...stored };
  delete metadata.type;
  const firsts: Record<string, Metadata> = {};
  const filledLists = new Set<string>();
  const changedLists = new Set<string>();

  for (const field of fieldsFor(type)) {
    const [key, inner] = metadataPath(type, field.name);
    const text = values.details[type]?.[field.name] ?? "";
    let target = metadata;
    if (inner) {
      firsts[key] ??= { ...(stored[key] as Metadata[] | undefined)?.[0] };
      target = firsts[key];
    }
    const leaf = inner ?? key;
    const shown = isFieldShown(type, field.name, values);
    const filled = shown && !!text.trim();
    // A holding type alone does not make a new holding, and an unchanged one does not keep an emptied one.
    const holdingType = leaf === "holdingType" && text === readMetadata(type, field.name, stored);
    if (inner && filled && !holdingType) filledLists.add(key);
    // Unchanged, and not hidden by a change to another field.
    if (text === initial.details[type][field.name] && (shown || !isFieldShown(type, field.name, initial))) continue;
    if (inner) changedLists.add(key);
    delete target[leaf];
    if (filled) target[leaf] = detailValue(field, text, readMetadata(type, field.name, stored));
  }

  for (const [key, first] of Object.entries(firsts)) {
    if (!changedLists.has(key)) continue;
    const rest = (stored[key] as Metadata[] | undefined)?.slice(1) ?? [];
    const entries = filledLists.has(key) ? [first, ...rest] : rest;
    if (entries.length || (stored[key] as unknown[] | undefined)?.length === 0) metadata[key] = entries;
    else delete metadata[key];
  }

  const stakes = firsts.holdings;
  if (type === "Cryptocurrency" && stakes?.stakingApy !== undefined
    && stakes.stakingApy !== readMetadata(type, "stakingApy", stored)) {
    stakes.isStaking = true;
  }

  return Object.keys(metadata).length || stored.type ? { type, ...metadata } as AssetMetadata : undefined;
}

function sensitiveChanges(values: AssetFormValues, original?: StoredAsset): AssetSensitiveChanges | undefined {
  const changes: AssetSensitiveChanges = {};
  for (const name of SENSITIVE_NAMES) {
    const stored = !!original?.sensitive?.[name]?.hasValue;
    if (offers(values.type, name)) {
      const { op, value } = values.sensitive[name];
      if (op === "clear") {
        if (stored) changes[name] = { op: "clear" };
      } else if (value.trim()) {
        changes[name] = { op: "replace", value: value.trim() };
      }
    } else if (stored && original!.type !== values.type && offers(original!.type, name)) {
      // The new type has no place for it; the form says these details will be removed.
      changes[name] = { op: "clear" };
    }
  }
  return Object.keys(changes).length ? changes : undefined;
}

/**
 * The update replaces the whole asset, so everything stored that the form does
 * not edit is sent back.
 */
export function toRequest(values: AssetFormValues, original?: StoredAsset): CreateAssetRequest {
  const { type } = values;
  const kept = original?.type === type ? original : undefined;
  const depreciable = showsDepreciation(type, original);
  const depreciating = depreciable && values.depreciationMethod !== "None";
  // Without a method the form does not show these, so untouched ones stay as stored.
  const idle = depreciable && !depreciating && values.depreciationMethod === (original?.depreciationMethod ?? "None")
    ? original : undefined;
  const text = (value: string, stored: string | undefined) =>
    value === (stored ?? "") ? stored : value || undefined;

  const request: CreateAssetRequest = {
    name: values.name,
    type,
    currentValue: requestNumber(values.currentValue, original?.currentValue)!,
    description: text(values.description, original?.description),
    location: original?.location,
    purchasePrice: requestNumber(values.purchasePrice, original?.purchasePrice),
    purchaseDate: requestDate(values.purchaseDate, original?.purchaseDate),
    marketValue: requestNumber(values.marketValue, original?.marketValue),
    lastValuationDate: requestDate(values.lastValuationDate, original?.lastValuationDate),
    institutionName: sharesInstitution(type)
      ? text(values.institutionName, original?.institutionName)
      : kept?.institutionName,
    depreciationMethod: depreciating
      ? values.depreciationMethod as DepreciationMethod
      : depreciable ? idle?.depreciationMethod : kept?.depreciationMethod,
    usefulLifeMonths: depreciable
      ? depreciating ? parseNumber(values.usefulLifeMonths) : idle?.usefulLifeMonths
      : kept?.usefulLifeMonths,
    salvageValue: depreciable
      ? depreciating ? requestNumber(values.salvageValue, original?.salvageValue) : idle?.salvageValue
      : kept?.salvageValue,
    inServiceDate: depreciable
      ? depreciating ? requestDate(values.inServiceDate, original?.inServiceDate) : idle?.inServiceDate
      : kept?.inServiceDate,
    metadata: requestMetadata(values, original),
    sensitive: sensitiveChanges(values, original),
  };
  // A field that is left out is cleared by the API, and `sensitive` left out keeps everything.
  return Object.fromEntries(
    Object.entries(request).filter(([, value]) => value !== undefined),
  ) as unknown as CreateAssetRequest;
}

/** Whether a protected value is stored for this asset and still belongs to its type. */
export function isStored(name: SensitiveName, original?: StoredAsset): boolean {
  return !!original?.sensitive?.[name]?.hasValue;
}

/**
 * Whether a detail must be filled in. An existing asset may have none stored,
 * and that must not block saving a new value, until the person adds details: the
 * API then needs the required ones.
 */
export function isRequired(
  type: AssetType, field: FieldDef, original?: StoredAsset, values?: AssetFormValues,
): boolean {
  if (!field.required) return false;
  if (!original || original.type !== type) return true;
  if (hasValue(readMetadata(type, field.name, (original.metadata ?? {}) as unknown as Metadata))) return true;
  return Object.values(values?.details[type] ?? {}).some(text => text.trim());
}

/** What personal property and collectible details have in common. */
const ITEM_TYPES: AssetType[] = ["PersonalProperty", "Collectible"];
const ITEM_KEYS = [
  "category", "customCategory", "condition", "serialNumber", "appraiserName", "lastAppraisalDate", "insuredValue",
];

/** The stored details that saving the asset as `type` starts from. */
function carriedDetails(type: AssetType, original?: StoredAsset): Metadata {
  const metadata = (original?.metadata ?? {}) as unknown as Metadata;
  if (!original || original.type === type) return metadata;
  if (!ITEM_TYPES.includes(type) || !ITEM_TYPES.includes(original.type)) return {};
  const categories = fieldsFor(type).find(field => field.name === "category")?.options?.map(option => option.value) ?? [];
  return Object.fromEntries(Object.entries(metadata).filter(([key, value]) =>
    ITEM_KEYS.includes(key) && (key !== "category" || categories.includes(String(value)))));
}

function detailTexts(type: AssetType, metadata: Metadata): Record<string, string> {
  return Object.fromEntries(fieldsFor(type).map(field =>
    [field.name, fieldText(field, readMetadata(type, field.name, metadata))]));
}

/** The stored type, when saving the form would discard something stored for it. */
export function removedDetailsType(values: AssetFormValues, original?: StoredAsset): AssetType | undefined {
  if (!original || original.type === values.type) return undefined;
  const carried = carriedDetails(values.type, original);
  const losesDetails = Object.entries(original.metadata ?? {}).some(([key, value]) =>
    key !== "type" && hasValue(value) && !(Array.isArray(value) && !value.length) && !(key in carried));
  const losesInstitution = !sharesInstitution(values.type) && !!original.institutionName;
  const losesProtected = SENSITIVE_NAMES.some(name =>
    isStored(name, original) && offers(original.type, name) && !offers(values.type, name));
  return losesDetails || losesInstitution || losesProtected ? original.type : undefined;
}

/* ------------------------------------------------------------------ */
/*  Errors                                                             */
/* ------------------------------------------------------------------ */

/** Request properties that have a control of the same name. */
const CORE_FIELDS = [
  "type", "name", "currentValue", "description", "institutionName", "purchasePrice", "purchaseDate",
  "marketValue", "lastValuationDate", "depreciationMethod", "usefulLifeMonths", "salvageValue", "inServiceDate",
];

/** The form path for an API field path such as `Metadata.Holdings[0].Ticker`. */
function formPath(apiPath: string, type: AssetType): string | undefined {
  const [root, ...rest] = apiPath.toLowerCase().split(".");
  if (root === "sensitive") {
    const name = SENSITIVE_NAMES.find(candidate => candidate.toLowerCase() === rest[0]);
    return name && `sensitive.${name}.value`;
  }
  if (root !== "metadata") {
    return rest.length ? undefined : CORE_FIELDS.find(name => name.toLowerCase() === root);
  }
  const target = rest.join(".");
  const match = fieldsFor(type).find(field => {
    const [key, inner] = metadataPath(type, field.name);
    const path = (inner ? `${key}[0].${inner}` : key).toLowerCase();
    // "Holdings" alone means there is none yet.
    return path === target || (!!inner && target === key.toLowerCase());
  });
  return match && `details.${type}.${match.name}`;
}

export interface SaveProblem {
  /** Rejected fields, by form path. */
  fields: { path: string; message: string }[];
  /** A message about the whole save, when an error has no field. */
  failure?: string;
  /** A new asset may have been added although no confirmation arrived. */
  unsure?: boolean;
}

/** Messages are translation keys, optionally followed by `|` and a value for the text. */
export function describeSaveError(error: unknown, values: AssetFormValues, adding = false): SaveProblem {
  const whole = (failure: string): SaveProblem => ({ fields: [], failure });
  // With no answer, or a server's failure, a new asset may have been added all the same,
  // and adding it again would make a second one.
  if (adding && !(error instanceof ApiError && error.status > 0 && error.status < 500)) {
    const offline = error instanceof ApiError && error.status === 0;
    return { ...whole(offline ? "errors.save.offlineAdding" : "errors.save.unsureAdding"), unsure: true };
  }
  if (!(error instanceof ApiError)) return whole("errors.save.server");
  if (error.status === 0) return whole("errors.save.offline");
  if (error.status === 401) return whole("errors.save.signedOut");
  if (error.status === 403) return whole("errors.save.forbidden");
  if (error.status === 404) return whole("errors.save.notFound");
  if (error.status !== 400 || !error.details) return whole("errors.save.server");

  const problem: SaveProblem = { fields: [] };
  const unplaced: string[] = [];
  for (const [apiPath, messages] of Object.entries(error.details)) {
    const path = formPath(apiPath, values.type);
    if (path) problem.fields.push({ path, message: `errors.server|${messages[0]}` });
    else unplaced.push(messages[0]);
  }
  if (unplaced.length || !problem.fields.length) {
    problem.failure = unplaced.length ? `errors.save.invalid|${unplaced.join(" ")}` : "errors.save.server";
  }
  return problem;
}

/** The asset changed after the version that was sent was read. */
export function isAssetStale(error: unknown): boolean {
  return error instanceof ApiError && error.status === 412;
}

export function isAssetNotFound(error: unknown): boolean {
  return error instanceof ApiError && (error.status === 404 || error.code === "ASSET_NOT_FOUND");
}
