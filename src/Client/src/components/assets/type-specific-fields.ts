/**
 * Type-specific field definitions for asset forms.
 *
 * @description Defines the dynamic form fields rendered for each asset type.
 * Option labels use i18n translation keys (`labelKey`) resolved at render time
 * via `t()`. Fields may include a `helpKey` referencing contextual help text
 * in the `assets` i18n namespace.
 */
import { type AssetType } from "@/types/assets";

export interface FieldDef {
  /** Form field name (maps to form state key) */
  name: string;
  /** i18n key of the field's label (resolved in `assets` namespace) */
  labelKey: string;
  /** Input type */
  type: "text" | "number" | "date" | "select" | "textarea";
  /** Whether the field is required */
  required?: boolean;
  /** Select options with translation keys for labels */
  options?: { value: string; labelKey: string }[];
  /** Step attribute for number inputs */
  step?: string;
  /** Unit shown inside the field; see `units.*` in the `assets` namespace */
  unit?: "sqft" | "acres" | "percent" | "months";
  /** A US dollar amount */
  money?: boolean;
  /** A count shown with thousands separators */
  grouped?: boolean;
  /** i18n key for contextual help tooltip (resolved in `assets` namespace) */
  helpKey?: string;
}

/**
 * Creates select options with i18n label keys.
 *
 * @param enumName - The enum/group name used as prefix in translation keys
 * @param values - The raw option values
 * @returns Array of options with `value` and `labelKey` for i18n resolution
 *
 * @example
 * opts("PropertyType", "SingleFamily", "Condo")
 * // => [{ value: "SingleFamily", labelKey: "options.PropertyType.SingleFamily" }, ...]
 */
function opts(enumName: string, ...values: string[]) {
  return values.map((v) => ({ value: v, labelKey: `options.${enumName}.${v}` }));
}

const vehicleFields: FieldDef[] = [
  { name: "make", labelKey: "fields.make", type: "text", required: true },
  { name: "model", labelKey: "fields.model", type: "text", required: true },
  { name: "year", labelKey: "fields.year", type: "number", required: true, step: "1" },
  { name: "vin", labelKey: "fields.vin", type: "text", helpKey: "help.Vehicle.vin" },
  { name: "mileage", labelKey: "fields.mileage", type: "number", step: "1", grouped: true },
  { name: "color", labelKey: "fields.color", type: "text" },
  { name: "licensePlate", labelKey: "fields.licensePlate", type: "text" },
];

const realEstateFields: FieldDef[] = [
  { name: "propertyType", labelKey: "fields.propertyType", type: "select", required: true, options: opts("PropertyType", "SingleFamily", "Condo", "Townhouse", "MultiFamily", "Land", "Commercial", "Other"), helpKey: "help.RealEstate.propertyType" },
  { name: "address", labelKey: "fields.address", type: "text", required: true },
  { name: "city", labelKey: "fields.city", type: "text", required: true },
  { name: "state", labelKey: "fields.state", type: "text", required: true },
  { name: "zip", labelKey: "fields.zip", type: "text", required: true },
  { name: "sqFeet", labelKey: "fields.sqFeet", type: "number", step: "1", unit: "sqft", grouped: true },
  { name: "yearBuilt", labelKey: "fields.yearBuilt", type: "number", step: "1" },
  { name: "bedrooms", labelKey: "fields.bedrooms", type: "number", step: "1" },
  { name: "bathrooms", labelKey: "fields.bathrooms", type: "number", step: "0.5" },
  { name: "lotSize", labelKey: "fields.lotSize", type: "number", step: "0.01", helpKey: "help.RealEstate.lotSize", unit: "acres" },
];

const investmentFields: FieldDef[] = [
  { name: "investmentType", labelKey: "fields.investmentType", type: "select", required: true, options: opts("InvestmentType", "Stocks", "Bonds", "MutualFunds", "ETF", "Options", "Other") },
  { name: "ticker", labelKey: "fields.ticker", type: "text", helpKey: "help.Investment.ticker" },
  { name: "shares", labelKey: "fields.shares", type: "number", step: "0.0001", helpKey: "help.Investment.shares" },
  { name: "costBasis", labelKey: "fields.costBasis", type: "number", step: "0.01", helpKey: "help.Investment.costBasis", money: true },
  { name: "brokerage", labelKey: "fields.brokerage", type: "text" },
];

const retirementFields: FieldDef[] = [
  { name: "accountType", labelKey: "fields.accountType", type: "select", required: true, options: opts("RetirementAccountType", "401k", "IRA", "RothIRA", "SEP_IRA", "Pension", "403b", "Other"), helpKey: "help.Retirement.accountType" },
  { name: "employerMatch", labelKey: "fields.employerMatch", type: "number", step: "0.1", helpKey: "help.Retirement.employerMatch", unit: "percent" },
  { name: "vestedPercent", labelKey: "fields.vestedPercent", type: "number", step: "0.1", helpKey: "help.Retirement.vestedPercent", unit: "percent" },
  { name: "annualContribution", labelKey: "fields.annualContribution", type: "number", step: "0.01", helpKey: "help.Retirement.annualContribution", money: true },
];

