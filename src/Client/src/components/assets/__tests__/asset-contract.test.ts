/**
 * The form against JSON written by the API's serializer (AB#1304).
 * The files are rewritten by `ClientAssetFixtureTests` in the API tests.
 */
import { describe, expect, it } from "vitest";
import details from "@/test/fixtures/assets/details.json";
import enumNames from "@/test/fixtures/assets/enum-names.json";
import validationError from "@/test/fixtures/assets/validation-error.json";
import en from "@/locales/en/assets.json";
import { ApiError } from "@/types/api";
import type { AssetDetailDto, AssetType, UpdateAssetRequest } from "@/types/assets";
import { ASSET_TYPES } from "../asset-form-layout";
import { describeSaveError, fromAsset, removedDetailsType, toRequest } from "../asset-form-mapping";
import { createAssetFormSchema } from "../asset-form-schema";
import { TYPE_SPECIFIC_FIELDS } from "../type-specific-fields";

const fixtures = details as unknown as Record<AssetType, { response: AssetDetailDto; request: UpdateAssetRequest }>;
const stored = (type: AssetType) => structuredClone(fixtures[type].response);
const edit = (asset: AssetDetailDto) => fromAsset(asset, asset.type);
const metadataOf = (request: UpdateAssetRequest) => request.metadata as unknown as Record<string, unknown>;

describe("an unchanged save", () => {
  it.each(ASSET_TYPES)("sends a %s back as it was loaded, without protected values", type => {
    const asset = stored(type);
    const request = toRequest(edit(asset), asset);
    expect(request).toEqual(fixtures[type].request);
    expect(request).not.toHaveProperty("sensitive");
  });

  it.each(ASSET_TYPES)("passes the form's own checks for a stored %s", type => {
    const result = createAssetFormSchema(stored(type)).safeParse(edit(stored(type)));
    expect(result.success ? [] : result.error.issues).toEqual([]);
  });

  it.each(ASSET_TYPES)("never puts a masked %s number in a value", type => {
    const values = edit(stored(type));
    expect(JSON.stringify(values)).not.toContain("•");
    expect(Object.values(values.sensitive)).toEqual(Array(4).fill({ op: "keep", value: "" }));
  });

  it("keeps the entries the form does not show", () => {
    const asset = stored("Investment");
    const metadata = asset.metadata as unknown as { holdings: unknown[] };
    const second = { ticker: "TWO", holdingType: "Bonds", shares: 2 };
    metadata.holdings.push(second);
    const values = edit(asset);
    values.details.Investment.shares = "3";
    expect(metadataOf(toRequest(values, asset)).holdings).toEqual([
      expect.objectContaining({ ticker: "TEST", shares: 3, name: "Test Fund", currentPrice: 90.5 }),
      second,
    ]);
  });

  it("keeps stored details that hold nothing yet", () => {
    const asset = stored("Other");
    asset.metadata = { type: "Other" };
    expect(toRequest(edit(asset), asset).metadata).toEqual({ type: "Other" });
  });

  it("keeps a number with more places than the field shows", () => {
    const asset = stored("Vehicle");
    asset.currentValue = 0.123456789012;
    expect(toRequest(edit(asset), asset).currentValue).toBe(0.123456789012);
  });
});

describe("protected values", () => {
  it("replaces a number only when a new one is typed", () => {
    const asset = stored("Vehicle");
    const values = edit(asset);
    values.sensitive.vin = { op: "replace", value: " TESTTESTTEST11111 " };
    expect(toRequest(values, asset).sensitive).toEqual({ vin: { op: "replace", value: "TESTTESTTEST11111" } });
  });

  it("removes a number only when asked to", () => {
    const asset = stored("BankAccount");
    const values = edit(asset);
    values.sensitive.routingNumber = { op: "clear", value: "" };
    expect(toRequest(values, asset).sensitive).toEqual({ routingNumber: { op: "clear" } });
  });

  it("sends only replacements for a new asset", () => {
    const values = fromAsset(undefined, "Business");
    values.sensitive.ein = { op: "keep", value: "00-0000000" };
    values.sensitive.vin = { op: "keep", value: "TESTTESTTEST00000" };
    expect(toRequest(values).sensitive).toEqual({ ein: { op: "replace", value: "00-0000000" } });
  });

  it("removes a number the new type cannot hold, and says so first", () => {
    const asset = stored("Vehicle");
    asset.metadata = undefined;
    asset.depreciationMethod = undefined;
    const values = { ...edit(asset), type: "Other" as const };
    expect(removedDetailsType(values, asset)).toBe("Vehicle");
    expect(toRequest(values, asset).sensitive).toEqual({ vin: { op: "clear" } });
  });

  it("asks for the new number when replacing with nothing", () => {
    const asset = stored("Business");
    const values = edit(asset);
    values.sensitive.ein = { op: "replace", value: "" };
    const result = createAssetFormSchema(asset).safeParse(values);
    expect(result.success ? [] : result.error.issues.map(i => [i.path.join("."), i.message]))
      .toEqual([["sensitive.ein.value", "errors.sensitive.empty"]]);
  });

  it("requires a policy number for a new policy", () => {
    const result = createAssetFormSchema().safeParse(fromAsset(undefined, "Insurance"));
    expect(result.success ? [] : result.error.issues.map(i => i.path.join(".")))
      .toContain("sensitive.accountNumber.value");
  });
});

