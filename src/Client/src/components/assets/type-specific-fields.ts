/**
 * Type-specific field definitions for asset forms.
 *
 * @description Defines the dynamic form fields rendered for each asset type.
 * Option labels use i18n translation keys (`labelKey`) resolved at render time
 * via `t()`. Fields may include a `helpKey` referencing contextual help text
 * in the `assets` i18n namespace.
 */
import type { AssetType, SensitiveName, AssetDetailDto } from "@/types/assets";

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
  /** `[field, value]`: shown for that choice, or when it has a value of its own. */
  shownWhen?: [string, string];
}

type FieldOptions = Omit<FieldDef, "name" | "labelKey" | "type" | "options">;

const field = (name: string, type: FieldDef["type"], more: FieldOptions): FieldDef =>
  ({ name, labelKey: `fields.${name}`, type, ...more });
const text = (name: string, more: FieldOptions = {}) => field(name, "text", more);
const number = (name: string, more: FieldOptions = {}) => field(name, "number", more);

/** A select whose options are labelled by `options.<enumName>.<value>`. */
const select = (name: string, enumName: string, values: string[], more: FieldOptions = {}): FieldDef => ({
  ...field(name, "select", more),
  options: values.map(value => ({ value, labelKey: `options.${enumName}.${value}` })),
});

const HOLDING_TYPES = ["Stocks", "Bonds", "MutualFunds", "Etf", "Options", "Other"];

const vehicleFields: FieldDef[] = [
  text("make", { required: true }),
  text("model", { required: true }),
  number("year", { required: true, step: "1" }),
  number("mileage", { step: "1", grouped: true }),
  text("color"),
  text("licensePlate"),
];

const realEstateFields: FieldDef[] = [
  select("propertyType", "PropertyType",
    ["SingleFamily", "Condo", "Townhouse", "MultiFamily", "Land", "Commercial", "Other"],
    { required: true, helpKey: "help.RealEstate.propertyType" }),
  text("address", { required: true }),
  text("address2"),
  text("city", { required: true }),
  text("state", { required: true }),
  text("zip", { required: true }),
  number("sqFeet", { step: "1", unit: "sqft", grouped: true }),
  number("yearBuilt", { step: "1" }),
  number("bedrooms", { step: "1" }),
  number("bathrooms", { step: "0.5" }),
  number("lotSize", { step: "0.01", helpKey: "help.RealEstate.lotSize", unit: "acres" }),
];

const investmentFields: FieldDef[] = [
  select("accountType", "InvestmentAccountType", ["Individual", "Joint", "Custodial", "Trust", "Rsu", "Other"],
    { required: true }),
  // The next four describe one holding; see `asset-form-schema` for which are required.
  select("investmentType", "HoldingType", HOLDING_TYPES),
  text("ticker", { helpKey: "help.Investment.ticker" }),
  number("shares", { step: "0.0001", helpKey: "help.Investment.shares" }),
  number("costBasis", { step: "0.01", helpKey: "help.Investment.costBasis", money: true }),
  { name: "grantDate", labelKey: "fields.grantDate", type: "date", required: true, shownWhen: ["accountType", "Rsu"] },
  number("totalSharesGranted", { required: true, shownWhen: ["accountType", "Rsu"] }),
];

const retirementFields: FieldDef[] = [
  select("accountType", "RetirementAccountType", ["401k", "Ira", "RothIra", "sep_ira", "Pension", "403b", "Other"],
    { required: true, helpKey: "help.Retirement.accountType" }),
  number("employerMatch", { step: "0.1", helpKey: "help.Retirement.employerMatch", unit: "percent" }),
  number("employerMatchOnFirst", { step: "0.1", helpKey: "help.Retirement.employerMatchOnFirst", unit: "percent" }),
  number("vestedPercent", { step: "0.1", helpKey: "help.Retirement.vestedPercent", unit: "percent" }),
  number("annualContribution", { step: "0.01", helpKey: "help.Retirement.annualContribution", money: true }),
];

const bankAccountFields: FieldDef[] = [
  select("accountType", "BankAccountType", ["Checking", "Savings", "MoneyMarket", "Cd", "Hysa", "Other"],
    { required: true, helpKey: "help.BankAccount.accountType" }),
  number("interestRate", { step: "0.01", helpKey: "help.BankAccount.interestRate", unit: "percent" }),
  {
    name: "maturityDate", labelKey: "fields.maturityDate", type: "date",
    helpKey: "help.BankAccount.maturityDate", shownWhen: ["accountType", "Cd"],
  },
];

