import type { AssetDto } from "@/types/assets";
import { ASSET_TYPE_LABELS, type PortfolioSummary } from "@/types/assets";

/** The label of the type that holds the most value. */
export function topCategory(byType: PortfolioSummary["byType"]) {
  const [top] = [...byType].sort((a, b) => b.totalValue - a.totalValue);
  return top ? ASSET_TYPE_LABELS[top.type] : "—";
}

/** An asset changed between two pages can arrive on both; the copy from the later page counts. */
export function uniqueAssets(pages: { items: AssetDto[] }[]): AssetDto[] {
  return [...new Map(pages.flatMap((page) => page.items).map((asset) => [asset.id, asset])).values()];
}
