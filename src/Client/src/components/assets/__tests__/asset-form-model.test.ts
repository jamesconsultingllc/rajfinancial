import { describe, expect, it } from "vitest";
import { ApiError } from "@/types/api";
import type { AssetDetailDto, AssetType } from "@/types/assets";
import { TYPE_SPECIFIC_FIELDS } from "../type-specific-fields";
import { ASSET_TYPES, detailGroup, fieldsFor, isFieldShown, TYPE_LAYOUT } from "../asset-form-layout";
import { assetFormSchema, createAssetFormSchema, type AssetFormValues } from "../asset-form-schema";
import { describeSaveError, fromAsset, removedDetailsType, toRequest } from "../asset-form-mapping";

function sample(type: AssetType): AssetFormValues {
  const values = fromAsset(undefined, type);
  Object.assign(values, {
    name: "Maple Street duplex", currentValue: "412,500.00", description: "Two units",
    purchasePrice: "365,000.00", purchaseDate: "04/12/2021", marketValue: "420,000.50",
    lastValuationDate: "01/02/2026",
  });
  for (const field of TYPE_SPECIFIC_FIELDS[type] ?? []) {
    values.details[detailGroup(type)][field.name] =
      field.type === "select" ? field.options![0].value
      : field.type === "date" ? "05/01/2021"
      : field.type === "number" ? (field.money ? "1,200.00" : "3")
      : "text";
  }
  if (TYPE_LAYOUT[type]?.some(([name]) => name === "institutionName")) {
    values.institutionName = "Harbor Community Bank";
    values.accountNumber = "0001";
  }
  return values;
}

const asAsset = (values: AssetFormValues, extra: Partial<AssetDetailDto> = {}) => ({
  id: "1", isDepreciable: false, isDisposed: false, hasBeneficiaries: false,
  createdAt: "2024-01-01T00:00:00Z", beneficiaries: [], ...toRequest(values), ...extra,
}) as AssetDetailDto;

const errorsOf = (values: AssetFormValues) => {
  const result = assetFormSchema.safeParse(values);
  return result.success ? {} : Object.fromEntries(result.error.issues.map(i => [i.path.join("."), i.message]));
};

describe("asset form layout", () => {
  it.each(ASSET_TYPES)("places every %s field exactly once", type => {
    const placed = (TYPE_LAYOUT[type] ?? []).map(([name]) => name)
      .filter(name => name !== "institutionName" && name !== "accountNumber");
    expect([...placed].sort()).toEqual((TYPE_SPECIFIC_FIELDS[type] ?? []).map(f => f.name).sort());
    expect(new Set(placed).size).toBe(placed.length);
  });

  it("shows the maturity date for a CD or when it already has a value", () => {
    const values = fromAsset(undefined, "BankAccount");
    expect(isFieldShown("BankAccount", "maturityDate", values)).toBe(false);
    values.details.BankAccount.accountType = "CD";
    expect(isFieldShown("BankAccount", "maturityDate", values)).toBe(true);
    values.details.BankAccount.accountType = "Savings";
    values.details.BankAccount.maturityDate = "05/01/2027";
    expect(isFieldShown("BankAccount", "maturityDate", values)).toBe(true);
  });

  it("gives every field a label key", () => {
    for (const type of ASSET_TYPES) for (const field of fieldsFor(type)) expect(field.labelKey).toBe(`fields.${field.name}`);
  });
});

