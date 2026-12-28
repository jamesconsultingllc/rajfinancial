import { type RefObject, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { cn } from "@/lib/utils";
import { useAssetSummary } from "@/services/asset-service";
import { type AssetDto, formatCurrency } from "@/types/assets";
import { topCategory } from "./assets-summary";
import { OUTLINE_BUTTON, RING } from "./styles";

interface SummaryCardsProps {
  allAssets?: AssetDto[];
  /** The list below, whose failure to be read again is reported here too. */
  list: { stale: boolean; refetch: () => Promise<{ isError: boolean }> };
  /** Where focus goes when what it was on has gone and there are no totals to take it. */
  fallback: RefObject<HTMLElement>;
}

/** What could not be read, as the key of the one message that says so. */
function failureKey(totals: boolean, hasTotals: boolean, list: boolean) {
  if (!totals) return list ? "list.stale" : undefined;
  if (list) return hasTotals ? "summary.staleWithList" : "summary.loadFailedWithList";
  return hasTotals ? "summary.stale" : "summary.loadFailed";
}

/**
 * The figures above the list, and the warning when they or the list could not be read.
 * `allAssets` is the whole portfolio once every page of the unfiltered list is loaded: the
 * summary does not count assets without beneficiaries.
 */
export function SummaryCards({ allAssets, list, fallback }: SummaryCardsProps) {
  const { t } = useTranslation("assets");
  const { data: summary, isError, refetch } = useAssetSummary();
  const current = failureKey(isError, !!summary, list.stale);

  // Totals never read count as loading again during a second try, so what was said is kept
  // to leave the button, and focus, where they are until the answer is known.
  const [retrying, setRetrying] = useState<string>();
  // A new alert each time, so that a second failure is announced too.
  const [attempts, setAttempts] = useState(0);
  const failed = retrying ?? current;

  // The retry button goes once everything arrives, so focus moves to what was read.
  const totals = useRef<HTMLDivElement>(null);
  const [recovered, setRecovered] = useState<"totals" | "list">();
  useEffect(() => {
    if (!recovered || failed) return;
    // Only if focus went with the button; wherever the person has moved it, it stays.
    if (document.activeElement === document.body) {
      ((recovered === "totals" && totals.current) || fallback.current)?.focus();
    }
    setRecovered(undefined);
  }, [recovered, failed, fallback]);

  async function retry() {
    if (retrying) return;
    const read = { totals: isError, list: list.stale };
    setRetrying(current);
    const results = await Promise.all([read.totals ? refetch() : undefined, read.list ? list.refetch() : undefined]);
    setRetrying(undefined);
    if (results.some((result) => result?.isError)) setAttempts((count) => count + 1);
    else setRecovered(read.totals ? "totals" : "list");
  }

  const failure = failed && (
    <div className="flex flex-wrap items-center gap-3">
      <p key={attempts} role="alert" className="text-sm font-medium text-foreground">{t(failed)}</p>
      {/* aria-disabled, not disabled: focus stays here while it is read. */}
      <Button type="button" variant="outline" className={cn(OUTLINE_BUTTON, "aria-disabled:opacity-50")}
        aria-disabled={retrying ? true : undefined} onClick={retry}>
        {t(retrying ? "editor.retrying" : "editor.retry")}
      </Button>
      <p role="status" className="sr-only">{retrying ? t("editor.retrying") : ""}</p>
    </div>
  );
  const shown = !!summary && summary.totalAssets > 0;
  if (!shown && !failure) return null;

  const needsAttention = allAssets?.filter((asset) => !asset.hasBeneficiaries).length;
  const cards = !shown ? [] : [
    { label: t("summary.totalValue"), value: formatCurrency(summary.totalValue), accent: true },
    { label: t("summary.count"), value: String(summary.totalAssets) },
    { label: t("summary.topCategory"), value: topCategory(summary.byType) },
    ...(needsAttention === undefined ? [] : [
      { label: t("summary.needsAttention"), value: String(needsAttention), warning: needsAttention > 0 },
    ]),
  ];

  // The warning keeps its place whether or not there are totals, so focus stays on its button.
  return (
    <div className="space-y-3">
    {failure}
    {shown && <div ref={totals} role="group" aria-label={t("summary.label")} tabIndex={-1}
      className={cn("grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4 rounded-lg", RING)}>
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
    </div>}
    </div>
  );
}
