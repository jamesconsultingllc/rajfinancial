import {
  Home, Car, TrendingUp, Landmark, Wallet, Shield, Briefcase,
  Package, Gem, Coins, Lightbulb, CircleDot, type LucideIcon,
} from "lucide-react";

/*
 * The API's asset contract (`Shared/Contracts/Assets`) as it is in JSON.
 * Enum values are the names the API writes; the fixtures written from the C#
 * types check them.
 */

export type AssetType =
  | "RealEstate" | "Vehicle" | "Investment" | "Retirement"
  | "BankAccount" | "Insurance" | "Business" | "PersonalProperty"
  | "Collectible" | "Cryptocurrency" | "IntellectualProperty" | "Other";

export type DepreciationMethod = "None" | "StraightLine" | "DecliningBalance" | "Macrs";
export type PropertyType = "SingleFamily" | "Condo" | "Townhouse" | "MultiFamily" | "Land" | "Commercial" | "Other";
export type HoldingType = "Stocks" | "Bonds" | "MutualFunds" | "Etf" | "Options" | "Other";
export type InvestmentAccountType = "Individual" | "Joint" | "Custodial" | "Trust" | "Rsu" | "Other";
export type RetirementAccountType = "401k" | "Ira" | "RothIra" | "sep_ira" | "Pension" | "403b" | "Other";
export type BankAccountType = "Checking" | "Savings" | "MoneyMarket" | "Cd" | "Hysa" | "Other";
export type InsurancePolicyType = "WholeLife" | "UniversalLife" | "TermLife" | "Annuity" | "Other";
export type PremiumFrequency = "Monthly" | "Quarterly" | "SemiAnnually" | "Annually";
export type PolicyRiderType =
  | "PaidUpAdditions" | "AccidentalDeath" | "WaiverOfPremium" | "ChildTerm"
  | "LongTermCare" | "ChronicIllness" | "GuaranteedInsurability" | "Other";
export type DividendOption =
  | "PaidUpAdditions" | "CashPayment" | "PremiumReduction" | "AccumulateAtInterest" | "Other";
export type BusinessEntityType = "SoleProprietorship" | "Partnership" | "Llc" | "Corporation" | "SCorp" | "Other";
export type ItemCondition = "Mint" | "Excellent" | "Good" | "Fair" | "Poor";
export type CollectibleCategory =
  | "Coins" | "Stamps" | "Wine" | "Art" | "Antiques" | "SportsMemorabilia"
  | "Comics" | "TradingCards" | "Toys" | "Other";
export type PersonalPropertyCategory =
  | "Jewelry" | "Furniture" | "Electronics" | "MusicalInstrument" | "Firearm"
  | "Clothing" | "Appliance" | "Tool" | "SportingGoods" | "Other";
export type CryptoWalletType = "Exchange" | "HardwareWallet" | "SoftwareWallet" | "CustodialAccount" | "Other";
export type IpType = "Patent" | "Trademark" | "Copyright" | "TradeSecret" | "Other";
export type IpStatus = "Pending" | "Active" | "Expired" | "Abandoned";

/* ------------------------------------------------------------------ */
/*  Metadata. Dates are ISO date-times.                                */
/* ------------------------------------------------------------------ */

export interface VehicleMetadata {
  type: "Vehicle";
  make: string;
  model: string;
  year: number;
  mileage?: number;
  color?: string;
  licensePlate?: string;
}

export interface RealEstateMetadata {
  type: "RealEstate";
  address: string;
  address2?: string;
  city: string;
  state: string;
  zipCode: string;
  country?: string;
  propertyType: PropertyType;
  squareFeet?: number;
  yearBuilt?: number;
  lotSizeAcres?: number;
  bedrooms?: number;
  bathrooms?: number;
}

export interface Holding {
  ticker: string;
  name?: string;
  holdingType: HoldingType;
  shares: number;
  costBasis?: number;
  currentPrice?: number;
}

export interface VestingEvent {
  date: string;
  shares: number;
}

