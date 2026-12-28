import { describe, it, expect, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe, toHaveNoViolations } from "jest-axe";
import { FieldInfo } from "../field-info";
import { TooltipProvider } from "@/components/ui/tooltip";
import { I18nextProvider } from "react-i18next";
import i18n from "i18next";
import { initReactI18next } from "react-i18next";

expect.extend(toHaveNoViolations);

/** Create a test i18n instance with known translations */
function createTestI18n(translations: Record<string, string> = {}) {
  const testI18n = i18n.createInstance();
  testI18n.use(initReactI18next).init({
    lng: "en",
    resources: {
      en: {
        assets: translations,
      },
    },
    defaultNS: "assets",
    interpolation: { escapeValue: false },
  });
  return testI18n;
}

function renderFieldInfo(textKey: string, translations: Record<string, string>) {
  const testI18n = createTestI18n(translations);
  return render(
    <I18nextProvider i18n={testI18n}>
      <TooltipProvider>
        <FieldInfo textKey={textKey} />
      </TooltipProvider>
    </I18nextProvider>,
  );
}

describe("FieldInfo", () => {
  it("renders an info button when translation key exists", () => {
    renderFieldInfo("help.Vehicle.vin", {
      "help.Vehicle.vin": "17-character Vehicle ID Number",
    });

    const button = screen.getByRole("button", { name: "More info" });
    expect(button).toBeInTheDocument();
  });

  it("does not render when translation key is missing", () => {
    renderFieldInfo("help.nonexistent.key", {});

    expect(screen.queryByRole("button", { name: "More info" })).not.toBeInTheDocument();
  });

  it("button is keyboard-focusable", async () => {
    renderFieldInfo("help.Vehicle.vin", {
      "help.Vehicle.vin": "VIN help text",
    });

    const button = screen.getByRole("button", { name: "More info" });
    await userEvent.tab();
    expect(button).toHaveFocus();
  });

  it("has minimum 44x44 touch target via CSS classes", () => {
    renderFieldInfo("help.Vehicle.vin", {
      "help.Vehicle.vin": "VIN help text",
    });

    const button = screen.getByRole("button", { name: "More info" });
    expect(button.className).toContain("min-w-[44px]");
    expect(button.className).toContain("min-h-[44px]");
  });

  it("has aria-hidden on the icon", () => {
    renderFieldInfo("help.Vehicle.vin", {
      "help.Vehicle.vin": "VIN help text",
    });

    const button = screen.getByRole("button", { name: "More info" });
    const svg = button.querySelector("svg");
    expect(svg).toHaveAttribute("aria-hidden", "true");
  });

  /**
   * Automated axe scan of the real rendered button under jsdom.
   *
   * jsdom has no layout, painting or assistive technology, so this cannot
   * establish real color contrast (jest-axe turns axe's color rules off because
   * jsdom can't compute them), geometry or target size, keyboard behavior or
   * screen-reader speech. The browser (Playwright) and keyboard checks, tracked
   * separately in Azure Boards work item 1199, are still required.
   *
   * Only the closed trigger is scanned: the tooltip text and the trigger's
   * `aria-describedby` link exist only while the tooltip is open.
   */
  describe("accessibility scan (jest-axe)", () => {
    const helpKey = "help.Vehicle.vin";
    const helpTranslations = { [helpKey]: "VIN help text" };
    const name = "More info";

    /**
     * Also fails on scanner errors axe doesn't reject for: a rule that threw is
     * reported as "incomplete" with an error, and a failed asset preload is only
     * logged with console.warn. Any warning during the scan fails it, because
     * axe gives no structured signal for the preload failure.
     */
    async function scan(element: Element) {
      const warn = vi.spyOn(console, "warn");
      try {
        const results = await axe(element);
        expect(results.incomplete.filter((rule) => rule.error).map((rule) => rule.id)).toEqual([]);
        expect(warn).not.toHaveBeenCalled();
        return results;
      } finally {
        warn.mockRestore();
      }
    }

    /** Matches an axe result node whose selector resolves to `element`. */
    function targets(element: Element) {
      return ({ target: [selector] }: { target: ReadonlyArray<unknown> }) =>
        typeof selector === "string" && document.querySelector(selector) === element;
    }

    it("has no axe violations on the rendered info button", async () => {
      const { container } = renderFieldInfo(helpKey, helpTranslations);

      // An empty render has nothing to violate, so prove the real button exists first.
      const button = screen.getByRole("button", { name });
      expect(container).toContainElement(button);

      const results = await scan(container);

      // Prove axe evaluated this button rather than an empty tree or another node.
      const evaluated = results.passes.find((rule) => rule.id === "button-name")?.nodes ?? [];
      expect(evaluated.some(targets(button))).toBe(true);
      expect(results).toHaveNoViolations();
    });

    it("fails when the button loses its accessible name and passes once restored", async () => {
      const { container } = renderFieldInfo(helpKey, helpTranslations);
      const button = screen.getByRole("button", { name });
      expect(button).toHaveAttribute("aria-label", name);

      button.removeAttribute("aria-label");
      try {
        const results = await scan(container);

        const failed = results.violations.find((rule) => rule.id === "button-name")?.nodes ?? [];
        expect(failed).toHaveLength(1);
        expect(failed.some(targets(button))).toBe(true);
        expect(() => expect(results).toHaveNoViolations()).toThrow(/button-name/);
      } finally {
        button.setAttribute("aria-label", name);
      }

      expect(screen.getByRole("button", { name })).toBe(button);
      expect(await scan(container)).toHaveNoViolations();
    });
  });
});
