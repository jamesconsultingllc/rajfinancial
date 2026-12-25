import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe, toHaveNoViolations } from "jest-axe";
import { QueryClientProvider } from "@tanstack/react-query";
import { HelmetProvider } from "react-helmet-async";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { createQueryClient } from "@/lib/query-client";
import { TooltipProvider } from "@/components/ui/tooltip";
import { ApiError } from "@/types/api";
import { createAsset, deleteAsset, getAsset, updateAsset } from "@/services/asset-service";
import AssetEditor from "../AssetEditor";

expect.extend(toHaveNoViolations);

const silentSignIn = vi.hoisted(() => vi.fn());
// Kept and tested for when assignments are stored (AB#1309, AB#1310).
vi.mock("@/components/assets/features", () => ({ BENEFICIARIES_AVAILABLE: true }));
vi.mock("@/auth/silent-sign-in", () => ({ trySilentSignIn: silentSignIn }));
vi.mock("@/components/dashboard/DashboardLayout", () => ({
  DashboardLayout: ({ children }: { children: React.ReactNode }) => <main>{children}</main>,
}));
const toastSuccess = vi.hoisted(() => vi.fn());
const toastError = vi.hoisted(() => vi.fn());
vi.mock("sonner", () => ({ toast: { success: toastSuccess, error: toastError } }));
vi.mock("@/services/asset-service", async (original) => {
  const actual = await original<typeof import("@/services/asset-service")>();
  const { useMutation, useQuery } = await import("@tanstack/react-query");
  return {
    ...actual,
    createAsset: vi.fn(),
    updateAsset: vi.fn(),
    deleteAsset: vi.fn(),
    getAsset: vi.fn(),
    forgetFailedLists: vi.fn(),
    useDeleteAsset: () => useMutation({ mutationFn: ({ id, version }: { id: string; version: string }) => deleteAsset(id, { version }), throwOnError: false }),
    useCreateAsset: () => useMutation({ mutationFn: (data: never) => createAsset(data), throwOnError: false }),
    useUpdateAsset: () => useMutation({
      mutationFn: ({ id, data, version }: { id: string; data: never; version: string }) => updateAsset(id, data, { version }),
      throwOnError: false,
    }),
    useAsset: (id: string) => useQuery({ queryKey: ["assets", id], queryFn: () => getAsset(id), retry: false }),
  };
});

const savings = {
  id: "a1", version: "0000000000000001", name: "Emergency savings", type: "BankAccount", currentValue: 18240.55,
  marketValue: 18300, institutionName: "Harbor Community Bank", sensitive: { accountNumber: { hasValue: true, masked: "••••0000" } },
  location: "Springfield", metadata: { type: "BankAccount", bankAccountType: "Hysa", apy: 4.1 },
  isDepreciable: false, isDisposed: false, hasBeneficiaries: false,
  createdAt: "2024-01-01T00:00:00Z", beneficiaries: [],
} as never;

function renderAt(path: string, state?: unknown) {
  const router = createMemoryRouter(
    [
      { path: "/assets", element: <h1>Assets list</h1> },
      { path: "/assets/new", element: <AssetEditor key="new" /> },
      { path: "/assets/:id/edit", element: <AssetEditor key="edit" /> },
      { path: "/elsewhere", element: <h1>Elsewhere</h1> },
    ],
    { initialEntries: ["/assets", { pathname: path.split("?")[0], search: path.split("?")[1] ?? "", state }], initialIndex: 1 },
  );
  const client = createQueryClient({ retry: false });
  const view = render(
    <HelmetProvider>
      <QueryClientProvider client={client}>
        <TooltipProvider>
          <RouterProvider router={router} />
        </TooltipProvider>
      </QueryClientProvider>
    </HelmetProvider>,
  );
  return { router, client, ...view };
}

const textbox = (name: RegExp | string) => screen.getByRole("textbox", { name });
const submit = (name = "Add asset") => screen.getByRole("button", { name });

async function fillRequired(user: ReturnType<typeof userEvent.setup>) {
  await user.type(textbox(/^Name/), "Emergency fund");
  await user.type(textbox(/^Current value/), "1,200.50");
}

