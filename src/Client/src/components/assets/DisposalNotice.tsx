import { useTranslation } from "react-i18next";
import { Archive } from "lucide-react";
import { Card } from "@/components/ui/card";
import type { AssetDetailDto } from "@/types/assets";
import { formatDate, formatNumber } from "./asset-form-values";

/** What was recorded when the asset was sold or disposed. */
export function DisposalNotice({ asset }: { asset: AssetDetailDto }) {
  const { t } = useTranslation("assets");
  const details = [
    [t("disposal.date"), formatDate(asset.disposalDate)],
    [t("disposal.shownPrice"), asset.disposalPrice == null ? "" : `$${formatNumber(asset.disposalPrice, "money")}`],
    [t("disposal.shownNotes"), asset.disposalNotes ?? ""],
  ].filter(([, value]) => value);

  return (
    <Card role="region" aria-labelledby="disposal-heading" className="mt-3 border-border p-4">
      <h2 id="disposal-heading" className="flex items-center gap-2 text-base font-bold text-foreground">
        <Archive className="h-4 w-4" aria-hidden="true" /> {t("disposal.badge")}
      </h2>
      <dl className="mt-2 flex flex-wrap gap-x-8 gap-y-2 text-sm text-foreground">
        {details.map(([label, value]) => (
          <div key={label} className="min-w-0">
            <dt className="font-medium">{label}</dt>
            <dd className="whitespace-pre-wrap break-words">{value}</dd>
          </div>
        ))}
      </dl>
    </Card>
  );
}
