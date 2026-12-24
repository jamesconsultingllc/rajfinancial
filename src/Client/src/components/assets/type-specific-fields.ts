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
  /** English label used only by the side panel, which this item replaces */
  label: string;
  /** Placeholder used only by the side panel */
  placeholder?: string;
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
  { name: "make", label: "Make", labelKey: "fields.make", type: "text", required: true, placeholder: "e.g. Toyota" },
  { name: "model", label: "Model", labelKey: "fields.model", type: "text", required: true, placeholder: "e.g. Camry" },
  { name: "year", label: "Year", labelKey: "fields.year", type: "number", required: true, step: "1", placeholder: "2024" },
  { name: "vin", label: "VIN", labelKey: "fields.vin", type: "text", helpKey: "help.Vehicle.vin", placeholder: "Vehicle ID Number" },
  { name: "mileage", label: "Mileage", labelKey: "fields.mileage", type: "number", step: "1", grouped: true, placeholder: "0" },
  { name: "color", label: "Color", labelKey: "fields.color", type: "text", placeholder: "e.g. Silver" },
  { name: "licensePlate", label: "License Plate", labelKey: "fields.licensePlate", type: "text", placeholder: "e.g. ABC-1234" },
];

const realEstateFields: FieldDef[] = [
  { name: "propertyType", label: "Property Type", labelKey: "fields.propertyType", type: "select", required: true, options: opts("PropertyType", "SingleFamily", "Condo", "Townhouse", "MultiFamily", "Land", "Commercial", "Other"), helpKey: "help.RealEstate.propertyType" },
  { name: "address", label: "Address", labelKey: "fields.address", type: "text", required: true, placeholder: "Street address" },
  { name: "city", label: "City", labelKey: "fields.city", type: "text", required: true, placeholder: "City" },
  { name: "state", label: "State", labelKey: "fields.state", type: "text", required: true, placeholder: "State" },
  { name: "zip", label: "ZIP", labelKey: "fields.zip", type: "text", required: true, placeholder: "ZIP code" },
  { name: "sqFeet", label: "Sq Feet", labelKey: "fields.sqFeet", type: "number", step: "1", unit: "sqft", grouped: true, placeholder: "0" },
  { name: "yearBuilt", label: "Year Built", labelKey: "fields.yearBuilt", type: "number", step: "1", placeholder: "2000" },
  { name: "bedrooms", label: "Bedrooms", labelKey: "fields.bedrooms", type: "number", step: "1", placeholder: "0" },
  { name: "bathrooms", label: "Bathrooms", labelKey: "fields.bathrooms", type: "number", step: "0.5", placeholder: "0" },
  { name: "lotSize", label: "Lot Size (acres)", labelKey: "fields.lotSize", type: "number", step: "0.01", helpKey: "help.RealEstate.lotSize", unit: "acres", placeholder: "0" },
];

const investmentFields: FieldDef[] = [
  { name: "investmentType", label: "Investment Type", labelKey: "fields.investmentType", type: "select", required: true, options: opts("InvestmentType", "Stocks", "Bonds", "MutualFunds", "ETF", "Options", "Other") },
  { name: "ticker", label: "Ticker", labelKey: "fields.ticker", type: "text", helpKey: "help.Investment.ticker", placeholder: "e.g. AAPL" },
  { name: "shares", label: "Shares", labelKey: "fields.shares", type: "number", step: "0.0001", helpKey: "help.Investment.shares", placeholder: "0" },
  { name: "costBasis", label: "Cost Basis ($)", labelKey: "fields.costBasis", type: "number", step: "0.01", helpKey: "help.Investment.costBasis", money: true, placeholder: "0" },
  { name: "brokerage", label: "Brokerage", labelKey: "fields.brokerage", type: "text", placeholder: "e.g. Fidelity" },
];

const retirementFields: FieldDef[] = [
  { name: "accountType", label: "Account Type", labelKey: "fields.accountType", type: "select", required: true, options: opts("RetirementAccountType", "401k", "IRA", "RothIRA", "SEP_IRA", "Pension", "403b", "Other"), helpKey: "help.Retirement.accountType" },
  { name: "employerMatch", label: "Employer Match (%)", labelKey: "fields.employerMatch", type: "number", step: "0.1", helpKey: "help.Retirement.employerMatch", unit: "percent", placeholder: "0" },
  { name: "vestedPercent", label: "Vested (%)", labelKey: "fields.vestedPercent", type: "number", step: "0.1", helpKey: "help.Retirement.vestedPercent", unit: "percent", placeholder: "0" },
  { name: "annualContribution", label: "Annual Contribution ($)", labelKey: "fields.annualContribution", type: "number", step: "0.01", helpKey: "help.Retirement.annualContribution", money: true, placeholder: "0" },
];

const bankAccountFields: FieldDef[] = [
  { name: "accountType", label: "Account Type", labelKey: "fields.accountType", type: "select", required: true, options: opts("BankAccountType", "Checking", "Savings", "MoneyMarket", "CD", "HYSA", "Other"), helpKey: "help.BankAccount.accountType" },
  { name: "routingNumber", label: "Routing Number", labelKey: "fields.routingNumber", type: "text", helpKey: "help.BankAccount.routingNumber", placeholder: "Routing number" },
  { name: "interestRate", label: "Interest Rate (%)", labelKey: "fields.interestRate", type: "number", step: "0.01", helpKey: "help.BankAccount.interestRate", unit: "percent", placeholder: "0" },
  { name: "maturityDate", label: "Maturity Date", labelKey: "fields.maturityDate", type: "date", helpKey: "help.BankAccount.maturityDate" },
];

