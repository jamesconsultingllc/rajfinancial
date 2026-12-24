/**
 * Minimal types for the dev-only `jest-axe` package, which ships none.
 *
 * Keep this a script file (no top-level import or export): `declare module`
 * must declare the untyped package, and `jest.Matchers` is the global
 * interface Vitest's `expect` extends, the same way jest-dom adds its matchers.
 * Register the matcher per test file with `expect.extend(toHaveNoViolations)`.
 */
declare module "jest-axe" {
  export interface AxeRuleResult {
    id: string;
    /** `target` holds one CSS selector per frame; a nested array is a shadow DOM path. */
    nodes: ReadonlyArray<{ html: string; target: ReadonlyArray<string | ReadonlyArray<string>> }>;
    /** Set when the rule itself threw: axe reports it in `incomplete` instead of rejecting. */
    error?: { message: string };
  }

  export interface AxeResults {
    violations: AxeRuleResult[];
    passes: AxeRuleResult[];
    incomplete: AxeRuleResult[];
  }

  /**
   * Scans an element already attached to `document.body`, such as a Testing
   * Library `container`; a detached element would replace the body with a
   * copy. Rejects if axe-core fails to run, e.g. on an overlapping scan, but
   * not when a single rule throws (see `AxeRuleResult.error`).
   */
  export function axe(element: Element): Promise<AxeResults>;

  /** Vitest's matcher contract needs `() => string`; jest-axe's `message()` returns text only when `pass` is false. */
  export const toHaveNoViolations: {
    toHaveNoViolations(results: AxeResults): { pass: boolean; message: () => string };
  };
}

declare namespace jest {
  interface Matchers<R, T> {
    /** Fails, listing each rule and node, when axe reports any violation. */
    toHaveNoViolations(): R;
  }
}
