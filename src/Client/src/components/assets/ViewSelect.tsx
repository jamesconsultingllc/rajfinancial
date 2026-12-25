import { useTranslation } from "react-i18next";
import { CONTROL, RING } from "./styles";

export type AssetView = "active" | "disposed" | "all";

const VIEWS: AssetView[] = ["active", "disposed", "all"];

export function ViewSelect({ value, onChange }: { value: AssetView; onChange: (value: AssetView) => void }) {
  const { t } = useTranslation("assets");
  return (
    <label className="flex items-center gap-2 text-sm font-medium text-foreground">
      {t("views.label")}
      <select
        value={value}
        onChange={(event) => onChange(event.target.value as AssetView)}
        className={`h-10 rounded-md border px-2 ${CONTROL} ${RING}`}
      >
        {VIEWS.map((view) => <option key={view} value={view}>{t(`views.${view}`)}</option>)}
      </select>
    </label>
  );
}
