import { useTranslation } from "react-i18next";
import { Link, useLocation } from "react-router-dom";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";
import { listPath } from "./list-path";
import { OUTLINE_BUTTON, PRIMARY_BUTTON } from "./styles";

/**
 * Cancel and save, kept in view at the bottom of the window except on short
 * screens. The save button stays focusable while saving.
 */
export function FormActionBar({ dirty, saving, submitLabel }: {
  dirty: boolean;
  saving: boolean;
  submitLabel: string;
}) {
  const { t } = useTranslation("assets");
  const { search } = useLocation();
  return (
    <div className="sticky bottom-0 z-20 -mx-4 border-t border-border bg-card px-4 py-3 md:-mx-6 md:px-6 [@media(max-height:30rem)]:static">
      <div className="flex flex-wrap items-center justify-end gap-3">
        <p role="status" className="mr-auto text-sm text-foreground max-sm:w-full">
          {saving ? t("editor.saving") : dirty ? t("editor.unsaved") : ""}
        </p>
        <Button asChild variant="outline" className={cn("max-sm:flex-1", OUTLINE_BUTTON)}>
          <Link to={listPath(search)}>{t("editor.cancel")}</Link>
        </Button>
        <Button
          type="submit"
          variant="gold"
          aria-disabled={saving || undefined}
          className={cn("min-w-32 max-sm:flex-1", PRIMARY_BUTTON)}
        >
          {saving ? t("editor.saving") : submitLabel}
        </Button>
      </div>
    </div>
  );
}
