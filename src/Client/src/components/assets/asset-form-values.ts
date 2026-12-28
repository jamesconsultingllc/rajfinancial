/** Reading what a person typed into a number or date field. */
import { format, isValid, parse } from "date-fns";

/** Digits with optional correctly grouped thousands, e.g. `1,250.50`. */
const NUMBER = /^-?(\d{1,3}(,\d{3})+|\d*)(\.\d+)?$/;

/** `undefined` when empty, `NaN` when it is not a number. */
export function parseNumber(text: string): number | undefined {
  const trimmed = text.trim();
  if (!trimmed) return undefined;
  if (!NUMBER.test(trimmed) || !/\d/.test(trimmed)) return NaN;
  const value = Number(trimmed.replace(/,/g, ""));
  return Number.isFinite(value) ? value : NaN;
}

export function formatNumber(value: number, style: "money" | "grouped" | "plain"): string {
  return value.toLocaleString("en-US", {
    useGrouping: style !== "plain",
    minimumFractionDigits: style === "money" ? 2 : 0,
    maximumFractionDigits: style === "money" ? 8 : 20,
  });
}

/** `MM/DD/YYYY` to `yyyy-MM-dd`; `undefined` when empty, `null` when it is not a date. */
export function parseDate(text: string): string | null | undefined {
  const trimmed = text.trim();
  if (!trimmed) return undefined;
  if (!/^\d{1,2}\/\d{1,2}\/[1-9]\d{3}$/.test(trimmed)) return null;
  const date = parse(trimmed, "MM/dd/yyyy", new Date());
  return isValid(date) ? format(date, "yyyy-MM-dd") : null;
}

/** An ISO date or date-time to `MM/DD/YYYY`, without shifting it into the local time zone. */
export function formatDate(iso: string | undefined): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso ?? "");
  return match ? `${match[2]}/${match[3]}/${match[1]}` : "";
}
