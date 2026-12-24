/**
 * Validation for the add and edit asset pages. Limits match the API validators.
 *
 * A message is a translation key, optionally followed by `|` and the limit.
 */
import { z } from "zod";
import { ASSET_TYPES, detailGroup, fieldsFor, isFieldShown, TYPE_LAYOUT } from "./asset-form-layout";
import { DEPRECIATION_TYPES } from "./type-specific-fields";
import { parseDate, parseNumber } from "./asset-form-values";
import { isRequired } from "./asset-form-mapping";
import type { AssetDetailDto } from "@/types/assets";

const text = z.string();

const fields = z.object({
  type: z.enum(ASSET_TYPES as [string, ...string[]]),
  name: text, currentValue: text, description: text, institutionName: text, accountNumber: text,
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
  const limit = (name: "name" | "description" | "accountNumber" | "institutionName", max: number) => {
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

  if (TYPE_LAYOUT[values.type]?.some(([name]) => name === "institutionName")) {
    limit("institutionName", 200);
    limit("accountNumber", 100);
  }

  if (DEPRECIATION_TYPES.includes(values.type) && values.depreciationMethod !== "None") {
    const months = parseNumber(values.usefulLifeMonths);
    if (months === undefined) fail("usefulLifeMonths", "errors.usefulLife");
    else if (!Number.isInteger(months) || months <= 0) fail("usefulLifeMonths", "errors.usefulLifeInvalid");
    amount("salvageValue");
    date("inServiceDate");
  }

  const group = detailGroup(values.type);
  for (const field of fieldsFor(values.type)) {
    if (!isFieldShown(values.type, field.name, values)) continue;
    const value = values.details[group]?.[field.name] ?? "";
    const path = `details.${group}.${field.name}`;
    if (!value.trim()) {
      if (isRequired(values.type, field, original)) fail(path, `errors.required.${field.name}`);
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