beforeEach(() => {
  vi.mocked(createAsset).mockReset().mockResolvedValue({ id: "new-1", name: "Emergency fund" } as never);
  vi.mocked(updateAsset).mockReset().mockResolvedValue({ id: "a1" } as never);
  vi.mocked(deleteAsset).mockReset().mockResolvedValue(undefined);
  vi.mocked(getAsset).mockReset().mockResolvedValue(savings);
  toastSuccess.mockReset();
  toastError.mockReset();
  silentSignIn.mockReset();
  window.HTMLElement.prototype.scrollIntoView = vi.fn();
  window.HTMLElement.prototype.hasPointerCapture = vi.fn().mockReturnValue(false);
});

afterEach(() => vi.restoreAllMocks());

describe("choosing a type", () => {
  it.each(["/assets/new", "/assets/new?type=Spaceship"])("lists the twelve types at %s", path => {
    renderAt(path);
    expect(screen.getByRole("heading", { level: 1, name: "Add an asset" })).toHaveFocus();
    const list = screen.getByRole("list", { name: "What do you want to add?" });
    expect(within(list).getAllByRole("link")).toHaveLength(12);
    expect(within(list).getByRole("link", { name: "Real estate" })).toHaveAttribute("href", "/assets/new?type=RealEstate");
    expect(screen.getByRole("navigation", { name: "Breadcrumb" })).toContainElement(screen.getByRole("link", { name: "Assets" }));
  });

  it("opens the form for the chosen type with focus on its heading", async () => {
    renderAt("/assets/new");
    await userEvent.setup().click(screen.getByRole("link", { name: "Vehicle" }));
    expect(await screen.findByRole("heading", { level: 1, name: "Add vehicle" })).toHaveFocus();
    expect(textbox(/^VIN/)).toBeInTheDocument();
  });
});

