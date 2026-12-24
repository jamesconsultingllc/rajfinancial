import { useTranslation } from "react-i18next";
import { Check } from "lucide-react";
import { ASSET_TYPE_LABELS, type AssetType } from "@/types/assets";

export type AssetFilter = AssetType | "All";

const VALUES: AssetFilter[] = ["All", ...(Object.keys(ASSET_TYPE_LABELS) as AssetType[])];

/** Native radios: one tab stop, arrow keys, and the chosen one is announced. */
export function TypeFilter({ value, onChange }: { value: AssetFilter; onChange: (value: AssetFilter) => void }) {
  const { t } = useTranslation("assets");
  return (
    <fieldset>
      <legend className="sr-only">{t("page.filterLabel")}</legend>
      <div className="flex flex-wrap gap-2">
        {VALUES.map((option) => (
          <label key={option} className="relative cursor-pointer">
            <input
              type="radio"
              name="asset-type-filter"
              className="peer sr-only"
              checked={value === option}
              onChange={() => onChange(option)}
            />
            <span
              className="inline-flex items-center gap-1 rounded-full border border-muted-foreground/80 bg-secondary px-3 py-1.5 text-sm font-medium text-foreground transition-colors peer-checked:border-primary peer-checked:bg-primary peer-checked:font-semibold dark:peer-checked:text-primary-foreground peer-focus-visible:outline-none peer-focus-visible:ring-2 peer-focus-visible:ring-gold-dark peer-focus-visible:ring-offset-2 peer-focus-visible:ring-offset-background dark:peer-focus-visible:ring-ring"
            >
              {value === option && <Check className="h-3.5 w-3.5" aria-hidden="true" />}
              {t(`filters.${option}`)}
            </span>
          </label>
        ))}
      </div>
    </fieldset>
  );
}
