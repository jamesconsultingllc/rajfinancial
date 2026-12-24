import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { HelmetProvider } from "react-helmet-async";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe, toHaveNoViolations } from "jest-axe";
import Contacts from "@/pages/Contacts";

expect.extend(toHaveNoViolations);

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

  it("keeps visible card text above the Edit button so contrast stays checkable", async () => {
    render(<HelmetProvider><Contacts /></HelmetProvider>);
    const actions = screen.getAllByRole("button", { name: /^Edit / });
    const list = actions[0].closest(".lg\\:hidden");
    expect(list).not.toBeNull();

    for (const action of actions) {
      // The content follows the button and is positioned, so it paints on top;
      // pointer-events-none passes taps and clicks through to the button.
      const content = action.nextElementSibling;
      expect(content).not.toBeNull();
      expect(content).not.toContainElement(action);
      expect(content!.className).toMatch(/(^|\s)relative(\s|$)/);
      expect(content!.className).toMatch(/(^|\s)pointer-events-none(\s|$)/);
      expect(content!.querySelector("button, a, input, select, textarea, [tabindex]")).toBeNull();
    }

    // Axe reports asset preload failures only through console.warn.
    const warn = vi.spyOn(console, "warn");
    try {
      const results = await axe(list!);
      expect(results.incomplete.filter((check) => check.error)).toEqual([]);
      expect(warn).not.toHaveBeenCalled();
      expect(results.passes.find((rule) => rule.id === "button-name")?.nodes).toHaveLength(actions.length);
      expect(results).toHaveNoViolations();
    } finally {
      warn.mockRestore();
    }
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