describe("the add form", () => {
  it("shows its sections and required fields", () => {
    renderAt("/assets/new?type=RealEstate");
    for (const name of ["Basics", "Property", "Purchase and valuation", "Depreciation", "Notes", "Beneficiaries"]) {
      expect(screen.getByRole("region", { name })).toBeInTheDocument();
    }
    expect(textbox(/^Name/)).toHaveAttribute("aria-required", "true");
    expect(screen.getByText("You can assign beneficiaries after you add this asset.")).toBeInTheDocument();
    expect(screen.queryByRole("textbox", { name: /^Useful life/ })).not.toBeInTheDocument();
  });

  it("keeps purchase fields closed for a bank account until opened", async () => {
    renderAt("/assets/new?type=BankAccount");
    const toggle = screen.getByRole("button", { name: "Purchase and valuation" });
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByRole("textbox", { name: /^Purchase price/ })).not.toBeInTheDocument();
    await userEvent.setup().click(toggle);
    expect(toggle).toHaveAttribute("aria-expanded", "true");
    expect(textbox(/^Purchase price/)).toBeInTheDocument();
  });

  it("opens help on click and names it after the field", async () => {
    renderAt("/assets/new?type=RealEstate");
    await userEvent.setup().click(screen.getByRole("button", { name: "About lot size" }));
    expect(screen.getByRole("dialog", { name: "About lot size" })).toHaveTextContent("Total land area");
  });

  it("adds the asset, returns to the list and offers beneficiaries", async () => {
    const { router } = renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    expect(screen.getByRole("status")).toHaveTextContent("Unsaved changes");
    await user.click(submit());

    expect(await screen.findByRole("heading", { name: "Assets list" })).toBeInTheDocument();
    expect(createAsset).toHaveBeenCalledWith(expect.objectContaining({
      type: "Other", name: "Emergency fund", currentValue: 1200.5,
    }));
    expect(router.state.location.state).toEqual({ focusAssetId: "new-1" });
    expect(toastSuccess).toHaveBeenCalledWith("Asset added", expect.objectContaining({
      action: expect.objectContaining({ label: "Assign beneficiaries" }),
    }));
    await act(async () => toastSuccess.mock.calls[0][1].action.onClick());
    expect(router.state.location.state).toEqual({ focusAssetId: "new-1", assignAssetId: "new-1" });
  });

  it("lists the errors, links to each field and marks the title", async () => {
    renderAt("/assets/new?type=RealEstate");
    const user = userEvent.setup();
    await user.click(submit());

    const summary = await screen.findByRole("group", { name: "Fix 7 fields to save this asset" });
    await waitFor(() => expect(summary).toHaveFocus());
    expect(within(summary).getAllByRole("link").map(link => link.textContent)).toEqual([
      "Enter a name for this asset.", "Enter a current value of 0 or more.", "Choose a property type.",
      "Enter the address.", "Enter the city.", "Enter the state.", "Enter the ZIP code.",
    ]);
    expect(textbox(/^ZIP code/)).toHaveAttribute("aria-invalid", "true");
    expect(textbox(/^ZIP code/)).toHaveAccessibleDescription("Enter the ZIP code.");
    await waitFor(() => expect(document.title).toBe("Error: Add real estate | RAJ Financial"));
    await user.click(within(summary).getByRole("link", { name: "Enter the ZIP code." }));
    expect(textbox(/^ZIP code/)).toHaveFocus();
    expect(createAsset).not.toHaveBeenCalled();
  });

  it("opens a closed section when a field in it has an error", async () => {
    renderAt("/assets/new?type=BankAccount");
    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: "Purchase and valuation" }));
    await user.type(textbox(/^Purchase date/), "02/30/2024");
    await user.click(screen.getByRole("button", { name: "Purchase and valuation" }));
    await user.click(submit());
    expect(await screen.findByRole("link", { name: "Enter a date as MM/DD/YYYY." })).toBeInTheDocument();
    expect(textbox(/^Purchase date/)).toHaveValue("02/30/2024");
  });

  it.each([
    [new ApiError("NETWORK", "x", 0), "The connection was lost, and the asset may have been saved. Check your assets before adding it again."],
    [new ApiError("AUTH_FORBIDDEN", "x", 403), "The asset was not saved. You don't have permission to change it."],
  ])("keeps the values when saving fails with %s", async (error, message) => {
    vi.mocked(createAsset).mockRejectedValue(error);
    renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    expect(await screen.findByText(message)).toBeInTheDocument();
    expect(textbox(/^Name/)).toHaveValue("Emergency fund");
  });

  it("shows a server field error on the field", async () => {
    vi.mocked(createAsset).mockRejectedValue(
      new ApiError("VALIDATION_FAILED", "x", 400, { Name: ["Name must not exceed 200 characters"] }));
    renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    await waitFor(() => expect(textbox(/^Name/)).toHaveAttribute("aria-invalid", "true"));
    expect(textbox(/^Name/)).toHaveAccessibleDescription("Name must not exceed 200 characters");
  });

  it("lists a server error that belongs to no field on the page", async () => {
    vi.mocked(createAsset).mockRejectedValue(
      new ApiError("VALIDATION_FAILED", "x", 400, { "Metadata.Country": ["Country is required"] }));
    renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    expect(await screen.findByText("The asset was not saved. Country is required")).toBeInTheDocument();
    expect(textbox(/^Name/)).toHaveValue("Emergency fund");
  });

  it("signs in silently and saves once more after a 401", async () => {
    vi.mocked(createAsset).mockRejectedValueOnce(new ApiError("AUTH_REQUIRED", "x", 401));
    silentSignIn.mockResolvedValue(true);
    renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    expect(await screen.findByRole("heading", { name: "Assets list" })).toBeInTheDocument();
    expect(createAsset).toHaveBeenCalledTimes(2);
  });

  it("says to sign in again when the silent sign-in fails", async () => {
    vi.mocked(createAsset).mockRejectedValue(new ApiError("AUTH_REQUIRED", "x", 401));
    silentSignIn.mockResolvedValue(false);
    renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    expect(await screen.findByText("The asset was not saved. Sign in again, then save.")).toBeInTheDocument();
    expect(createAsset).toHaveBeenCalledTimes(1);
  });

  it.each([
    new ApiError("RATE_LIMIT_STORE_UNAVAILABLE", "x", 503), new ApiError("SERVER", "x", 500), new Error("unreadable"),
    new ApiError("NETWORK", "x", 0),
  ])("does not say the asset was not added when the outcome is unknown: %s", async error => {
    vi.mocked(createAsset).mockRejectedValue(error);
    renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    const summary = await screen.findByRole("group", { name: "The asset may have been saved" });
    expect(summary).toHaveTextContent("Check your assets before adding it again.");
    expect(summary).not.toHaveTextContent("not saved");
  });

  it.each([
    ["has left", true],
    ["is still asking to leave", false],
  ])("goes where the person chose when a save ends and they %s", async (_case, leave) => {
    let finish: (saved: unknown) => void = () => {};
    vi.mocked(createAsset).mockReturnValue(new Promise(resolve => { finish = resolve as never; }));
    const { router } = renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    await act(() => router.navigate("/elsewhere"));
    if (leave) await user.click(await screen.findByRole("button", { name: "Leave without saving" }));

    await act(async () => finish({ id: "new-1" }));

    expect(await screen.findByRole("heading", { name: "Elsewhere" })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe("/elsewhere");
    expect(toastSuccess).toHaveBeenCalledWith("Asset added", expect.anything());
  });

  it("shows the person who keeps editing the failure that arrived while they were asked", async () => {
    let fail: (error: unknown) => void = () => {};
    vi.mocked(createAsset).mockReturnValue(new Promise((_, reject) => { fail = reject; }));
    const { router } = renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    await act(() => router.navigate("/elsewhere"));
    await screen.findByRole("alertdialog");

    await act(async () => fail(new ApiError("SERVER", "x", 503)));
    await user.click(screen.getByRole("button", { name: "Keep editing" }));

    const summary = screen.getByRole("group", { name: "The asset may have been saved" });
    await waitFor(() => expect(summary).toHaveFocus());
    await act(() => new Promise(resolve => setTimeout(resolve, 20)));
    expect(summary).toHaveFocus();
  });

  it("says so when a save fails after the person has left", async () => {
    let fail: (error: unknown) => void = () => {};
    vi.mocked(createAsset).mockReturnValue(new Promise((_, reject) => { fail = reject; }));
    const { router } = renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    await act(() => router.navigate("/elsewhere"));
    await user.click(await screen.findByRole("button", { name: "Leave without saving" }));

    await act(async () => fail(new ApiError("SERVER", "x", 503)));

    expect(toastError).toHaveBeenCalledWith(expect.stringContaining("may have been saved"));
    expect(router.state.location.pathname).toBe("/elsewhere");
  });

  it("can clear an optional choice, so that only the account is saved", async () => {
    renderAt("/assets/new?type=Investment");
    const user = userEvent.setup();
    await fillRequired(user);
    const choose = async (field: RegExp, option: string) => {
      await user.click(screen.getByRole("combobox", { name: field }));
      await user.click(screen.getByRole("option", { name: option }));
    };
    await choose(/^Account type/, "Individual");
    await choose(/^Investment type/, "Stocks");
    await choose(/^Investment type/, "Not specified");
    expect(screen.getByRole("combobox", { name: /^Investment type/ })).toHaveTextContent("Select");

    await user.click(submit());

    expect(await screen.findByRole("heading", { name: "Assets list" })).toBeInTheDocument();
    expect(vi.mocked(createAsset).mock.calls[0][0].metadata).not.toHaveProperty("holdings");
  });

  it("offers no empty choice for a required list", async () => {
    renderAt("/assets/new?type=Investment");
    const user = userEvent.setup();
    await user.click(screen.getByRole("combobox", { name: /^Account type/ }));
    await user.click(screen.getByRole("option", { name: "Individual" }));
    await user.click(screen.getByRole("combobox", { name: /^Account type/ }));
    expect(screen.queryByRole("option", { name: "Not specified" })).not.toBeInTheDocument();
  });

  it("ignores a second press while saving", async () => {
    vi.mocked(createAsset).mockReturnValue(new Promise(() => {}));
    renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await fillRequired(user);
    await user.click(submit());
    const saving = await screen.findByRole("button", { name: "Saving..." });
    expect(saving).toHaveAttribute("aria-disabled", "true");
    await user.click(saving);
    expect(createAsset).toHaveBeenCalledTimes(1);
  });

  it("does not take edits while a save is pending, and keeps focus", async () => {
    let fail: (error: unknown) => void = () => {};
    vi.mocked(createAsset).mockReturnValue(new Promise((_, reject) => { fail = reject; }));
    renderAt("/assets/new?type=Vehicle");
    const user = userEvent.setup();
    await user.type(textbox(/^Name/), "Truck");
    await user.type(textbox(/^Current value/), "50");
    await user.type(textbox(/^Make/), "Ford");
    await user.type(textbox(/^Model/), "F-150");
    await user.type(textbox(/^Year/), "2020{Enter}");
    await screen.findByRole("button", { name: "Saving..." });
    expect(textbox(/^Year/)).toHaveFocus();

    await user.type(textbox(/^Name/), " two");
    await user.type(textbox(/^Description/), "late");
    expect(textbox(/^Name/)).toHaveValue("Truck");
    expect(textbox(/^Name/)).toHaveAttribute("readonly");
    expect(textbox(/^Description/)).toHaveValue("");

    const type = screen.getByRole("combobox", { name: /Asset type/ });
    await user.click(type);
    expect(screen.queryByRole("option")).not.toBeInTheDocument();
    act(() => type.focus());
    await user.keyboard("{ArrowDown}o");
    expect(screen.queryByRole("option")).not.toBeInTheDocument();
    expect(type).toHaveTextContent("Vehicle");
    expect(type).toHaveAttribute("aria-disabled", "true");

    const calendar = screen.getByRole("button", { name: "Choose purchase date" });
    await user.click(calendar);
    expect(screen.queryByRole("grid")).not.toBeInTheDocument();
    expect(calendar).toHaveAttribute("aria-disabled", "true");

    await act(async () => fail(new Error("boom")));
    await waitFor(() => expect(textbox(/^Name/)).not.toHaveAttribute("readonly"));
  });

  it("keeps shared values and each type's details when the type changes", async () => {
    const { router } = renderAt("/assets/new?type=Vehicle");
    const user = userEvent.setup();
    await user.type(textbox(/^Name/), "Truck");
    await user.type(textbox(/^Make/), "Ford");
    const chooseType = async (name: string) => {
      await user.click(screen.getByRole("combobox", { name: /Asset type/ }));
      await user.click(screen.getByRole("option", { name }));
    };

    await chooseType("Other");
    expect(screen.getByRole("heading", { level: 1, name: "Add an asset" })).toBeInTheDocument();
    expect(router.state.location.search).toBe("?type=Other");
    expect(router.state.historyAction).toBe("REPLACE");
    expect(screen.queryByRole("textbox", { name: /^Make/ })).not.toBeInTheDocument();

    await chooseType("Vehicle");
    expect(textbox(/^Name/)).toHaveValue("Truck");
    expect(textbox(/^Make/)).toHaveValue("Ford");
    expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument();
  });
});

