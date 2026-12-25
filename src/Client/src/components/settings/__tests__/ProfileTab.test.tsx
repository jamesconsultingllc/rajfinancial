import { render, screen, waitFor } from "@testing-library/react";
import userEvent, { type UserEvent } from "@testing-library/user-event";
import { onlineManager, QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { axe, toHaveNoViolations } from "jest-axe";
import { ProfileTab } from "@/components/settings/ProfileTab";
import { shouldThrowApiError, shouldThrowQueryError } from "@/lib/query-errors";
import { AUTH_PROFILE_QUERY_KEY } from "@/hooks/use-auth-profile";
import { apiClient } from "@/services/api-client";
import { useAuth } from "@/auth/useAuth";
import { UpdateProfileRequest } from "@/generated/memorypack/UpdateProfileRequest";
import { ApiError } from "@/types/api";

expect.extend(toHaveNoViolations);

vi.mock("@/services/api-client", () => ({ apiClient: vi.fn() }));
vi.mock("@/auth/useAuth", () => ({ useAuth: vi.fn() }));
vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const mockApiClient = vi.mocked(apiClient);
const mockUseAuth = vi.mocked(useAuth);

interface SavedProfile {
  displayName: string;
  locale: string;
  timezone: string;
  currency: string;
}

/** A request carries only the fields the user edited; the others are null. */
type Sent = { [Field in keyof SavedProfile]: string | null };

/** Stands in for the API: GET returns what the PUTs so far have saved. */
let saved: SavedProfile;
let puts: Sent[];

const sent = (fields: Partial<Sent>): Sent => ({
  displayName: null,
  locale: null,
  timezone: null,
  currency: null,
  ...fields,
});

function response() {
  return {
    userId: "550e8400-e29b-41d4-a716-446655440000",
    ...saved,
    createdAt: { value: "2026-01-15T12:00:00Z" },
  };
}

async function fakeApi(_endpoint: string, options?: { method?: string; body?: unknown }) {
  if (options?.method === "PUT") {
    const request = UpdateProfileRequest.deserialize((options.body as Uint8Array).slice().buffer)!;
    const { displayName, locale, timezone, currency } = request;
    saved = {
      displayName: displayName ?? saved.displayName,
      locale: locale ?? saved.locale,
      timezone: timezone ?? saved.timezone,
      currency: currency ?? saved.currency,
    };
    puts.push({ displayName, locale, timezone, currency });
  }
  return response();
}

function signedIn(overrides: Partial<ReturnType<typeof useAuth>> = {}) {
  mockUseAuth.mockReturnValue({
    isAuthenticated: true,
    isLoading: false,
    user: { name: "Token Name", email: "sam@example.com", initials: "SE", roles: ["Client"] },
    login: vi.fn(),
    logout: vi.fn(),
    hasRole: vi.fn(),
    isAdmin: false,
    isClient: true,
    ...overrides,
  });
}

/** Renders the tab with a fresh cache, as a page reload would. */
function renderTab() {
  // The app's own rules for which errors leave the screen for the global boundary.
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false, refetchOnMount: false, throwOnError: shouldThrowQueryError },
      mutations: { throwOnError: shouldThrowApiError },
    },
  });
  const view = render(
    <QueryClientProvider client={queryClient}>
      <ProfileTab />
    </QueryClientProvider>,
  );
  return { ...view, queryClient };
}

const nameField = () => screen.findByRole("textbox", { name: "Display Name" });
const picker = (name: string) => screen.getByRole("combobox", { name });
const saveButton = () => screen.getByRole("button", { name: /^(Save Changes|Saving)/ });
const offline = () => new ApiError("NETWORK_ERROR", "Unable to reach the server.", 0);

async function choose(user: UserEvent, field: string, option: string) {
  await user.click(picker(field));
  await user.click(await screen.findByRole("option", { name: option }));
}

async function rename(user: UserEvent, name: string) {
  await user.clear(await nameField());
  await user.type(await nameField(), name);
}