export interface InvestmentMetadata {
  type: "Investment";
  accountType: InvestmentAccountType;
  holdings?: Holding[];
  grantDate?: string;
  totalSharesGranted?: number;
  sharesVested?: number;
  vestingSchedule?: VestingEvent[];
  ticker?: string;
  grantPricePerShare?: number;
}

export interface EmployerMatchTier {
  matchPercent: number;
  onFirst: number;
}

export interface RetirementMetadata {
  type: "Retirement";
  accountType: RetirementAccountType;
  employerMatchTiers?: EmployerMatchTier[];
  vestingPercent?: number;
  vestingScheduleMonths?: number;
  projectedAnnualContribution?: number;
  salary?: number;
}

export interface BankAccountMetadata {
  type: "BankAccount";
  bankAccountType: BankAccountType;
  apy?: number;
  maturityDate?: string;
  term?: number;
  isJointAccount?: boolean;
}

export interface PolicyRider {
  riderType: PolicyRiderType;
  name?: string;
  value?: number;
  annualCost?: number;
}

export interface InsuranceMetadata {
  type: "Insurance";
  policyType: InsurancePolicyType;
  cashValue?: number;
  deathBenefit?: number;
  premiumAmount?: number;
  premiumFrequency?: PremiumFrequency;
  policyStartDate?: string;
  policyEndDate?: string;
  riders?: PolicyRider[];
  dividendOption?: DividendOption;
  annualDividend?: number;
}

export interface StateRegistration {
  state: string;
  sosNumber?: string;
  filingDate?: string;
  isFormationState: boolean;
}

export interface BusinessMetadata {
  type: "Business";
  entityType: BusinessEntityType;
  ownershipPercent: number;
  naicsCode?: string;
  dunsNumber?: string;
  industry?: string;
  annualRevenue?: number;
  numberOfEmployees?: number;
  foundedDate?: string;
  registrations?: StateRegistration[];
}

export interface PersonalPropertyMetadata {
  type: "PersonalProperty";
  category: PersonalPropertyCategory;
  customCategory?: string;
  condition?: ItemCondition;
  serialNumber?: string;
  brand?: string;
  modelNumber?: string;
  appraiserName?: string;
  lastAppraisalDate?: string;
  insuredValue?: number;
}

export interface CollectibleMetadata {
  type: "Collectible";
  category: CollectibleCategory;
  customCategory?: string;
  condition?: ItemCondition;
  provenance?: string;
  serialNumber?: string;
  certificationBody?: string;
  certificationNumber?: string;
  grade?: string;
  edition?: string;
  artist?: string;
  appraiserName?: string;
  lastAppraisalDate?: string;
  insuredValue?: number;
}

export interface CryptoHolding {
  coinSymbol: string;
  coinName?: string;
  quantity: number;
  costBasis?: number;
  currentPrice?: number;
  isStaking?: boolean;
  stakingApy?: number;
}

export interface CryptocurrencyMetadata {
  type: "Cryptocurrency";
  walletType: CryptoWalletType;
  holdings: CryptoHolding[];
}

export interface IntellectualPropertyMetadata {
  type: "IntellectualProperty";
  ipType: IpType;
  registrationNumber?: string;
  jurisdiction?: string;
  filingDate?: string;
  issueDate?: string;
  expirationDate?: string;
  status?: IpStatus;
  licensee?: string;
  royaltyRate?: number;
  annualRevenue?: number;
}

export interface OtherAssetMetadata {
  type: "Other";
  category?: string;
  customFields?: { key: string; value: string }[];
}

export type AssetMetadata =
  | VehicleMetadata | RealEstateMetadata | InvestmentMetadata | RetirementMetadata
  | BankAccountMetadata | InsuranceMetadata | BusinessMetadata | PersonalPropertyMetadata
  | CollectibleMetadata | CryptocurrencyMetadata | IntellectualPropertyMetadata | OtherAssetMetadata;

/* ------------------------------------------------------------------ */
/*  Protected values. The API never returns them, only a masked form.  */
/* ------------------------------------------------------------------ */

export type SensitiveName = "accountNumber" | "routingNumber" | "ein" | "vin";

export interface SensitiveValueDto {
  hasValue: boolean;
  masked?: string;
}

