import { useTranslation } from "react-i18next";
import { toast } from "sonner";
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent,
  AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { useDeleteAsset } from "@/services/asset-service";

/** Confirms and deletes `asset`; open while there is one. */
export function DeleteAssetDialog({ asset, onClose, onDeleted }: {
  asset: { id: string; name: string } | null;
  onClose: () => void;
  onDeleted?: () => void;
}) {
  const { t } = useTranslation("assets");
  const deleteAsset = useDeleteAsset();

  function confirm() {
    if (!asset) return;
    deleteAsset.mutate(asset.id, {
      onSuccess: () => {
        toast.success(t("toast.deleted", { name: asset.name }));
        onClose();
        onDeleted?.();
      },
      onError: () => toast.error(t("toast.deleteFailed")),
    });
  }

  return (
    <AlertDialog open={!!asset} onOpenChange={(open) => { if (!open) onClose(); }}>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>{t("deleteDialog.title")}</AlertDialogTitle>
          <AlertDialogDescription>
            {t("deleteDialog.description", { name: asset?.name })}
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>{t("deleteDialog.cancel")}</AlertDialogCancel>
          <AlertDialogAction asChild>
            <Button
              onClick={(event) => {
                event.preventDefault();
                confirm();
              }}
              className="bg-destructive text-destructive-foreground hover:bg-destructive/90"
              disabled={deleteAsset.isPending}
            >
              {deleteAsset.isPending ? t("deleteDialog.deleting") : t("deleteDialog.confirm")}
            </Button>
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