const insuranceFields: FieldDef[] = [
  { name: "policyType", label: "Policy Type", labelKey: "fields.policyType", type: "select", required: true, options: opts("InsurancePolicyType", "WholeLife", "UniversalLife", "TermLife", "Annuity", "Other"), helpKey: "help.Insurance.policyType" },
  { name: "policyNumber", label: "Policy Number", labelKey: "fields.policyNumber", type: "text", required: true, placeholder: "Policy #" },
  { name: "cashValue", label: "Cash Value ($)", labelKey: "fields.cashValue", type: "number", step: "0.01", helpKey: "help.Insurance.cashValue", money: true, placeholder: "0" },
  { name: "deathBenefit", label: "Death Benefit ($)", labelKey: "fields.deathBenefit", type: "number", step: "0.01", helpKey: "help.Insurance.deathBenefit", money: true, placeholder: "0" },
  { name: "premiumAmount", label: "Premium Amount ($)", labelKey: "fields.premiumAmount", type: "number", step: "0.01", helpKey: "help.Insurance.premiumAmount", money: true, placeholder: "0" },
  { name: "premiumFrequency", label: "Premium Frequency", labelKey: "fields.premiumFrequency", type: "select", options: opts("PremiumFrequency", "Monthly", "Quarterly", "SemiAnnually", "Annually") },
];

const businessFields: FieldDef[] = [
  { name: "entityType", label: "Entity Type", labelKey: "fields.entityType", type: "select", required: true, options: opts("BusinessEntityType", "SoleProprietorship", "Partnership", "LLC", "Corporation", "SCorp", "Other"), helpKey: "help.Business.entityType" },
  { name: "ownershipPercent", label: "Ownership (%)", labelKey: "fields.ownershipPercent", type: "number", required: true, step: "0.01", helpKey: "help.Business.ownershipPercent", unit: "percent", placeholder: "100" },
  { name: "ein", label: "EIN", labelKey: "fields.ein", type: "text", helpKey: "help.Business.ein", placeholder: "XX-XXXXXXX" },
  { name: "industry", label: "Industry", labelKey: "fields.industry", type: "text", placeholder: "e.g. Technology" },
  { name: "annualRevenue", label: "Annual Revenue ($)", labelKey: "fields.annualRevenue", type: "number", step: "0.01", money: true, placeholder: "0" },
];

const cryptoFields: FieldDef[] = [
  { name: "coinSymbol", label: "Coin Symbol", labelKey: "fields.coinSymbol", type: "text", required: true, helpKey: "help.Cryptocurrency.coinSymbol", placeholder: "e.g. BTC" },
  { name: "quantity", label: "Quantity", labelKey: "fields.quantity", type: "number", required: true, step: "0.00000001", placeholder: "0" },
  { name: "exchangeWallet", label: "Exchange / Wallet", labelKey: "fields.exchangeWallet", type: "text", placeholder: "e.g. Coinbase" },
  { name: "stakingApy", label: "Staking APY (%)", labelKey: "fields.stakingApy", type: "number", step: "0.01", helpKey: "help.Cryptocurrency.stakingApy", unit: "percent", placeholder: "0" },
  { name: "walletAddress", label: "Wallet Address", labelKey: "fields.walletAddress", type: "text", placeholder: "Address" },
];

const collectibleFields: FieldDef[] = [
  { name: "category", label: "Category", labelKey: "fields.category", type: "text", required: true, placeholder: "e.g. Fine Art" },
  { name: "condition", label: "Condition", labelKey: "fields.condition", type: "select", options: opts("ItemCondition", "Mint", "Excellent", "Good", "Fair", "Poor"), helpKey: "help.Collectible.condition" },
  { name: "provenance", label: "Provenance", labelKey: "fields.provenance", type: "text", helpKey: "help.Collectible.provenance", placeholder: "Origin / history" },
  { name: "appraiserName", label: "Appraiser Name", labelKey: "fields.appraiserName", type: "text", placeholder: "Appraiser" },
  { name: "lastAppraisalDate", label: "Last Appraisal Date", labelKey: "fields.lastAppraisalDate", type: "date" },
];

const ipFields: FieldDef[] = [
  { name: "ipType", label: "IP Type", labelKey: "fields.ipType", type: "select", required: true, options: opts("IpType", "Patent", "Trademark", "Copyright", "TradeSecret", "Other"), helpKey: "help.IntellectualProperty.ipType" },
  { name: "registrationNumber", label: "Registration Number", labelKey: "fields.registrationNumber", type: "text", helpKey: "help.IntellectualProperty.registrationNumber", placeholder: "Reg #" },
  { name: "filingDate", label: "Filing Date", labelKey: "fields.filingDate", type: "date" },
  { name: "expirationDate", label: "Expiration Date", labelKey: "fields.expirationDate", type: "date" },
  { name: "licensee", label: "Licensee", labelKey: "fields.licensee", type: "text", placeholder: "Licensed to" },
  { name: "royaltyRate", label: "Royalty Rate (%)", labelKey: "fields.royaltyRate", type: "number", step: "0.01", helpKey: "help.IntellectualProperty.royaltyRate", unit: "percent", placeholder: "0" },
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
