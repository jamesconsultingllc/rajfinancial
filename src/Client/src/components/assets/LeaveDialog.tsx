import { useTranslation } from "react-i18next";
import { useReturnFocus } from "@/hooks/use-return-focus";
import type { Blocker } from "react-router-dom";
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent,
  AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { cn } from "@/lib/utils";
import { OUTLINE_BUTTON, PRIMARY_BUTTON } from "./styles";

interface LeaveDialogProps {
  blocker: Blocker;
  /** Something that needs the person's attention once they stay, instead of where they were. */
  focusOnStay: () => HTMLElement | null;
}

export function LeaveDialog({ blocker, focusOnStay }: LeaveDialogProps) {
  const { t } = useTranslation("assets");
  const returnFocus = useReturnFocus();
  return (
    <AlertDialog
      open={blocker.state === "blocked"}
      onOpenChange={(open) => { if (!open && blocker.state === "blocked") blocker.reset(); }}
    >
      <AlertDialogContent
        {...returnFocus}
        onCloseAutoFocus={(event) => {
          const waiting = focusOnStay();
          if (!waiting) return returnFocus.onCloseAutoFocus(event);
          event.preventDefault();
          waiting.focus();
        }}
      >
        <AlertDialogHeader>
          <AlertDialogTitle>{t("editor.leave.title")}</AlertDialogTitle>
          <AlertDialogDescription className="text-foreground">{t("editor.leave.description")}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter className="gap-2">
          <AlertDialogCancel className={OUTLINE_BUTTON}>{t("editor.leave.stay")}</AlertDialogCancel>
          <AlertDialogAction
            className={cn("bg-primary hover:bg-primary/90", PRIMARY_BUTTON)}
            onClick={(event) => {
              // Closing the dialog itself would reset the blocker and cancel the navigation.
              event.preventDefault();
              blocker.proceed?.();
            }}
          >
            {t("editor.leave.leave")}
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
