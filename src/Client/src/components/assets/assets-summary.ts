import { ASSET_TYPE_LABELS, type PortfolioSummary } from "@/types/assets";

/** The label of the type that holds the most value. */
export function topCategory(byType: PortfolioSummary["byType"]) {
  const [top] = [...byType].sort((a, b) => b.totalValue - a.totalValue);
  return top ? ASSET_TYPE_LABELS[top.type] : "—";
}