describe("editing", () => {
  const open = async (state?: unknown) => {
    const view = renderAt("/assets/a1/edit", state);
    await screen.findByRole("textbox", { name: /^Name/ });
    return view;
  };

  it("announces loading, then fills the form with the heading focused", async () => {
    renderAt("/assets/a1/edit");
    expect(screen.getByRole("status")).toHaveTextContent("Loading asset");
    const heading = await screen.findByRole("heading", { level: 1, name: "Edit Emergency savings" });
    await waitFor(() => expect(heading).toHaveFocus());
    expect(textbox(/^Current value/)).toHaveValue("18,240.55");
    expect(textbox(/^Market value/)).toHaveValue("18,300.00");
    expect(screen.getByRole("button", { name: "Purchase and valuation" })).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByText("No beneficiaries assigned")).toBeInTheDocument();
    expect(screen.getByText("Changes to beneficiaries are saved right away.")).toBeInTheDocument();
    expect(document.title).toBeDefined();
  });

  it("focuses the value field when asked to update the value", async () => {
    await open({ focusField: "currentValue" });
    await waitFor(() => expect(textbox(/^Current value/)).toHaveFocus());
  });

  it("saves changes and keeps what has no field", async () => {
    const { router } = await open();
    const user = userEvent.setup();
    await user.clear(textbox(/^Current value/));
    await user.type(textbox(/^Current value/), "19000");
    await user.click(submit("Save changes"));
    expect(await screen.findByRole("heading", { name: "Assets list" })).toBeInTheDocument();
    expect(updateAsset).toHaveBeenCalledWith("a1", expect.objectContaining({
      currentValue: 19000, marketValue: 18300, location: "Springfield",
      metadata: { type: "BankAccount", bankAccountType: "Hysa", apy: 4.1 },
    }), { version: "0000000000000001" });
    expect(vi.mocked(updateAsset).mock.calls[0][1]).not.toHaveProperty("sensitive");
    expect(router.state.location.state).toEqual({ focusAssetId: "a1" });
    expect(toastSuccess).toHaveBeenCalledWith("Changes saved", undefined);
  });

  describe("a stored number", () => {
    const account = () => screen.getByRole("group", { name: "Account number" });
    const replace = () => within(account()).getByRole("button", { name: "Replace" });
    const input = () => textbox(/^Account number/);
    const sent = () => vi.mocked(updateAsset).mock.calls[0][1] as { sensitive?: unknown };

    it("is shown masked, as text", async () => {
      await open();
      expect(account()).toHaveTextContent("Ending in 0000");
      expect(replace()).toHaveAccessibleDescription("Account number");
      expect(screen.queryByRole("textbox", { name: /^Account number/ })).not.toBeInTheDocument();
      expect(screen.queryByDisplayValue(/0000|•/)).not.toBeInTheDocument();
    });

    it("is replaced by what is typed, or kept after all", async () => {
      await open();
      const user = userEvent.setup();
      await user.click(replace());
      expect(input()).toHaveFocus();
      expect(input()).toHaveValue("");
      await user.click(screen.getByRole("button", { name: "Keep saved number" }));
      expect(replace()).toHaveFocus();

      await user.click(replace());
      await user.type(input(), "TEST-9999");
      await user.click(submit("Save changes"));
      await waitFor(() => expect(updateAsset).toHaveBeenCalled());
      expect(sent().sensitive).toEqual({ accountNumber: { op: "replace", value: "TEST-9999" } });
    });

    it("is removed on saving when asked", async () => {
      const { container } = await open();
      const user = userEvent.setup();
      await user.click(within(account()).getByRole("button", { name: "Remove" }));
      expect(account()).toHaveTextContent("The saved number will be removed when you save.");
      expect(screen.getByRole("button", { name: "Keep saved number" })).toHaveFocus();
      expect(await axe(container)).toHaveNoViolations();
      await user.click(submit("Save changes"));
      await waitFor(() => expect(updateAsset).toHaveBeenCalled());
      expect(sent().sensitive).toEqual({ accountNumber: { op: "clear" } });
    }, 20000);

    it.each(["Replace", "Remove"])("cannot be changed with %s while a save is pending", async (name) => {
      let fail: (error: unknown) => void = () => {};
      vi.mocked(updateAsset).mockReturnValue(new Promise((_, reject) => { fail = reject; }));
      await open();
      const user = userEvent.setup();
      await user.click(submit("Save changes"));
      await screen.findByRole("button", { name: "Saving..." });

      const button = within(account()).getByRole("button", { name });
      expect(button).toHaveAttribute("aria-disabled", "true");
      await user.click(button);
      expect(within(account()).getByRole("button", { name })).toBeInTheDocument();
      expect(account()).toHaveTextContent("Ending in 0000");

      await act(async () => fail(new Error("boom")));
      await waitFor(() => expect(button).not.toHaveAttribute("aria-disabled"));
    });

    it.each(["Replace", "Remove"])("cannot be taken back from %s while a save is pending", async (name) => {
      let fail: (error: unknown) => void = () => {};
      vi.mocked(updateAsset).mockReturnValue(new Promise((_, reject) => { fail = reject; }));
      await open();
      const user = userEvent.setup();
      await user.click(within(account()).getByRole("button", { name }));
      if (name === "Replace") await user.type(input(), "TEST-9999");
      await user.click(submit("Save changes"));
      await screen.findByRole("button", { name: "Saving..." });

      const keep = screen.getByRole("button", { name: "Keep saved number" });
      expect(keep).toHaveAttribute("aria-disabled", "true");
      await user.click(keep);
      expect(screen.getByRole("button", { name: "Keep saved number" })).toBeInTheDocument();

      await act(async () => fail(new Error("boom")));
      await waitFor(() => expect(keep).not.toHaveAttribute("aria-disabled"));
    });

    it.each(["••••", "•••••••••••"])("says only that one is saved when the mask %s shows no digits", async (masked) => {
      vi.mocked(getAsset).mockResolvedValue({
        ...(savings as object), sensitive: { accountNumber: { hasValue: true, masked } },
      } as never);
      await open();
      expect(account()).toHaveTextContent("A number is saved");
      expect(account()).not.toHaveTextContent(/Ending in|•/);
      expect(within(account()).getByRole("button", { name: "Replace" })).toBeInTheDocument();
    });

    it("shows the server's objection on the new number and keeps it", async () => {
      vi.mocked(updateAsset).mockRejectedValue(new ApiError(
        "VALIDATION_FAILED", "x", 400, { "Sensitive.AccountNumber.Value": ["Account number is too long"] }));
      await open();
      const user = userEvent.setup();
      await user.click(replace());
      await user.type(input(), "TEST-9999");
      await user.click(submit("Save changes"));
      await waitFor(() => expect(input()).toHaveAttribute("aria-invalid", "true"));
      expect(input()).toHaveAccessibleDescription("Account number is too long");
      expect(input()).toHaveValue("TEST-9999");
    });
  });

  it("keeps the values when the asset is gone on saving", async () => {
    vi.mocked(updateAsset).mockRejectedValue(new ApiError("ASSET_NOT_FOUND", "x", 404));
    await open();
    const user = userEvent.setup();
    await user.type(textbox(/^Name/), " fund");
    await user.click(submit("Save changes"));
    expect(await screen.findByText("The asset was not saved. It no longer exists.")).toBeInTheDocument();
    expect(textbox(/^Name/)).toHaveValue("Emergency savings fund");
  });

  it("does not demand details that were never stored", async () => {
    vi.mocked(getAsset).mockResolvedValue({
      id: "a1", name: "Old house", type: "RealEstate", currentValue: 1000, beneficiaries: [],
    } as never);
    await open();
    expect(textbox(/^ZIP code/)).not.toHaveAttribute("aria-required");
    await userEvent.setup().click(submit("Save changes"));
    await waitFor(() => expect(updateAsset).toHaveBeenCalled());
  });

  it("warns that changing the type removes the old details", async () => {
    await open();
    const user = userEvent.setup();
    await user.click(screen.getByRole("combobox", { name: /Asset type/ }));
    await user.click(screen.getByRole("option", { name: "Vehicle" }));
    expect(screen.getByRole("combobox", { name: /Asset type/ }))
      .toHaveAccessibleDescription("Saving will remove the bank account details.");
    expect(textbox(/^Make/)).toHaveAttribute("aria-required", "true");
  });

  it("deletes from the menu after confirming", async () => {
    const { router } = await open();
    const user = userEvent.setup();
    await user.type(textbox(/^Name/), " fund");
    await user.click(screen.getByRole("button", { name: /^More actions for / }));
    await user.click(screen.getByRole("menuitem", { name: "Delete" }));
    const dialog = screen.getByRole("alertdialog", { name: "Delete Asset" });
    await user.click(within(dialog).getByRole("button", { name: "Delete" }));
    expect(await screen.findByRole("heading", { name: "Assets list" })).toBeInTheDocument();
    expect(deleteAsset).toHaveBeenCalledWith("a1", { version: "0000000000000001" });
    expect(router.state.location.state).toEqual({ focusAssetId: "a1" });
  });

  it("says when the asset does not exist", async () => {
    vi.mocked(getAsset).mockRejectedValue(new ApiError("ASSET_NOT_FOUND", "x", 404));
    renderAt("/assets/a1/edit");
    expect(await screen.findByRole("heading", { name: "Asset not found" })).toHaveFocus();
    expect(screen.getByText("It may have been deleted.")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Back to Assets" })).toHaveAttribute("href", "/assets");
  });

  it("offers to try again when loading fails", async () => {
    vi.mocked(getAsset).mockRejectedValueOnce(new Error("boom"));
    renderAt("/assets/a1/edit");
    expect(await screen.findByRole("heading", { name: "This asset could not be loaded." })).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByRole("heading", { name: "Edit Emergency savings" })).toBeInTheDocument();
  });

  it("stays open while deleting, then offers a retry after a failure", async () => {
    let fail: (error: unknown) => void = () => {};
    vi.mocked(deleteAsset).mockReturnValueOnce(new Promise((_, reject) => { fail = reject; }));
    await open();
    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: /^More actions for / }));
    await user.click(screen.getByRole("menuitem", { name: "Delete" }));
    const dialog = screen.getByRole("alertdialog");
    const confirm = within(dialog).getByRole("button", { name: "Delete" });
    await user.click(confirm);

    expect(within(dialog).getByRole("status")).toHaveTextContent("Deleting Emergency savings");
    expect(confirm).toHaveFocus();
    expect(confirm).toHaveAttribute("aria-disabled", "true");
    await user.click(confirm);
    await user.keyboard("{Escape}");
    const cancel = within(dialog).getByRole("button", { name: "Cancel" });
    expect(cancel).toHaveAttribute("aria-disabled", "true");
    await user.click(cancel);
    expect(screen.getByRole("alertdialog")).toBeInTheDocument();
    expect(deleteAsset).toHaveBeenCalledTimes(1);

    await act(async () => fail(new Error("boom")));
    expect(await within(dialog).findByRole("alert")).toHaveTextContent('"Emergency savings" was not deleted');
    await user.click(within(dialog).getByRole("button", { name: "Try again" }));
    expect(await screen.findByRole("heading", { name: "Assets list" })).toBeInTheDocument();
    expect(deleteAsset).toHaveBeenCalledTimes(2);
  });

  it("returns focus to the control that opened a dialog", async () => {
    await open();
    const user = userEvent.setup();
    const menu = screen.getByRole("button", { name: /^More actions for / });
    await user.click(menu);
    await user.click(screen.getByRole("menuitem", { name: "Delete" }));
    await user.keyboard("{Escape}");
    await waitFor(() => expect(menu).toHaveFocus());

    await user.type(textbox(/^Name/), "x");
    const cancel = screen.getByRole("link", { name: "Cancel" });
    await user.click(cancel);
    await user.keyboard("{Escape}");
    await waitFor(() => expect(cancel).toHaveFocus());
  });

  it("has no axe violations", async () => {
    const { container } = await open();
    expect(await axe(container)).toHaveNoViolations();
  }, 20000);
});

