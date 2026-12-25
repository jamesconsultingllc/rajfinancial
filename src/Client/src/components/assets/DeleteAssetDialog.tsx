import type { RefObject } from "react";
import { useTranslation } from "react-i18next";
import { AlertCircle } from "lucide-react";
import { toast } from "sonner";
import {
  AlertDialog, AlertDialogCancel, AlertDialogContent,
  AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { useReturnFocus } from "@/hooks/use-return-focus";
import { useDeleteAsset } from "@/services/asset-service";
import { cn } from "@/lib/utils";
import { BENEFICIARIES_AVAILABLE } from "./features";
import { isAssetStale } from "./asset-form-mapping";
import { useLoadLatest } from "./use-load-latest";
import { DARK_TEXT, DESTRUCTIVE_BUTTON, FOCUS, OUTLINE_BUTTON } from "./styles";

/** Confirms and deletes `asset`; open while there is one. */
export function DeleteAssetDialog({ asset, onClose, onDeleted, onLoadLatest, returnFocusTo }: {
  asset: { id: string; name: string; version: string } | null;
  onClose: () => void;
  onDeleted?: () => void;
  /** Shows the asset as it is now, after it was found to have changed; false if it could not be read. */
  onLoadLatest?: () => Promise<boolean>;
  /** Where focus goes on closing, when the control that opened the dialog is gone. */
  returnFocusTo?: RefObject<HTMLElement>;
}) {
  const { t } = useTranslation("assets");
  const deleteAsset = useDeleteAsset();
  const returnFocus = useReturnFocus(returnFocusTo);

  const deleting = deleteAsset.isPending;
  const stale = isAssetStale(deleteAsset.error);
  const { loading, loadFailed, loadLatest, reset } = useLoadLatest(onLoadLatest, close);
  const busy = deleting || loading;

  function close() {
    reset();
    deleteAsset.reset();
    onClose();
  }

  function confirm() {
    if (!asset || busy) return;
    deleteAsset.mutate({ id: asset.id, version: asset.version }, {
      onSuccess: () => {
        toast.success(t("toast.deleted", { name: asset.name }));
        close();
        onDeleted?.();
      },
    });
  }

  return (
    // Escape and Cancel both arrive here; a delete already running cannot be taken back.
    <AlertDialog open={!!asset} onOpenChange={(open) => { if (!open && !busy) close(); }}>
      <AlertDialogContent {...returnFocus} className={DARK_TEXT}>
        <AlertDialogHeader>
          <AlertDialogTitle>{t("deleteDialog.title")}</AlertDialogTitle>
          <AlertDialogDescription className="text-foreground">
            {t("deleteDialog.description", { name: asset?.name })}
            {BENEFICIARIES_AVAILABLE && ` ${t("deleteDialog.assignments")}`}
          </AlertDialogDescription>
        </AlertDialogHeader>
        <p role="status" className="text-sm text-foreground empty:sr-only">
          {deleting ? t("deleteDialog.progress", { name: asset?.name }) : ""}
        </p>
        {deleteAsset.isError && (
          <p role="alert" className="flex gap-1.5 text-sm font-medium text-foreground">
            <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-destructive" aria-hidden="true" />
            {t(loadFailed ? "errors.save.reloadFailed" : stale ? "deleteDialog.stale" : "deleteDialog.failed", { name: asset?.name })}
          </p>
        )}
        <AlertDialogFooter>
          <AlertDialogCancel aria-disabled={busy || undefined} className={cn(OUTLINE_BUTTON, "aria-disabled:opacity-50")}>
            {t("deleteDialog.cancel")}
          </AlertDialogCancel>
          {/* A plain button: the action wrapper would close the dialog, and lay its own colors over these. */}
          <Button
            variant={stale ? "outline" : "default"}
            onClick={(event) => {
              event.preventDefault();
              // Deleting again would send the same old version.
              if (stale) loadLatest();
              else confirm();
            }}
            className={cn(stale
              ? cn(OUTLINE_BUTTON, "aria-disabled:opacity-50")
              : DESTRUCTIVE_BUTTON, FOCUS)}
            aria-disabled={busy || undefined}
          >
            {t(stale ? "deleteDialog.loadLatest"
              : deleting ? "deleteDialog.deleting" : deleteAsset.isError ? "deleteDialog.retry" : "deleteDialog.confirm")}
          </Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