export type AssetSensitiveDto = Record<SensitiveName, SensitiveValueDto>;

export interface SensitiveFieldChange {
  op: "keep" | "replace" | "clear";
  value?: string;
}

/** A field that is left out keeps what is stored. */
export type AssetSensitiveChanges = Partial<Record<SensitiveName, SensitiveFieldChange>>;

/* ------------------------------------------------------------------ */
/*  Core DTOs                                                          */
/* ------------------------------------------------------------------ */

export interface AssetDto {
  id: string;
  name: string;
  type: AssetType;
  currentValue: number;
  purchasePrice?: number;
  purchaseDate?: string;
  description?: string;
  location?: string;
  sensitive?: AssetSensitiveDto;
  institutionName?: string;
  isDepreciable: boolean;
  isDisposed: boolean;
  hasBeneficiaries: boolean;
  createdAt: string;
  updatedAt?: string;
  metadata?: AssetMetadata;
  /** Opaque; sent back as `If-Match` with a change. */
  version: string;
}

export interface DisposeAssetRequest {
  disposalDate: string;
  disposalPrice?: number;
  disposalNotes?: string;
}

/** One page of the list; `nextCursor` is missing on the last one. */
export interface AssetPage {
  items: AssetDto[];
  nextCursor?: string;
}

/** Totals over the whole portfolio; money covers active assets only. */
export interface PortfolioSummary {
  totalValue: number;
  totalAssets: number;
  disposedAssets: number;
  byType: { type: AssetType; count: number; totalValue: number }[];
}

export interface BeneficiaryAssignmentDto {
  beneficiaryId: string;
  beneficiaryName: string;
  relationship: string;
  allocationPercent: number;
  type: string;
}

export interface AssetDetailDto extends AssetDto {
  depreciationMethod?: DepreciationMethod;
  salvageValue?: number;
  usefulLifeMonths?: number;
  inServiceDate?: string;
  accumulatedDepreciation?: number;
  bookValue?: number;
  monthlyDepreciation?: number;
  depreciationPercentComplete?: number;
  disposalDate?: string;
  disposalPrice?: number;
  disposalNotes?: string;
  marketValue?: number;
  lastValuationDate?: string;
  beneficiaries: BeneficiaryAssignmentDto[];
}

export interface CreateAssetRequest {
  name: string;
  type: AssetType;
  currentValue: number;
  purchasePrice?: number;
  purchaseDate?: string;
  description?: string;
  location?: string;
  sensitive?: AssetSensitiveChanges;
  institutionName?: string;
  depreciationMethod?: DepreciationMethod;
  salvageValue?: number;
  usefulLifeMonths?: number;
  inServiceDate?: string;
  marketValue?: number;
  lastValuationDate?: string;
  metadata?: AssetMetadata;
}

export type UpdateAssetRequest = CreateAssetRequest;

export interface ApiErrorResponse {
  code: string;
  message: string;
  details?: Record<string, string[]>;
}

export const ASSET_TYPE_LABELS: Record<AssetType, string> = {
  RealEstate: "Real Estate",
  Vehicle: "Vehicle",
  Investment: "Investment",
  Retirement: "Retirement",
  BankAccount: "Bank Account",
  Insurance: "Insurance",
  Business: "Business",
  PersonalProperty: "Personal Property",
  Collectible: "Collectible",
  Cryptocurrency: "Cryptocurrency",
  IntellectualProperty: "Intellectual Property",
  Other: "Other",
};

export const ASSET_TYPE_ICONS: Record<AssetType, LucideIcon> = {
  RealEstate: Home,
  Vehicle: Car,
  Investment: TrendingUp,
  Retirement: Landmark,
  BankAccount: Wallet,
  Insurance: Shield,
  Business: Briefcase,
  PersonalProperty: Package,
  Collectible: Gem,
  Cryptocurrency: Coins,
  IntellectualProperty: Lightbulb,
  Other: CircleDot,
};

export function formatCurrency(value: number): string {
  return new Intl.NumberFormat("en-US", {
    style: "currency",
    currency: "USD",
    maximumFractionDigits: 0,
  }).format(value);
}
