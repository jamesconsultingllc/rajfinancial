import { type AssetDto, type AssetType, ASSET_TYPE_LABELS } from "@/types/assets";

/** The figures above the asset list. */
export function computeAssetsSummary(assets: AssetDto[]) {
  const totalValue = assets.reduce((sum, a) => sum + a.currentValue, 0);
  const needsAttention = assets.filter((a) => !a.hasBeneficiaries).length;

  // Top category by total value
  const byType: Partial<Record<AssetType, number>> = {};
  for (const a of assets) {
    byType[a.type] = (byType[a.type] || 0) + a.currentValue;
  }
  const topType = Object.entries(byType).sort((a, b) => b[1] - a[1])[0];
  const topCategory = topType ? ASSET_TYPE_LABELS[topType[0] as AssetType] : "—";

  return { totalValue, count: assets.length, topCategory, needsAttention };
}
