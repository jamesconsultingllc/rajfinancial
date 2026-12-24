/**
 * Where each asset field sits on the add and edit pages (AB#1299).
 *
 * Widths are columns out of 12 from the `lg` breakpoint; every full row adds up to 12.
 */
import type { AssetType, SensitiveName } from "@/types/assets";
import { SENSITIVE_NAMES, TYPE_SPECIFIC_FIELDS, type FieldDef } from "./type-specific-fields";
import type { AssetFormValues } from "./asset-form-schema";

export const ASSET_TYPES: AssetType[] = [
  "RealEstate", "Vehicle", "Investment", "Retirement", "BankAccount", "Insurance",
  "Business", "PersonalProperty", "Collectible", "Cryptocurrency", "IntellectualProperty", "Other",
];

export function isAssetType(value: string | null | undefined): value is AssetType {
  return ASSET_TYPES.includes(value as AssetType);
}

/** Types whose purchase fields start closed, because few people fill them in. */
export const QUIET_PURCHASE_TYPES: AssetType[] = ["BankAccount", "Retirement", "Insurance"];

export type FieldWidth = 2 | 3 | 4 | 5 | 6 | 8 | 12;

/** The grid columns a field of each width takes. */
export const SPAN: Record<FieldWidth, string> = {
  2: "lg:col-span-2",
  3: "lg:col-span-3",
  4: "lg:col-span-4",
  5: "lg:col-span-5",
  6: "lg:col-span-6",
  8: "sm:col-span-2 lg:col-span-8",
  12: "sm:col-span-2 lg:col-span-12",
};

/**
 * Order and width of each type's section. `institutionName` and the protected
 * values (`SENSITIVE_NAMES`) are not among the type's details.
 */
export const TYPE_LAYOUT: Partial<Record<AssetType, [string, FieldWidth][]>> = {
  RealEstate: [
    ["propertyType", 4], ["address", 8], ["address2", 12],
    ["city", 6], ["state", 3], ["zip", 3],
    ["sqFeet", 3], ["lotSize", 3], ["yearBuilt", 2], ["bedrooms", 2], ["bathrooms", 2],
  ],
  Vehicle: [["make", 5], ["model", 5], ["year", 2], ["vin", 5], ["licensePlate", 3], ["color", 2], ["mileage", 2]],
  Investment: [
    ["accountType", 4], ["institutionName", 4], ["accountNumber", 4],
    ["investmentType", 3], ["ticker", 3], ["shares", 3], ["costBasis", 3],
    ["grantDate", 6], ["totalSharesGranted", 6],
  ],
  Retirement: [
    ["accountType", 4], ["institutionName", 4], ["accountNumber", 4],
    ["employerMatch", 3], ["employerMatchOnFirst", 3], ["vestedPercent", 3], ["annualContribution", 3],
  ],
  BankAccount: [
    ["accountType", 4], ["institutionName", 4], ["accountNumber", 4],
    ["routingNumber", 4], ["interestRate", 4], ["maturityDate", 4],
  ],
  Insurance: [
    ["policyType", 4], ["institutionName", 4], ["accountNumber", 4],
    ["premiumAmount", 3], ["premiumFrequency", 3], ["cashValue", 3], ["deathBenefit", 3],
  ],
  Business: [["entityType", 4], ["ownershipPercent", 4], ["ein", 4], ["industry", 6], ["annualRevenue", 6]],
  PersonalProperty: [
    ["category", 4], ["customCategory", 4], ["condition", 4],
    ["brand", 4], ["modelNumber", 4], ["serialNumber", 4],
    ["appraiserName", 6], ["lastAppraisalDate", 6],
  ],
  Collectible: [
    ["category", 4], ["customCategory", 4], ["condition", 4],
    ["provenance", 12], ["appraiserName", 6], ["lastAppraisalDate", 6],
  ],
  Cryptocurrency: [
    ["walletType", 4], ["institutionName", 4], ["accountNumber", 4],
    ["coinSymbol", 4], ["quantity", 4], ["stakingApy", 4],
  ],
  IntellectualProperty: [
    ["ipType", 4], ["registrationNumber", 4], ["licensee", 4],
    ["filingDate", 4], ["expirationDate", 4], ["royaltyRate", 4],
  ],
};

const isSensitive = (name: string): name is SensitiveName => (SENSITIVE_NAMES as string[]).includes(name);

/** Where a laid-out field's value is in the form. */
export function fieldPath(type: AssetType, name: string): string {
  if (name === "institutionName") return name;
  return isSensitive(name) ? `sensitive.${name}.value` : `details.${type}.${name}`;
}

export function fieldsFor(type: AssetType): FieldDef[] {
  return TYPE_SPECIFIC_FIELDS[type] ?? [];
}

/** Some fields belong to one choice, but a stored value is never hidden. */
export function isFieldShown(type: AssetType, name: string, values: AssetFormValues): boolean {
  const when = fieldsFor(type).find(field => field.name === name)?.shownWhen;
  if (!when) return true;
  const details = values.details[type];
  return details?.[when[0]] === when[1] || !!details?.[name];
}