describe("asset form mapping", () => {
  it.each(ASSET_TYPES)("sends a %s to a request and reads it back unchanged", type => {
    const values = sample(type);
    expect(fromAsset(asAsset(values), type)).toEqual(values);
  });

  it("sends numbers as numbers and details as metadata", () => {
    const values = sample("RealEstate");
    values.details.RealEstate.zip = "02134";
    const request = toRequest(values);
    expect(request.currentValue).toBe(412500);
    expect(request.metadata).toMatchObject({ zipCode: "02134", squareFeet: 3, lotSize: "3" });
    expect(request).not.toHaveProperty("zip");
  });

  it("uses the type definition names for details", () => {
    expect(Object.keys(toRequest(sample("BankAccount")).metadata!)).toContain("bankAccountType");
    expect(Object.keys(toRequest(sample("Retirement")).metadata!)).toEqual(
      expect.arrayContaining(["accountType", "vestingPercent", "projectedAnnualContribution"]));
    expect(Object.keys(toRequest(sample("Investment")).metadata!)).toContain("brokerageName");
    expect(Object.keys(toRequest(sample("Cryptocurrency")).metadata!)).toContain("exchange");
  });

  it("sends only the chosen type's details", () => {
    const values = sample("Vehicle");
    values.details.RealEstate.address = "1420 Maple Street";
    expect(toRequest(values).metadata).not.toHaveProperty("address");
    values.type = "Other";
    expect(toRequest(values).metadata).toBeUndefined();
  });

  it("keeps location, other stored details and depreciation through an edit", () => {
    const stored = asAsset(sample("RealEstate"), {
      location: "Austin, TX", depreciationMethod: "StraightLine", usefulLifeMonths: 330,
      salvageValue: 95000, inServiceDate: "2021-05-01T00:00:00Z", purchaseDate: "2021-04-12T13:30:00Z",
    });
    (stored.metadata as unknown as Record<string, unknown>).county = "Travis";
    const request = toRequest(fromAsset(stored, stored.type), stored);
    expect(request).toMatchObject({
      location: "Austin, TX", depreciationMethod: "StraightLine", usefulLifeMonths: 330,
      salvageValue: 95000, marketValue: 420000.5, purchaseDate: "2021-04-12T13:30:00Z",
    });
    expect(request.metadata).toHaveProperty("county", "Travis");
  });

  it("clears a field that was emptied", () => {
    const stored = asAsset(sample("RealEstate"));
    const values = fromAsset(stored, stored.type);
    values.marketValue = "";
    values.details.RealEstate.bedrooms = "";
    const request = toRequest(values, stored);
    expect({ ...stored, ...request }.marketValue).toBeUndefined();
    expect(request.metadata).not.toHaveProperty("bedrooms");
  });

  it("reports which details a type change would remove", () => {
    const stored = asAsset(sample("Vehicle"));
    const values = fromAsset(stored, stored.type);
    expect(removedDetailsType(values, stored)).toBeUndefined();
    values.type = "RealEstate";
    expect(removedDetailsType(values, stored)).toBe("Vehicle");
    const bare = asAsset(sample("Other"));
    expect(removedDetailsType({ ...fromAsset(bare, "Other"), type: "Vehicle" }, bare)).toBeUndefined();
  });

  it.each([
    [new ApiError("NETWORK", "x", 0), { messageKey: "errors.save.offline" }],
    [new ApiError("AUTH_FORBIDDEN", "x", 403), { messageKey: "errors.save.forbidden" }],
    [new ApiError("ASSET_NAME_MAX_LENGTH", "x", 400), { field: "name", messageKey: "errors.maxLength.name|200" }],
    [new ApiError("BOOM", "x", 500), { messageKey: "errors.save.server" }],
    [new Error("ASSET_NOT_FOUND"), { messageKey: "errors.save.server" }],
  ])("describes %s", (error, expected) => {
    expect(describeSaveError(error)).toEqual(expected);
  });
});