const bankAccountFields: FieldDef[] = [
  { name: "accountType", labelKey: "fields.accountType", type: "select", required: true, options: opts("BankAccountType", "Checking", "Savings", "MoneyMarket", "CD", "HYSA", "Other"), helpKey: "help.BankAccount.accountType" },
  { name: "routingNumber", labelKey: "fields.routingNumber", type: "text", helpKey: "help.BankAccount.routingNumber" },
  { name: "interestRate", labelKey: "fields.interestRate", type: "number", step: "0.01", helpKey: "help.BankAccount.interestRate", unit: "percent" },
  { name: "maturityDate", labelKey: "fields.maturityDate", type: "date", helpKey: "help.BankAccount.maturityDate" },
];

const insuranceFields: FieldDef[] = [
  { name: "policyType", labelKey: "fields.policyType", type: "select", required: true, options: opts("InsurancePolicyType", "WholeLife", "UniversalLife", "TermLife", "Annuity", "Other"), helpKey: "help.Insurance.policyType" },
  { name: "policyNumber", labelKey: "fields.policyNumber", type: "text", required: true },
  { name: "cashValue", labelKey: "fields.cashValue", type: "number", step: "0.01", helpKey: "help.Insurance.cashValue", money: true },
  { name: "deathBenefit", labelKey: "fields.deathBenefit", type: "number", step: "0.01", helpKey: "help.Insurance.deathBenefit", money: true },
  { name: "premiumAmount", labelKey: "fields.premiumAmount", type: "number", step: "0.01", helpKey: "help.Insurance.premiumAmount", money: true },
  { name: "premiumFrequency", labelKey: "fields.premiumFrequency", type: "select", options: opts("PremiumFrequency", "Monthly", "Quarterly", "SemiAnnually", "Annually") },
];

const businessFields: FieldDef[] = [
  { name: "entityType", labelKey: "fields.entityType", type: "select", required: true, options: opts("BusinessEntityType", "SoleProprietorship", "Partnership", "LLC", "Corporation", "SCorp", "Other"), helpKey: "help.Business.entityType" },
  { name: "ownershipPercent", labelKey: "fields.ownershipPercent", type: "number", required: true, step: "0.01", helpKey: "help.Business.ownershipPercent", unit: "percent" },
  { name: "ein", labelKey: "fields.ein", type: "text", helpKey: "help.Business.ein" },
  { name: "industry", labelKey: "fields.industry", type: "text" },
  { name: "annualRevenue", labelKey: "fields.annualRevenue", type: "number", step: "0.01", money: true },
];

const cryptoFields: FieldDef[] = [
  { name: "coinSymbol", labelKey: "fields.coinSymbol", type: "text", required: true, helpKey: "help.Cryptocurrency.coinSymbol" },
  { name: "quantity", labelKey: "fields.quantity", type: "number", required: true, step: "0.00000001" },
  { name: "exchangeWallet", labelKey: "fields.exchangeWallet", type: "text" },
  { name: "stakingApy", labelKey: "fields.stakingApy", type: "number", step: "0.01", helpKey: "help.Cryptocurrency.stakingApy", unit: "percent" },
  { name: "walletAddress", labelKey: "fields.walletAddress", type: "text" },
];

const collectibleFields: FieldDef[] = [
  { name: "category", labelKey: "fields.category", type: "text", required: true },
  { name: "condition", labelKey: "fields.condition", type: "select", options: opts("ItemCondition", "Mint", "Excellent", "Good", "Fair", "Poor"), helpKey: "help.Collectible.condition" },
  { name: "provenance", labelKey: "fields.provenance", type: "text", helpKey: "help.Collectible.provenance" },
  { name: "appraiserName", labelKey: "fields.appraiserName", type: "text" },
  { name: "lastAppraisalDate", labelKey: "fields.lastAppraisalDate", type: "date" },
];

const ipFields: FieldDef[] = [
  { name: "ipType", labelKey: "fields.ipType", type: "select", required: true, options: opts("IpType", "Patent", "Trademark", "Copyright", "TradeSecret", "Other"), helpKey: "help.IntellectualProperty.ipType" },
  { name: "registrationNumber", labelKey: "fields.registrationNumber", type: "text", helpKey: "help.IntellectualProperty.registrationNumber" },
  { name: "filingDate", labelKey: "fields.filingDate", type: "date" },
  { name: "expirationDate", labelKey: "fields.expirationDate", type: "date" },
  { name: "licensee", labelKey: "fields.licensee", type: "text" },
  { name: "royaltyRate", labelKey: "fields.royaltyRate", type: "number", step: "0.01", helpKey: "help.IntellectualProperty.royaltyRate", unit: "percent" },
];

export const TYPE_SPECIFIC_FIELDS: Partial<Record<AssetType, FieldDef[]>> = {
  Vehicle: vehicleFields,
  RealEstate: realEstateFields,
  Investment: investmentFields,
  Retirement: retirementFields,
  BankAccount: bankAccountFields,
  Insurance: insuranceFields,
  Business: businessFields,
  Cryptocurrency: cryptoFields,
  Collectible: collectibleFields,
  PersonalProperty: collectibleFields,
  IntellectualProperty: ipFields,
};

export const INSTITUTION_TYPES: AssetType[] = [
  "Investment", "Retirement", "BankAccount", "Insurance", "Cryptocurrency",
];

export const DEPRECIATION_TYPES: AssetType[] = [
  "Vehicle", "RealEstate", "Business", "PersonalProperty", "Collectible",
];
