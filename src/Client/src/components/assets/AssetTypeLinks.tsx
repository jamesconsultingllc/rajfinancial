/** The first step of adding an asset: a link for each type. */
import { useTranslation } from "react-i18next";
import { Link } from "react-router-dom";
import { cn } from "@/lib/utils";
import { ASSET_TYPE_ICONS } from "@/types/assets";
import { ASSET_TYPES } from "./asset-form-layout";
import { RING } from "./styles";

export function AssetTypeLinks({ labelledBy }: { labelledBy: string }) {
  const { t } = useTranslation("assets");
  return (
    <ul aria-labelledby={labelledBy} className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3">
      {ASSET_TYPES.map((type) => {
        const Icon = ASSET_TYPE_ICONS[type];
        return (
          <li key={type}>
            <Link
              to={`/assets/new?type=${type}`}
              className={cn(
                "flex min-h-16 items-center gap-4 rounded-lg border border-muted-foreground/80 bg-card px-4 text-base font-medium text-foreground hover:border-primary",
                RING,
              )}
            >
              <Icon className="h-5 w-5 shrink-0 text-gold-dark dark:text-primary" aria-hidden="true" />
              {t(`types.${type}`)}
            </Link>
          </li>
        );
      })}
    </ul>
  );
}
