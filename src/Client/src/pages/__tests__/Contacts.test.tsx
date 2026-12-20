import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { HelmetProvider } from "react-helmet-async";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import Contacts from "@/pages/Contacts";

vi.mock("@/components/dashboard/DashboardLayout", () => ({
  DashboardLayout: ({ children }: { children: React.ReactNode }) => <main>{children}</main>,
}));

vi.mock("@/services/contact-service", () => ({
  useContacts: () => ({
    data: [
      { id: "one", contactType: "Individual", displayName: "Alex Reed", firstName: "Alex", lastName: "Reed", assetLinkCount: 1 },
      { id: "two", contactType: "Trust", displayName: "Oak & Elm", trustName: "Oak & Elm", assetLinkCount: 0 },
    ],
  }),
  useContactLinks: () => ({ data: [] }),
  useCreateContact: () => ({}),
  useUpdateContact: () => ({}),
  useDeleteContact: () => ({}),
}));

describe("Mobile contact cards", () => {
  beforeEach(() => {
    vi.stubGlobal("ResizeObserver", class {
      observe = vi.fn();
      unobserve = vi.fn();
      disconnect = vi.fn();
    });
  });

  afterEach(() => vi.unstubAllGlobals());

  it("exposes one native Edit action per displayed name, in forward and reverse order", async () => {
    const user = userEvent.setup();
    render(<HelmetProvider><Contacts /></HelmetProvider>);

    const actions = screen.getAllByRole("button", { name: /^Edit / });
    expect(actions).toHaveLength(2);
    expect(actions[0]).toHaveAccessibleName("Edit Alex Reed");
    expect(actions[1]).toHaveAccessibleName("Edit Oak & Elm");
    for (const action of actions) expect(action).toBeInstanceOf(HTMLButtonElement);
    actions[0].focus();
    await user.tab();
    expect(actions[1]).toHaveFocus();
    await user.tab({ shift: true });
    expect(actions[0]).toHaveFocus();
  });

  it("opens the selected contact, returns focus on Escape and keeps Add in create mode", async () => {
    const user = userEvent.setup();
    render(<HelmetProvider><Contacts /></HelmetProvider>);

    for (const [name, key, value] of [
      ["Edit Alex Reed", "{Enter}", "Alex"],
      ["Edit Oak & Elm", " ", "Oak & Elm"],
    ]) {
      const action = screen.getByRole("button", { name });
      action.focus();
      await user.keyboard(key);
      const sheet = await screen.findByRole("dialog", { name: "Edit Contact" });
      expect(within(sheet).getByDisplayValue(value)).toBeInTheDocument();
      await waitFor(() => expect(sheet.contains(document.activeElement)).toBe(true));
      await user.keyboard("{Escape}");
      await waitFor(() => expect(action).toHaveFocus());
    }

    await user.click(screen.getByRole("button", { name: "Add Contact" }));
    expect(await screen.findByRole("dialog", { name: "Choose Contact Type" })).toBeInTheDocument();
  });

  it("returns to the same desktop row if the mobile trigger can no longer take focus", async () => {
    const user = userEvent.setup();
    render(<HelmetProvider><Contacts /></HelmetProvider>);
    const action = screen.getByRole("button", { name: "Edit Oak & Elm" });
    const menus = screen.getAllByRole("button", { name: "Contact actions" });
    await user.click(action);
    await screen.findByRole("dialog", { name: "Edit Contact" });
    // jsdom does not apply the responsive display rules that prevent focus.
    action.setAttribute("disabled", "");
    await user.keyboard("{Escape}");
    await waitFor(() => expect(menus[1]).toHaveFocus());
  });
});