describe("enum names", () => {
  const names = enumNames as Record<string, string[]>;
  const selects = Object.values(TYPE_SPECIFIC_FIELDS).flat().filter(field => field.type === "select");
  const labels = en.options as Record<string, Record<string, string>>;

  it("lists the asset types the API has", () => {
    expect(ASSET_TYPES).toEqual(names.AssetType);
  });

  it.each(selects.map(field => [field.options![0].labelKey.split(".")[1], field] as const))(
    "offers %s with the API's names and a label for each", (enumName, field) => {
      expect(field.options!.map(option => option.value)).toEqual(names[enumName]);
      for (const name of names[enumName]) expect(labels[enumName]?.[name]).toBeTruthy();
    });
});

describe("conditional details", () => {
  const paths = (values: ReturnType<typeof fromAsset>) => {
    const result = createAssetFormSchema().safeParse(values);
    return result.success ? [] : result.error.issues.map(i => i.path.join("."));
  };
  const filled = (type: AssetType) => ({ ...fromAsset(undefined, type), name: "Sample", currentValue: "1" });

  it("asks for grant details for restricted stock only", () => {
    const values = filled("Investment");
    values.details.Investment.accountType = "Individual";
    expect(paths(values)).toEqual([]);
    values.details.Investment.accountType = "Rsu";
    expect(paths(values)).toEqual(["details.Investment.grantDate", "details.Investment.totalSharesGranted"]);
  });

  it("asks for a whole holding once any of it is given", () => {
    const values = filled("Investment");
    values.details.Investment.accountType = "Individual";
    values.details.Investment.investmentType = "Etf";
    expect(paths(values)).toEqual(["details.Investment.ticker", "details.Investment.shares"]);
  });

  it("asks for both parts of an employer match", () => {
    const values = filled("Retirement");
    values.details.Retirement.accountType = "401k";
    values.details.Retirement.employerMatch = "50";
    expect(paths(values)).toEqual(["details.Retirement.employerMatchOnFirst"]);
  });
});

describe("save errors", () => {
  const rejected = new ApiError("VALIDATION_FAILED", validationError.message, 400, validationError.details);

  it("puts each API field error on its field", () => {
    const values = edit(stored("Vehicle"));
    expect(describeSaveError(rejected, values)).toEqual({
      fields: [
        ["name", "Asset name is required"],
        ["currentValue", "Current value must be greater than or equal to zero"],
        ["details.Vehicle.make", "Make is required"],
        ["details.Vehicle.year", "Year must be between 1000 and 9999"],
        ["sensitive.vin.value", "VIN must have 17 letters and digits, without I, O and Q"],
      ].map(([path, text]) => ({ path, message: `errors.server|${text}` })),
    });
  });

  it("finds entries inside lists", () => {
    const error = new ApiError("VALIDATION_FAILED", "x", 400, { "Metadata.Holdings[0].Ticker": ["Ticker is required"] });
    expect(describeSaveError(error, edit(stored("Investment"))).fields.map(f => f.path))
      .toEqual(["details.Investment.ticker"]);
  });

  it("reports an error it cannot place", () => {
    const error = new ApiError("VALIDATION_FAILED", "x", 400, { "Metadata.Holdings[1].Ticker": ["Ticker is required"] });
    expect(describeSaveError(error, edit(stored("Investment"))))
      .toEqual({ fields: [], failure: "errors.save.invalid|Ticker is required" });
  });

  it.each([
    [new ApiError("NETWORK_ERROR", "x", 0), "errors.save.offline"],
    [new ApiError("AUTH_REQUIRED", "x", 401), "errors.save.signedOut"],
    [new ApiError("AUTH_FORBIDDEN", "x", 403), "errors.save.forbidden"],
    [new ApiError("ASSET_NOT_FOUND", "x", 404), "errors.save.notFound"],
    [new ApiError("BOOM", "x", 500), "errors.save.server"],
    [new Error("boom"), "errors.save.server"],
  ])("describes %s", (error, failure) => {
    expect(describeSaveError(error, edit(stored("Other")))).toEqual({ fields: [], failure });
  });
});
