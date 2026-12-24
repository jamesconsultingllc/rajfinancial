/**
 * Validation for the add and edit asset pages. Limits match the API validators.
 *
 * A message is a translation key, optionally followed by `|` and the limit.
 */
import { z } from "zod";
import { ASSET_TYPES, fieldsFor, isFieldShown } from "./asset-form-layout";
import { INSTITUTION_TYPES, SENSITIVE_FIELDS, showsDepreciation } from "./type-specific-fields";
import { parseDate, parseNumber } from "./asset-form-values";
import { isRequired, isStored } from "./asset-form-mapping";
import type { AssetDetailDto } from "@/types/assets";

const text = z.string();

const protectedValue = z.object({ op: z.enum(["keep", "replace", "clear"]), value: text });

const fields = z.object({
  type: z.enum(ASSET_TYPES as [string, ...string[]]),
  name: text, currentValue: text, description: text, institutionName: text,
  sensitive: z.object({
    accountNumber: protectedValue, routingNumber: protectedValue, ein: protectedValue, vin: protectedValue,
  }),
  purchasePrice: text, purchaseDate: text, marketValue: text, lastValuationDate: text,
  depreciationMethod: text, usefulLifeMonths: text, salvageValue: text, inServiceDate: text,
  details: z.record(z.string(), z.record(z.string(), z.string())),
});

/** Every value is the text in its control; `details` holds one group per type. */
export type AssetFormValues = Omit<z.infer<typeof fields>, "type"> & {
  type: import("@/types/assets").AssetType;
};

const isAmount = (value: string) => {
  const number = parseNumber(value);
  return number === undefined || number >= 0;
};

/**
 * The API validators do not check these. The bounds are the ones documented on
 * `BusinessMetadata.OwnershipPercent` and `RetirementMetadata.VestingPercent`.
 */
function percentProblem(name: string, value: string) {
  // "1,234" could be a thousand or a decimal comma.
  if (value.includes(",")) return "errors.percentComma";
  const number = parseNumber(value)!;
  if (name === "ownershipPercent" && !(number > 0 && number <= 100)) return "errors.ownershipRange";
  if (name === "vestedPercent" && !(number >= 0 && number <= 100)) return "errors.vestedRange";
  return undefined;
}

/** `original` is the stored asset when editing. */
export const createAssetFormSchema = (original?: AssetDetailDto) => fields.superRefine((raw, context) => {
  const values = raw as AssetFormValues;
  const fail = (path: string, message: string) =>
    context.addIssue({ code: "custom", path: path.split("."), message });
  const limit = (name: "name" | "description" | "institutionName", max: number) => {
    if (values[name].length > max) fail(name, `errors.maxLength.${name}|${max}`);
  };
  const amount = (name: "purchasePrice" | "marketValue" | "salvageValue") => {
    if (!isAmount(values[name])) fail(name, "errors.number");
  };
  const date = (name: "purchaseDate" | "lastValuationDate" | "inServiceDate") => {
    if (parseDate(values[name]) === null) fail(name, "errors.date");
  };

  if (!values.name.trim()) fail("name", "errors.required.name");
  limit("name", 200);
  limit("description", 2000);
  const current = parseNumber(values.currentValue);
  if (current === undefined || !(current >= 0)) fail("currentValue", "errors.currentValue");
  amount("purchasePrice");
  amount("marketValue");
  date("purchaseDate");
  date("lastValuationDate");

  if (INSTITUTION_TYPES.includes(values.type)) limit("institutionName", 200);

  for (const name of SENSITIVE_FIELDS[values.type] ?? []) {
    const { op, value } = values.sensitive[name];
    const path = `sensitive.${name}.value`;
    if (op === "clear") continue;
    if (!value.trim()) {
      if (op === "replace") fail(path, "errors.sensitive.empty");
      // A policy without its number cannot be told from another.
      else if (values.type === "Insurance" && original?.type !== "Insurance" && !isStored(name, original)) {
        fail(path, "errors.required.policyNumber");
      }
    } else if (/[•●∙·*]/.test(value)) fail(path, "errors.sensitive.masked");
    else if (name === "accountNumber" && value.length > 100) fail(path, "errors.maxLength.accountNumber|100");
  }

  if (showsDepreciation(values.type, original) && values.depreciationMethod !== "None") {
    const months = parseNumber(values.usefulLifeMonths);
    if (months === undefined) fail("usefulLifeMonths", "errors.usefulLife");
    else if (!Number.isInteger(months) || months <= 0) fail("usefulLifeMonths", "errors.usefulLifeInvalid");
    amount("salvageValue");
    date("inServiceDate");
  }

  const detail = (name: string) => values.details[values.type]?.[name]?.trim() ?? "";
  /** Fields that the API takes only together. */
  const together = (names: string[]) => {
    for (const name of names) {
      if (!detail(name)) fail(`details.${values.type}.${name}`, `errors.required.${name}`);
    }
  };
  if (values.type === "Investment") {
    const stored = original?.type === "Investment" && original.metadata?.type === "Investment"
      ? original.metadata.holdings?.[0]?.holdingType ?? "" : "";
    const type = detail("investmentType");
    // A stored holding with only a type may stay so, and an emptied holding is removed.
    if (["ticker", "shares", "costBasis"].some(detail) || (type && type !== stored)) {
      together(["investmentType", "ticker", "shares"]);
    }
  }
  if (values.type === "Retirement" && (detail("employerMatch") || detail("employerMatchOnFirst"))) {
    together(["employerMatch", "employerMatchOnFirst"]);
  }

  for (const field of fieldsFor(values.type)) {
    if (!isFieldShown(values.type, field.name, values)) continue;
    const value = values.details[values.type]?.[field.name] ?? "";
    const path = `details.${values.type}.${field.name}`;
    if (!value.trim()) {
      if (isRequired(values.type, field, original, values)) fail(path, `errors.required.${field.name}`);
    } else if (field.type === "date") {
      if (parseDate(value) === null) fail(path, "errors.date");
    } else if (field.type === "number") {
      const problem = field.unit === "percent" ? percentProblem(field.name, value) : undefined;
      if (problem) fail(path, problem);
      else if (!isAmount(value)) fail(path, "errors.number");
      else if (field.step === "1" && !Number.isInteger(parseNumber(value))) fail(path, "errors.integer");
    }
  }
});

export const assetFormSchema = createAssetFormSchema();
