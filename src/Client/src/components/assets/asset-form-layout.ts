/**
 * Where each asset field sits on the add and edit pages (AB#1299).
 *
 * Widths are columns out of 12 from the `lg` breakpoint; every full row adds up to 12.
 */
import type { AssetType } from "@/types/assets";
import { TYPE_SPECIFIC_FIELDS, type FieldDef } from "./type-specific-fields";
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

const item: [string, FieldWidth][] = [
  ["category", 6], ["condition", 6], ["provenance", 12], ["appraiserName", 6], ["lastAppraisalDate", 6],
];

/** Order and width of each type's section. `institutionName` and `accountNumber` are shared values. */
export const TYPE_LAYOUT: Partial<Record<AssetType, [string, FieldWidth][]>> = {
  RealEstate: [
    ["propertyType", 4], ["address", 8],
    ["city", 6], ["state", 3], ["zip", 3],
    ["sqFeet", 3], ["lotSize", 3], ["yearBuilt", 2], ["bedrooms", 2], ["bathrooms", 2],
  ],
  Vehicle: [["make", 5], ["model", 5], ["year", 2], ["vin", 5], ["licensePlate", 3], ["color", 2], ["mileage", 2]],
  Investment: [
    ["investmentType", 4], ["institutionName", 4], ["accountNumber", 4],
    ["ticker", 3], ["shares", 3], ["costBasis", 3], ["brokerage", 3],
  ],
  Retirement: [
    ["accountType", 4], ["institutionName", 4], ["accountNumber", 4],
    ["employerMatch", 4], ["vestedPercent", 4], ["annualContribution", 4],
  ],
  BankAccount: [
    ["accountType", 4], ["institutionName", 4], ["accountNumber", 4],
    ["routingNumber", 4], ["interestRate", 4], ["maturityDate", 4],
  ],
  Insurance: [
    ["policyType", 3], ["policyNumber", 3], ["institutionName", 3], ["accountNumber", 3],
    ["premiumAmount", 3], ["premiumFrequency", 3], ["cashValue", 3], ["deathBenefit", 3],
  ],
  Business: [["entityType", 4], ["ownershipPercent", 4], ["ein", 4], ["industry", 6], ["annualRevenue", 6]],
  PersonalProperty: item,
  Collectible: item,
  Cryptocurrency: [
    ["coinSymbol", 4], ["quantity", 4], ["stakingApy", 4],
    ["exchangeWallet", 4], ["institutionName", 4], ["accountNumber", 4],
    ["walletAddress", 12],
  ],
  IntellectualProperty: [
    ["ipType", 4], ["registrationNumber", 4], ["licensee", 4],
    ["filingDate", 4], ["expirationDate", 4], ["royaltyRate", 4],
  ],
};

/**
 * Key under which a type's details are held in the form. Personal property and
 * collectibles have the same fields, so switching between them keeps the values.
 */
export function detailGroup(type: AssetType): string {
  return type === "PersonalProperty" || type === "Collectible" ? "Item" : type;
}

export function fieldsFor(type: AssetType): FieldDef[] {
  return TYPE_SPECIFIC_FIELDS[type] ?? [];
}

/** The maturity date is for CDs, but a stored value is never hidden. */
export function isFieldShown(type: AssetType, name: string, values: AssetFormValues): boolean {
  if (type !== "BankAccount" || name !== "maturityDate") return true;
  const details = values.details.BankAccount;
  return details?.accountType === "CD" || !!details?.maturityDate;
}
