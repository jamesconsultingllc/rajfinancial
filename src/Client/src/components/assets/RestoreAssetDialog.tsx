import type { RefObject } from "react";
import { useTranslation } from "react-i18next";
import { toast } from "sonner";
import {
  AlertDialog, AlertDialogCancel, AlertDialogContent,
  AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { useReturnFocus } from "@/hooks/use-return-focus";
import { cn } from "@/lib/utils";
import { useRestoreAsset } from "@/services/asset-service";
import type { AssetDetailDto } from "@/types/assets";
import { DialogFailure } from "./DialogFailure";
import { type DisposalAsset, disposalFailure, isOutOfDate } from "./disposal";
import { DARK_TEXT, FOCUS, OUTLINE_BUTTON, PRIMARY_BUTTON } from "./styles";
import { useLoadLatest } from "./use-load-latest";

/** Says what restoring removes and asks first; open while there is an `asset`. */
export function RestoreAssetDialog({ asset, unsaved, onClose, onRestored, onLoadLatest, returnFocusTo }: {
  asset: DisposalAsset | null;
  unsaved?: boolean;
  onClose: () => void;
  /** Given the asset as the server now has it. */
  onRestored?: (saved: AssetDetailDto) => void;
  onLoadLatest?: () => Promise<boolean>;
  returnFocusTo?: RefObject<HTMLElement>;
}) {
  const { t } = useTranslation("assets");
  const restore = useRestoreAsset();
  const returnFocus = useReturnFocus(returnFocusTo);
  const outOfDate = isOutOfDate(restore.error);
  const { loading, loadFailed, loadLatest, reset } = useLoadLatest(onLoadLatest, close);
  const busy = restore.isPending || loading;

  function close() {
    reset();
    restore.reset();
    onClose();
  }

  function confirm() {
    if (!asset || busy) return;
    if (outOfDate) { loadLatest(); return; }
    restore.mutate({ id: asset.id, version: asset.version }, {
      onSuccess: (saved) => {
        toast.success(t("disposal.restored", { name: asset.name }));
        close();
        onRestored?.(saved);
      },
    });
  }

  return (
    <AlertDialog open={!!asset} onOpenChange={(open) => { if (!open && !busy) close(); }}>
      <AlertDialogContent {...returnFocus} className={DARK_TEXT}>
        <AlertDialogHeader>
          <AlertDialogTitle>{t("disposal.restoreTitle")}</AlertDialogTitle>
          <AlertDialogDescription className="text-foreground">
            {t("disposal.restoreDescription", { name: asset?.name })}{unsaved ? ` ${t("disposal.unsaved")}` : ""}
          </AlertDialogDescription>
        </AlertDialogHeader>
        <p role="status" className="text-sm text-foreground empty:sr-only">
          {restore.isPending ? t("disposal.restoring") : ""}
        </p>
        {restore.isError && (
          <DialogFailure message={t(loadFailed ? "errors.save.reloadFailed" : disposalFailure(restore.error), { name: asset?.name })} />
        )}
        <AlertDialogFooter>
          <AlertDialogCancel aria-disabled={busy || undefined} className={cn(OUTLINE_BUTTON, "aria-disabled:opacity-50")}>
            {t("disposal.cancel")}
          </AlertDialogCancel>
          <Button type="button" variant={outOfDate ? "outline" : "default"} onClick={confirm} aria-disabled={busy || undefined}
            className={cn("aria-disabled:opacity-50", outOfDate ? OUTLINE_BUTTON : PRIMARY_BUTTON, FOCUS)}>
            {t(outOfDate ? "deleteDialog.loadLatest" : "actions.restore")}
          </Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
