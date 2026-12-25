import { readPreference, savePreference } from "./preference";

export const PAGE_SIZES = [12, 24, 48];
const KEY = "assets-page-size";

/** The size chosen in this browser; anything but an offered size is not believed. */
export function readPageSize(): number {
  const stored = readPreference(KEY);
  return PAGE_SIZES.find((size) => String(size) === stored) ?? PAGE_SIZES[0];
}

export const savePageSize = (size: number) => savePreference(KEY, String(size));