describe("asset form schema", () => {
  it.each(ASSET_TYPES)("accepts a filled %s", type => {
    expect(errorsOf(sample(type))).toEqual({});
  });

  it("accepts a name of 200 characters and rejects 201", () => {
    expect(errorsOf({ ...sample("Other"), name: "a".repeat(200) })).toEqual({});
    expect(errorsOf({ ...sample("Other"), name: "a".repeat(201) })).toEqual({ name: "errors.maxLength.name|200" });
  });

  it("requires a name and a current value of 0 or more", () => {
    expect(errorsOf({ ...sample("Other"), name: "  ", currentValue: "-5" }))
      .toEqual({ name: "errors.required.name", currentValue: "errors.currentValue" });
    expect(errorsOf({ ...sample("Other"), currentValue: "0" })).toEqual({});
  });

  it.each(["abc", "1,5", "-1", "1e400", "Infinity"])("rejects %s as an amount", text => {
    expect(errorsOf({ ...sample("Other"), marketValue: text })).toEqual({ marketValue: "errors.number" });
  });

  it.each(["13/01/2024", "02/30/2024", "tomorrow", "1/2/24"])("rejects %s as a date", text => {
    expect(errorsOf({ ...sample("Other"), purchaseDate: text })).toEqual({ purchaseDate: "errors.date" });
  });

  const withDetail = (type: AssetType, name: string, text: string) => {
    const values = sample(type);
    values.details[detailGroup(type)][name] = text;
    return errorsOf(values)[`details.${detailGroup(type)}.${name}`];
  };

  it("keeps a business stake above 0 and up to 100", () => {
    for (const text of ["0", "100.01", "125"]) {
      expect(withDetail("Business", "ownershipPercent", text)).toBe("errors.ownershipRange");
    }
    for (const text of ["0.01", "100"]) expect(withDetail("Business", "ownershipPercent", text)).toBeUndefined();
  });

  it("keeps vesting between 0 and 100", () => {
    expect(withDetail("Retirement", "vestedPercent", "101")).toBe("errors.vestedRange");
    for (const text of ["0", "100"]) expect(withDetail("Retirement", "vestedPercent", text)).toBeUndefined();
  });

  it.each([
    ["Business", "ownershipPercent"], ["Retirement", "vestedPercent"], ["BankAccount", "interestRate"],
  ] as const)("refuses a comma in %s %s, which could mean a decimal point", (type, name) => {
    expect(withDetail(type, name, "1,234")).toBe("errors.percentComma");
    expect(withDetail(type, name, "12,5")).toBe("errors.percentComma");
  });

  it("requires a useful life only when a depreciation method is chosen", () => {
    const values = sample("Vehicle");
    values.salvageValue = "-1";
    expect(errorsOf(values)).toEqual({});
    values.depreciationMethod = "StraightLine";
    values.salvageValue = "";
    expect(errorsOf(values)).toEqual({ usefulLifeMonths: "errors.usefulLife" });
    expect(errorsOf({ ...values, usefulLifeMonths: "0" })).toEqual({ usefulLifeMonths: "errors.usefulLifeInvalid" });
    expect(errorsOf({ ...values, usefulLifeMonths: "1.5" })).toEqual({ usefulLifeMonths: "errors.usefulLifeInvalid" });
  });

  it("checks only the chosen type's details", () => {
    const values = sample("Other");
    values.details.RealEstate.sqFeet = "abc";
    expect(errorsOf(values)).toEqual({});
    values.type = "RealEstate";
    expect(errorsOf(values)).toMatchObject({
      "details.RealEstate.zip": "errors.required.zip",
      "details.RealEstate.propertyType": "errors.required.propertyType",
      "details.RealEstate.sqFeet": "errors.number",
    });
  });

  it("limits the description, account number and institution like the API", () => {
    const values = sample("BankAccount");
    values.description = "a".repeat(2001);
    values.accountNumber = "1".repeat(101);
    values.institutionName = "a".repeat(201);
    expect(errorsOf(values)).toEqual({
      description: "errors.maxLength.description|2000",
      accountNumber: "errors.maxLength.accountNumber|100",
      institutionName: "errors.maxLength.institutionName|200",
    });
  });
});

describe("editing an asset without details", () => {
  it("leaves required details optional only for those never stored", () => {
    const values = fromAsset(undefined, "Vehicle");
    Object.assign(values, { name: "Truck", currentValue: "1" });
    const schema = createAssetFormSchema({ type: "Vehicle", metadata: { make: "Ford" } } as never);
    const result = schema.safeParse(values);
    expect(result.success ? [] : result.error.issues.map(i => i.path.join("."))).toEqual(["details.Vehicle.make"]);
  });
});