describe("leaving with changes", () => {
  it("asks before in-app navigation and keeps editing", async () => {
    const { router } = renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await user.type(textbox(/^Name/), "Truck");
    await user.click(screen.getByRole("link", { name: "Cancel" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Leave without saving?" });
    expect(dialog).toHaveTextContent("Your changes to this asset will be lost.");
    await user.click(within(dialog).getByRole("button", { name: "Keep editing" }));
    expect(textbox(/^Name/)).toHaveValue("Truck");
    expect(router.state.location.pathname).toBe("/assets/new");
  });

  it("leaves when confirmed, including with the browser's back button", async () => {
    const { router } = renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await user.type(textbox(/^Name/), "Truck");
    await act(async () => { await router.navigate(-1); });
    await user.click(await screen.findByRole("button", { name: "Leave without saving" }));
    expect(await screen.findByRole("heading", { name: "Assets list" })).toBeInTheDocument();
  });

  it("does not ask when nothing changed", async () => {
    renderAt("/assets/new?type=Other");
    await userEvent.setup().click(screen.getByRole("link", { name: "Cancel" }));
    expect(await screen.findByRole("heading", { name: "Assets list" })).toBeInTheDocument();
  });

  it("warns before the tab closes only while there are changes", async () => {
    renderAt("/assets/new?type=Other");
    const closing = () => {
      const event = new Event("beforeunload", { cancelable: true });
      window.dispatchEvent(event);
      return event.defaultPrevented;
    };
    expect(closing()).toBe(false);
    await userEvent.setup().type(textbox(/^Name/), "Truck");
    expect(closing()).toBe(true);
  });
});

describe("accessibility", () => {
  const scan = async (element: Element) =>
    expect(await axe(element)).toHaveNoViolations();

  it("has no violations on the type list", async () => {
    const { container } = renderAt("/assets/new");
    await scan(container);
  });

  it("has no violations on the form and its error state", async () => {
    const { container } = renderAt("/assets/new?type=RealEstate");
    await scan(container);
    await userEvent.setup().click(submit());
    await screen.findByRole("group", { name: /to save this asset/ });
    await scan(container);
  }, 20000);
});
