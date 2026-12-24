import type { RefObject } from "react";
import { useTranslation } from "react-i18next";
import { AlertCircle } from "lucide-react";
import { toast } from "sonner";
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent,
  AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { useReturnFocus } from "@/hooks/use-return-focus";
import { useDeleteAsset } from "@/services/asset-service";
import { cn } from "@/lib/utils";
import { FOCUS, OUTLINE_BUTTON } from "./styles";

/** Confirms and deletes `asset`; open while there is one. */
export function DeleteAssetDialog({ asset, onClose, onDeleted, returnFocusTo }: {
  asset: { id: string; name: string } | null;
  onClose: () => void;
  onDeleted?: () => void;
  /** Where focus goes on closing, when the control that opened the dialog is gone. */
  returnFocusTo?: RefObject<HTMLElement>;
}) {
  const { t } = useTranslation("assets");
  const deleteAsset = useDeleteAsset();
  const returnFocus = useReturnFocus(returnFocusTo);

  const deleting = deleteAsset.isPending;

  function close() {
    deleteAsset.reset();
    onClose();
  }

  function confirm() {
    if (!asset || deleting) return;
    deleteAsset.mutate(asset.id, {
      onSuccess: () => {
        toast.success(t("toast.deleted", { name: asset.name }));
        close();
        onDeleted?.();
      },
    });
  }

  return (
    // Escape and Cancel both arrive here; a delete already running cannot be taken back.
    <AlertDialog open={!!asset} onOpenChange={(open) => { if (!open && !deleting) close(); }}>
      <AlertDialogContent {...returnFocus}>
        <AlertDialogHeader>
          <AlertDialogTitle>{t("deleteDialog.title")}</AlertDialogTitle>
          <AlertDialogDescription className="text-foreground">
            {t("deleteDialog.description", { name: asset?.name })}
          </AlertDialogDescription>
        </AlertDialogHeader>
        <p role="status" className="text-sm text-foreground empty:sr-only">
          {deleting ? t("deleteDialog.progress", { name: asset?.name }) : ""}
        </p>
        {deleteAsset.isError && (
          <p role="alert" className="flex gap-1.5 text-sm font-medium text-foreground">
            <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-destructive" aria-hidden="true" />
            {t("deleteDialog.failed", { name: asset?.name })}
          </p>
        )}
        <AlertDialogFooter>
          <AlertDialogCancel aria-disabled={deleting || undefined} className={cn(OUTLINE_BUTTON, "aria-disabled:opacity-50")}>
            {t("deleteDialog.cancel")}
          </AlertDialogCancel>
          <AlertDialogAction asChild>
            <Button
              onClick={(event) => {
                event.preventDefault();
                confirm();
              }}
              className={cn("bg-destructive text-destructive-foreground hover:bg-destructive/90 aria-disabled:opacity-50", FOCUS)}
              aria-disabled={deleting || undefined}
            >
              {t(deleting ? "deleteDialog.deleting" : deleteAsset.isError ? "deleteDialog.retry" : "deleteDialog.confirm")}
            </Button>
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
