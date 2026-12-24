import { useTranslation } from "react-i18next";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { cn } from "@/lib/utils";
import { useAssetSummary } from "@/services/asset-service";
import { type AssetDto, formatCurrency } from "@/types/assets";
import { topCategory } from "./assets-summary";
import { OUTLINE_BUTTON } from "./styles";

/**
 * The figures above the list. `allAssets` is the whole portfolio once every page of the
 * unfiltered list is loaded: the summary does not count assets without beneficiaries.
 */
export function SummaryCards({ allAssets }: { allAssets?: AssetDto[] }) {
  const { t } = useTranslation("assets");
  const { data: summary, isError, refetch } = useAssetSummary();

  if (!summary) {
    if (!isError) return null;
    return (
      <div className="flex flex-wrap items-center gap-3">
        <p role="alert" className="text-sm font-medium text-foreground">{t("summary.loadFailed")}</p>
        <Button type="button" variant="outline" className={OUTLINE_BUTTON} onClick={() => refetch()}>
          {t("editor.retry")}
        </Button>
      </div>
    );
  }
  if (summary.totalAssets === 0) return null;

  const needsAttention = allAssets?.filter((asset) => !asset.hasBeneficiaries).length;
  const cards = [
    { label: t("summary.totalValue"), value: formatCurrency(summary.totalValue), accent: true },
    { label: t("summary.count"), value: String(summary.totalAssets) },
    { label: t("summary.topCategory"), value: topCategory(summary.byType) },
    ...(needsAttention === undefined ? [] : [
      { label: t("summary.needsAttention"), value: String(needsAttention), warning: needsAttention > 0 },
    ]),
  ];

  return (
    <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
      {cards.map((c) => (
        <Card key={c.label} className="bg-card border-border/50">
          <CardContent className="p-4">
            <p className="text-sm text-muted-foreground">{c.label}</p>
            <p
              className={cn(
                "text-2xl font-bold mt-1 break-words",
                c.accent && "text-gold-dark dark:text-primary",
                c.warning && "text-destructive",
              )}
            >
              {c.value}
            </p>
          </CardContent>
        </Card>
      ))}
    </div>
  );
}