/** Holds the next request until the returned function is called. */
function holdNextRequest() {
  let release: () => void = () => {};
  const held = new Promise<void>((resolve) => (release = resolve));
  mockApiClient.mockImplementationOnce((async (endpoint: string, options?: { method?: string; body?: unknown }) => {
    await held;
    return fakeApi(endpoint, options);
  }) as typeof apiClient);
  return release;
}

/** The next save reaches the server, which stores it, but the reply never arrives. */
function loseNextReply() {
  mockApiClient.mockImplementationOnce((async (endpoint: string, options?: { method?: string; body?: unknown }) => {
    await fakeApi(endpoint, options);
    throw offline();
  }) as typeof apiClient);
}

/** Saves a currency change, runs what the user does while it is pending, then lets it finish. */
async function saveCurrencyThen(user: UserEvent, meanwhile: () => Promise<void>) {
  await choose(user, "Currency", "GBP");
  const finish = holdNextRequest();
  await user.click(saveButton());
  await meanwhile();
  finish();
  await waitFor(() => expect(puts).toHaveLength(1));
  await waitFor(() => expect(saveButton()).toHaveTextContent("Save Changes"));
}

describe("ProfileTab", () => {
  beforeAll(() => {
    // jsdom lacks what the Radix select needs to open.
    Element.prototype.hasPointerCapture = () => false;
    Element.prototype.releasePointerCapture = () => {};
    Element.prototype.scrollIntoView = () => {};
  });


  beforeEach(() => {
    vi.stubGlobal("ResizeObserver", class {
      observe = vi.fn();
      unobserve = vi.fn();
      disconnect = vi.fn();
    });
    saved = {
      displayName: "Sam Example",
      locale: "es-MX",
      timezone: "Europe/Paris",
      currency: "EUR",
    };
    puts = [];
    mockApiClient.mockReset();
    mockApiClient.mockImplementation(fakeApi as typeof apiClient);
    signedIn();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    onlineManager.setOnline(true);
  });

  it.each([
    ["Locale", "Español (MX)"],
    ["Timezone", "Europe/Paris"],
    ["Currency", "EUR"],
  ])("names the combobox by its visible %s label, not its value", async (name, value) => {
    renderTab();
    await nameField();
    const trigger = picker(name);
    expect(screen.getByLabelText(name)).toBe(trigger);
    expect(trigger).toHaveTextContent(value);
  });

  describe("loading", () => {
    it("announces that it is busy, keeps Save disabled and shows no default values", async () => {
      mockApiClient.mockImplementation(() => new Promise(() => {}));

      const { container } = renderTab();

      await waitFor(() =>
        expect(screen.getByRole("status")).toHaveTextContent("Loading your profile"),
      );
      expect(container.querySelector("[aria-busy='true']")).not.toBeNull();
      expect(saveButton()).toBeDisabled();
      expect(screen.queryByRole("textbox")).not.toBeInTheDocument();
      expect(screen.queryByRole("combobox")).not.toBeInTheDocument();
      expect(await axe(container)).toHaveNoViolations();
    });

    it("keeps Save disabled while sign-in is still settling", () => {
      signedIn({ isLoading: true });

      renderTab();

      expect(saveButton()).toBeDisabled();
      expect(screen.queryByRole("combobox")).not.toBeInTheDocument();
      expect(mockApiClient).not.toHaveBeenCalled();
    });

    it("fills every field from the saved values", async () => {
      const { container } = renderTab();

      expect(await nameField()).toHaveValue("Sam Example");
      expect(picker("Locale")).toHaveTextContent("Español (MX)");
      expect(picker("Timezone")).toHaveTextContent("Europe/Paris");
      expect(picker("Currency")).toHaveTextContent("EUR");
      expect(saveButton()).toBeEnabled();
      expect(screen.getByRole("status")).toBeEmptyDOMElement();
      expect(await axe(container)).toHaveNoViolations();
    });
  });

  describe("when loading fails", () => {
    it.each([
      ["the server cannot be reached", offline()],
      ["the server fails", new ApiError("SERVER_ERROR", "Request failed", 500)],
    ])("shows an error with a retry and saves nothing when %s", async (_case, error) => {
      mockApiClient.mockRejectedValue(error);

      const { container } = renderTab();

      expect(await screen.findByRole("alert")).toHaveTextContent("We couldn't load your profile");
      expect(screen.getByRole("button", { name: "Try again" })).toBeEnabled();
      expect(screen.queryByRole("button", { name: /Save/ })).not.toBeInTheDocument();
      expect(screen.queryByRole("combobox")).not.toBeInTheDocument();
      expect(puts).toHaveLength(0);
      expect(await axe(container)).toHaveNoViolations();
    });

    it("loads the saved values on retry and moves focus to the first field", async () => {
      const user = userEvent.setup();
      mockApiClient.mockRejectedValueOnce(offline());
      renderTab();

      await user.click(await screen.findByRole("button", { name: "Try again" }));

      expect(await nameField()).toHaveValue("Sam Example");
      await waitFor(async () => expect(await nameField()).toHaveFocus());
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    });

    it("keeps focus on the retry button and announces progress and a second failure", async () => {
      const user = userEvent.setup();
      let failAgain: () => void = () => {};
      mockApiClient.mockRejectedValueOnce(offline()).mockImplementationOnce(
        () => new Promise((_resolve, reject) => (failAgain = () => reject(offline()))),
      );
      renderTab();
      const retry = await screen.findByRole("button", { name: "Try again" });

      await user.click(retry);

      await waitFor(() =>
        expect(screen.getByRole("status")).toHaveTextContent("Loading your profile"),
      );
      expect(retry).toHaveFocus();
      expect(retry).toHaveAttribute("aria-disabled", "true");
      await user.click(retry);
      expect(mockApiClient).toHaveBeenCalledTimes(2);

      failAgain();

      expect(await screen.findByRole("alert")).toHaveTextContent("We couldn't load your profile");
      expect(retry).toHaveFocus();
      expect(retry).not.toHaveAttribute("aria-disabled", "true");
    });
  });

  describe("saving", () => {
    it("keeps EUR and Europe/Paris through reloads when only the name changes", async () => {
      const user = userEvent.setup();
      saved = { displayName: "Sam Example", locale: "en-US", timezone: "America/New_York", currency: "USD" };

      const first = renderTab();
      await nameField();
      await choose(user, "Currency", "EUR");
      await choose(user, "Timezone", "Europe/Paris");
      await user.click(saveButton());
      await waitFor(() => expect(puts).toHaveLength(1));
      first.unmount();

      const second = renderTab();
      await rename(user, "Sam Renamed");
      expect(picker("Currency")).toHaveTextContent("EUR");
      await user.click(saveButton());
      await waitFor(() => expect(puts).toHaveLength(2));
      second.unmount();

      renderTab();
      expect(await nameField()).toHaveValue("Sam Renamed");
      expect(picker("Currency")).toHaveTextContent("EUR");
      expect(picker("Timezone")).toHaveTextContent("Europe/Paris");
      expect(puts).toEqual([
        sent({ timezone: "Europe/Paris", currency: "EUR" }),
        sent({ displayName: "Sam Renamed" }),
      ]);
    });

    it("stops treating a saved field as edited when another field was edited during the save", async () => {
      const user = userEvent.setup();
      const { queryClient } = renderTab();
      await nameField();
      await saveCurrencyThen(user, () => rename(user, "Typed Meanwhile"));

      saved = { ...saved, currency: "USD" };
      await queryClient.invalidateQueries({ queryKey: AUTH_PROFILE_QUERY_KEY });
      await waitFor(() => expect(picker("Currency")).toHaveTextContent("USD"));
      await user.click(saveButton());

      await waitFor(() => expect(puts[1]).toEqual(sent({ displayName: "Typed Meanwhile" })));
    });

    it("drops an unsent field that was put back to its saved value during a save", async () => {
      const user = userEvent.setup();
      const { queryClient } = renderTab();
      await nameField();
      await saveCurrencyThen(user, async () => user.type(await nameField(), "x{Backspace}"));

      saved = { ...saved, displayName: "Renamed Elsewhere" };
      await queryClient.invalidateQueries({ queryKey: AUTH_PROFILE_QUERY_KEY });
      await waitFor(async () => expect(await nameField()).toHaveValue("Renamed Elsewhere"));
      await user.click(saveButton());

      await waitFor(() => expect(puts[1]).toEqual(sent({})));
    });

    it("keeps a sent field that was changed back during the save", async () => {
      const user = userEvent.setup();
      renderTab();
      await nameField();
      await saveCurrencyThen(user, () => choose(user, "Currency", "EUR"));

      expect(picker("Currency")).toHaveTextContent("EUR");
      await user.click(saveButton());

      await waitFor(() => expect(puts[1]).toEqual(sent({ currency: "EUR" })));
    });

    it("sends a value typed back after a save that was stored but seemed to fail", async () => {
      const user = userEvent.setup();
      renderTab();
      await rename(user, "New Name");
      await choose(user, "Currency", "GBP");
      loseNextReply();
      await user.click(saveButton());
      await screen.findByRole("alert");

      await rename(user, "Sam Example");
      await choose(user, "Currency", "EUR");
      await user.click(saveButton());

      await waitFor(() => expect(puts[1]).toEqual(sent({ displayName: "Sam Example", currency: "EUR" })));
      await waitFor(() => expect(saveButton()).toHaveTextContent("Save Changes"));
      // Stored for certain now, so a change that is undone is nothing to send again.
      await choose(user, "Currency", "GBP");
      await choose(user, "Currency", "EUR");
      await user.click(saveButton());
      await waitFor(() => expect(puts[2]).toEqual(sent({})));
    });

    it("stops treating a failed save's field as edited once a fetch shows it was stored", async () => {
      const user = userEvent.setup();
      const { queryClient } = renderTab();
      await nameField();
      await choose(user, "Currency", "GBP");
      loseNextReply();
      await user.click(saveButton());
      await screen.findByRole("alert");
      // Another field changed elsewhere shows when the first fetch has reached the form.
      saved = { ...saved, timezone: "Asia/Tokyo" };
      await queryClient.refetchQueries({ queryKey: AUTH_PROFILE_QUERY_KEY });
      await waitFor(() => expect(picker("Timezone")).toHaveTextContent("Asia/Tokyo"));

      saved = { ...saved, currency: "USD" };
      await queryClient.refetchQueries({ queryKey: AUTH_PROFILE_QUERY_KEY });
      await waitFor(() => expect(picker("Currency")).toHaveTextContent("USD"));
      await user.click(saveButton());

      await waitFor(() => expect(puts[1]).toEqual(sent({})));
    });

    it("keeps a change a fetch shows was not stored, until it is put back", async () => {
      const user = userEvent.setup();
      const { queryClient } = renderTab();
      await nameField();
      await choose(user, "Currency", "GBP");
      mockApiClient.mockRejectedValueOnce(offline());
      await user.click(saveButton());
      await screen.findByRole("alert");

      await queryClient.refetchQueries({ queryKey: AUTH_PROFILE_QUERY_KEY });
      expect(picker("Currency")).toHaveTextContent("GBP");
      await choose(user, "Currency", "EUR");
      await user.click(saveButton());

      await waitFor(() => expect(puts).toEqual([sent({})]));
    });

    it("leaves alone what changed elsewhere while the form was open", async () => {
      const user = userEvent.setup();
      renderTab();
      await nameField();
      saved = { ...saved, displayName: "Renamed Elsewhere", currency: "GBP" };

      await choose(user, "Timezone", "Asia/Tokyo");
      await user.click(saveButton());

      await waitFor(async () => expect(await nameField()).toHaveValue("Renamed Elsewhere"));
      expect(picker("Currency")).toHaveTextContent("GBP");
      expect(puts).toEqual([sent({ timezone: "Asia/Tokyo" })]);
    });

    it("does not send a field that was typed back to its saved value", async () => {
      const user = userEvent.setup();
      renderTab();
      await user.type(await nameField(), "x{Backspace}");
      await choose(user, "Currency", "GBP");

      await user.click(saveButton());

      await waitFor(() => expect(puts).toEqual([sent({ currency: "GBP" })]));
    });

    it("keeps what is typed during a save and does not send the saved field again", async () => {
      const user = userEvent.setup();
      renderTab();
      await nameField();
      await choose(user, "Currency", "GBP");
      let finish: () => void = () => {};
      const held = new Promise<void>((resolve) => (finish = resolve));
      mockApiClient.mockImplementationOnce((async (endpoint: string, options?: { method?: string; body?: unknown }) => {
        await held;
        return fakeApi(endpoint, options);
      }) as typeof apiClient);

      await user.click(saveButton());
      await rename(user, "Typed Meanwhile");
      finish();
      await waitFor(() => expect(puts).toHaveLength(1));
      await waitFor(() => expect(saveButton()).toHaveTextContent("Save Changes"));
      expect(await nameField()).toHaveValue("Typed Meanwhile");
      await user.click(saveButton());

      await waitFor(() =>
        expect(puts[1]).toEqual(sent({ displayName: "Typed Meanwhile" })),
      );
    });

    it("announces progress, keeps focus and sends one request", async () => {
      const user = userEvent.setup();
      renderTab();
      await nameField();
      mockApiClient.mockImplementation(() => new Promise(() => {}));

      await user.click(saveButton());

      await waitFor(() => expect(screen.getByRole("status")).toHaveTextContent("Saving"));
      expect(saveButton()).toHaveFocus();
      expect(saveButton()).toHaveAttribute("aria-disabled", "true");
      await user.click(saveButton());
      expect(mockApiClient).toHaveBeenCalledTimes(2); // one load, one save
    });

    it("keeps unsaved edits when the profile is fetched again", async () => {
      const user = userEvent.setup();
      const { queryClient } = renderTab();
      await rename(user, "Half typed");

      saved = { ...saved, currency: "GBP" };
      await queryClient.refetchQueries({ queryKey: AUTH_PROFILE_QUERY_KEY });

      await waitFor(() => expect(picker("Currency")).toHaveTextContent("GBP"));
      expect(await nameField()).toHaveValue("Half typed");
    });

    it.each([
      ["there is no connection", offline(), "We couldn't save your changes"],
      ["the server fails", new ApiError("SERVER_ERROR", "Request failed", 500), "We couldn't save your changes"],
      ["the sign-in is not accepted", new ApiError("AUTH_REQUIRED", "Unauthorized", 401), "your sign-in was not accepted"],
      ["permission is refused", new ApiError("FORBIDDEN", "Forbidden", 403), "don't have permission"],
    ])("keeps the edits, says so and saves on a second try when %s", async (_case, error, message) => {
      const user = userEvent.setup();
      const { container } = renderTab();
      await rename(user, "Unsaved Name");
      await choose(user, "Currency", "GBP");
      mockApiClient.mockRejectedValueOnce(error);

      await user.click(saveButton());

      expect(await screen.findByRole("alert")).toHaveTextContent(message);
      expect(await nameField()).toHaveValue("Unsaved Name");
      expect(picker("Currency")).toHaveTextContent("GBP");
      expect(saveButton()).toHaveFocus();
      expect(saveButton()).not.toHaveAttribute("aria-disabled", "true");
      expect(await axe(container)).toHaveNoViolations();

      await user.click(saveButton());

      await waitFor(() =>
        expect(puts).toEqual([sent({ displayName: "Unsaved Name", currency: "GBP" })]),
      );
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    });

    it("fails at once, with the message, when the browser knows it is offline", async () => {
      const user = userEvent.setup();
      renderTab();
      await rename(user, "Unsaved Name");
      onlineManager.setOnline(false);
      mockApiClient.mockRejectedValueOnce(offline());

      await user.click(saveButton());

      expect(await screen.findByRole("alert")).toHaveTextContent("We couldn't save your changes");
      expect(saveButton()).toHaveTextContent("Save Changes");
      expect(await nameField()).toHaveValue("Unsaved Name");
    });

    it("keeps the loaded form when a later fetch fails", async () => {
      const { queryClient } = renderTab();
      await nameField();
      mockApiClient.mockRejectedValue(offline());

      await queryClient.refetchQueries({ queryKey: AUTH_PROFILE_QUERY_KEY });

      expect(await nameField()).toHaveValue("Sam Example");
      expect(picker("Currency")).toHaveTextContent("EUR");
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    });
  });
});
