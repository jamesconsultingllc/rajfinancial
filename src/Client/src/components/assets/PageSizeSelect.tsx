import { useTranslation } from "react-i18next";
import { PAGE_SIZES } from "./page-size";
import { CONTROL, RING } from "./styles";

export function PageSizeSelect({ value, onChange }: { value: number; onChange: (size: number) => void }) {
  const { t } = useTranslation("assets");
  return (
    <label className="flex items-center gap-2 text-sm font-medium text-foreground">
      {t("list.perPage")}
      <select
        value={value}
        onChange={(event) => onChange(Number(event.target.value))}
        className={`h-10 rounded-md border px-2 ${CONTROL} ${RING}`}
      >
        {PAGE_SIZES.map((size) => <option key={size} value={size}>{size}</option>)}
      </select>
    </label>
  );
}
