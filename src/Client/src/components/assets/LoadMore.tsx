import { useTranslation } from "react-i18next";
import { Button } from "@/components/ui/button";
import { OUTLINE_BUTTON } from "./styles";

export function LoadMore({ loading, failed, onLoad }: { loading: boolean; failed: boolean; onLoad: () => void }) {
  const { t } = useTranslation("assets");
  return (
    <div className="flex flex-col items-center gap-2">
      {failed && <p role="alert" className="text-sm font-medium text-foreground">{t("list.moreFailed")}</p>}
      {/* aria-disabled, not disabled: focus stays here while the page is read. */}
      <Button type="button" variant="outline" className={`${OUTLINE_BUTTON} aria-disabled:opacity-50`}
        aria-disabled={loading || undefined} onClick={onLoad}>
        {t(loading ? "list.loadingMore" : "list.loadMore")}
      </Button>
    </div>
  );
}