const insuranceFields: FieldDef[] = [
  select("policyType", "InsurancePolicyType", ["WholeLife", "UniversalLife", "TermLife", "Annuity", "Other"],
    { required: true, helpKey: "help.Insurance.policyType" }),
  number("cashValue", { step: "0.01", helpKey: "help.Insurance.cashValue", money: true }),
  number("deathBenefit", { step: "0.01", helpKey: "help.Insurance.deathBenefit", money: true }),
  number("premiumAmount", { step: "0.01", helpKey: "help.Insurance.premiumAmount", money: true }),
  select("premiumFrequency", "PremiumFrequency", ["Monthly", "Quarterly", "SemiAnnually", "Annually"]),
];

const businessFields: FieldDef[] = [
  select("entityType", "BusinessEntityType",
    ["SoleProprietorship", "Partnership", "Llc", "Corporation", "SCorp", "Other"],
    { required: true, helpKey: "help.Business.entityType" }),
  number("ownershipPercent", { required: true, step: "0.01", helpKey: "help.Business.ownershipPercent", unit: "percent" }),
  text("industry"),
  number("annualRevenue", { step: "0.01", money: true }),
];

const cryptoFields: FieldDef[] = [
  select("walletType", "CryptoWalletType",
    ["Exchange", "HardwareWallet", "SoftwareWallet", "CustodialAccount", "Other"], { required: true }),
  text("coinSymbol", { required: true, helpKey: "help.Cryptocurrency.coinSymbol" }),
  number("quantity", { required: true, step: "0.00000001" }),
  number("stakingApy", { step: "0.01", helpKey: "help.Cryptocurrency.stakingApy", unit: "percent" }),
];

const condition = select("condition", "ItemCondition", ["Mint", "Excellent", "Good", "Fair", "Poor"],
  { helpKey: "help.Collectible.condition" });
const customCategory = text("customCategory", { shownWhen: ["category", "Other"] });
const appraisal: FieldDef[] = [
  text("appraiserName"),
  { name: "lastAppraisalDate", labelKey: "fields.lastAppraisalDate", type: "date" },
];

const collectibleFields: FieldDef[] = [
  select("category", "CollectibleCategory",
    ["Coins", "Stamps", "Wine", "Art", "Antiques", "SportsMemorabilia", "Comics", "TradingCards", "Toys", "Other"],
    { required: true }),
  customCategory,
  condition,
  text("provenance", { helpKey: "help.Collectible.provenance" }),
  ...appraisal,
];

const personalPropertyFields: FieldDef[] = [
  select("category", "PersonalPropertyCategory",
    ["Jewelry", "Furniture", "Electronics", "MusicalInstrument", "Firearm", "Clothing", "Appliance", "Tool",
      "SportingGoods", "Other"],
    { required: true }),
  customCategory,
  condition,
  text("brand"),
  text("modelNumber"),
  text("serialNumber"),
  ...appraisal,
];

const ipFields: FieldDef[] = [
  select("ipType", "IpType", ["Patent", "Trademark", "Copyright", "TradeSecret", "Other"],
    { required: true, helpKey: "help.IntellectualProperty.ipType" }),
  text("registrationNumber", { helpKey: "help.IntellectualProperty.registrationNumber" }),
  { name: "filingDate", labelKey: "fields.filingDate", type: "date" },
  { name: "expirationDate", labelKey: "fields.expirationDate", type: "date" },
  text("licensee"),
  number("royaltyRate", { step: "0.01", helpKey: "help.IntellectualProperty.royaltyRate", unit: "percent" }),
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
  PersonalProperty: personalPropertyFields,
  IntellectualProperty: ipFields,
};

/** The protected values the form offers for each type. The API masks them. */
export const SENSITIVE_FIELDS: Partial<Record<AssetType, SensitiveName[]>> = {
  Vehicle: ["vin"],
  Investment: ["accountNumber"],
  Retirement: ["accountNumber"],
  BankAccount: ["accountNumber", "routingNumber"],
  Insurance: ["accountNumber"],
  Business: ["ein"],
  Cryptocurrency: ["accountNumber"],
};

export const SENSITIVE_NAMES: SensitiveName[] = ["accountNumber", "routingNumber", "ein", "vin"];

export const INSTITUTION_TYPES: AssetType[] = [
  "Investment", "Retirement", "BankAccount", "Insurance", "Cryptocurrency",
];

export const DEPRECIATION_TYPES: AssetType[] = [
  "Vehicle", "RealEstate", "PersonalProperty", "IntellectualProperty", "Other",
];

/**
 * Whether the depreciation section applies: the type depreciates, or the asset already has
 * depreciation stored. Stored values are always shown, and kept until the person clears them.
 */
export function showsDepreciation(type: AssetType, stored?: Partial<Pick<AssetDetailDto,
  "depreciationMethod" | "usefulLifeMonths" | "salvageValue" | "inServiceDate">>): boolean {
  return DEPRECIATION_TYPES.includes(type)
    || (stored?.depreciationMethod ?? "None") !== "None"
    || [stored?.usefulLifeMonths, stored?.salvageValue, stored?.inServiceDate]
      .some((value) => value !== undefined && value !== null);
}
