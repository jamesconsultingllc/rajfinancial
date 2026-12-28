import { useTranslation } from "react-i18next";
import { Archive } from "lucide-react";

/** Says in words, not only by color, that an asset is no longer held. */
export function DisposedBadge() {
  const { t } = useTranslation("assets");
  return (
    <span className="mt-1 inline-flex w-fit items-center gap-1 rounded-full border border-muted-foreground/80 px-2 py-0.5 text-xs font-medium text-foreground">
      <Archive className="h-3 w-3" aria-hidden="true" /> {t("disposal.badge")}
    </span>
  );
}
