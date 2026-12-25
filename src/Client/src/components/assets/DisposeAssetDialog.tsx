import { type FormEvent, type ReactNode, type RefObject, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { format } from "date-fns";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import {
  Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Textarea } from "@/components/ui/textarea";
import { useReturnFocus } from "@/hooks/use-return-focus";
import { cn } from "@/lib/utils";
import { useDisposeAsset } from "@/services/asset-service";
import { ApiError } from "@/types/api";
import type { AssetDetailDto, DisposeAssetRequest } from "@/types/assets";
import { parseNumber } from "./asset-form-values";
import { DialogFailure } from "./DialogFailure";
import { type DisposalAsset, disposalFailure, isOutOfDate } from "./disposal";
import { CONTROL, DARK_TEXT, FOCUS, OUTLINE_BUTTON, PRIMARY_BUTTON } from "./styles";
import { useLoadLatest } from "./use-load-latest";

const MAX_AMOUNT = 1_000_000_000_000_000;
const MAX_NOTES = 2000;
const BEFORE_PURCHASE = "ASSET_DISPOSAL_BEFORE_PURCHASE";

type FieldName = "date" | "price" | "notes";
type Errors = Partial<Record<FieldName, string>>;
const EMPTY = { date: "", price: "", notes: "" };
const SERVER_FIELDS: Record<FieldName, string> = { date: "DisposalDate", price: "DisposalPrice", notes: "DisposalNotes" };

/** Asks when, for how much and why, then marks `asset` as sold or disposed; open while there is one. */
export function DisposeAssetDialog({ asset, unsaved, onClose, onDisposed, onLoadLatest, returnFocusTo }: {
  asset: DisposalAsset | null;
  /** The page behind has edits that reloading the asset will drop. */
  unsaved?: boolean;
  onClose: () => void;
  /** Given the asset as the server now has it. */
  onDisposed?: (saved: AssetDetailDto) => void;
  onLoadLatest?: () => Promise<boolean>;
  returnFocusTo?: RefObject<HTMLElement>;
}) {
  const { t } = useTranslation("assets");
  const dispose = useDisposeAsset();
  const returnFocus = useReturnFocus(returnFocusTo);
  const [values, setValues] = useState(EMPTY);
  const [errors, setErrors] = useState<Errors>({});
  const date = useRef<HTMLInputElement>(null);
  const price = useRef<HTMLInputElement>(null);
  const notes = useRef<HTMLTextAreaElement>(null);
  const outOfDate = isOutOfDate(dispose.error);
  const { loading, loadFailed, loadLatest, reset } = useLoadLatest(onLoadLatest, close);
  const busy = dispose.isPending || loading;

  function close() {
    setValues(EMPTY);
    setErrors({});
    reset();
    dispose.reset();
    onClose();
  }

  function show(problems: Errors) {
    setErrors(problems);
    const first = (["date", "price", "notes"] as const).find((name) => problems[name]);
    if (first) ({ date, price, notes })[first].current?.focus();
    return !first;
  }

  function check(): Errors {
    const problems: Errors = {};
    const amount = parseNumber(values.price);
    if (!values.date) problems.date = t("disposal.dateRequired");
    else if (values.date < "1000-01-01") problems.date = t("disposal.dateInvalid");
    else if (values.date > format(new Date(), "yyyy-MM-dd")) problems.date = t("disposal.dateInFuture");
    else if (asset?.purchaseDate && values.date < asset.purchaseDate.slice(0, 10)) problems.date = t("disposal.beforePurchase");
    if (amount !== undefined && !(amount >= 0)) problems.price = t("disposal.priceInvalid");
    else if (amount !== undefined && amount > MAX_AMOUNT) problems.price = t("disposal.priceTooHigh");
    if (values.notes.length > MAX_NOTES) problems.notes = t("disposal.notesTooLong");
    return problems;
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (!asset || busy) return;
    // Sending again would use the same old version.
    if (outOfDate) { loadLatest(); return; }
    if (!show(check())) return;
    const data: DisposeAssetRequest = {
      disposalDate: `${values.date}T00:00:00Z`,
      disposalPrice: parseNumber(values.price),
      disposalNotes: values.notes.trim() || undefined,
    };
    dispose.mutate({ id: asset.id, data, version: asset.version }, {
      onSuccess: (saved) => {
        toast.success(t("disposal.disposed", { name: asset.name }));
        close();
        onDisposed?.(saved);
      },
      onError: (error) => {
        if (!(error instanceof ApiError) || error.status !== 400) return;
        const problems: Errors = {};
        for (const name of ["date", "price", "notes"] as const) {
          const [message] = error.details?.[SERVER_FIELDS[name]] ?? [];
          if (message) problems[name] = message;
        }
        if (error.code === BEFORE_PURCHASE) problems.date = t("disposal.beforePurchase");
        show(problems);
      },
    });
  }

  const set = (name: FieldName) => (event: { target: { value: string } }) => {
    setValues((current) => ({ ...current, [name]: event.target.value }));
    setErrors((current) => ({ ...current, [name]: undefined }));
    // What was refused is being corrected; the refusal no longer says anything.
    if (dispose.error instanceof ApiError && dispose.error.status === 400) dispose.reset();
  };
  const control = (name: FieldName) => ({
    id: `dispose-${name}`,
    value: values[name],
    onChange: set(name),
    readOnly: busy,
    "aria-invalid": !!errors[name] || undefined,
    "aria-describedby": errors[name] ? `dispose-${name}-error` : undefined,
    className: cn(CONTROL, errors[name] && "border-destructive"),
  });
  const field = (name: FieldName, label: string, input: ReactNode) => (
    <div className="space-y-1.5">
      <Label htmlFor={`dispose-${name}`}>{label}</Label>
      {input}
      {errors[name] && <p id={`dispose-${name}-error`} className="text-sm font-medium text-foreground">{errors[name]}</p>}
    </div>
  );
  // A refusal of one field is shown there; anything else is said above the buttons.
  const general = dispose.isError && !Object.values(errors).some(Boolean);

  return (
    <Dialog open={!!asset} onOpenChange={(open) => { if (!open && !busy) close(); }}>
      <DialogContent {...returnFocus} className={cn("max-h-[90vh] overflow-y-auto", DARK_TEXT)}>
        <DialogHeader>
          <DialogTitle>{t("actions.dispose")}</DialogTitle>
          <DialogDescription className="text-foreground">
            {t("disposal.description", { name: asset?.name })}{unsaved ? ` ${t("disposal.unsaved")}` : ""}
          </DialogDescription>
        </DialogHeader>
        <form noValidate onSubmit={submit} className="space-y-4">
          {field("date", t("disposal.date"),
            <Input ref={date} type="date" required {...control("date")}
              className={cn(control("date").className, "[color-scheme:light] dark:[color-scheme:dark]")} />)}
          {field("price", t("disposal.price"), <Input ref={price} inputMode="decimal" {...control("price")} />)}
          {field("notes", t("disposal.notes"), <Textarea ref={notes} rows={3} {...control("notes")} />)}
          <p role="status" className="text-sm text-foreground empty:sr-only">
            {dispose.isPending ? t("disposal.saving") : ""}
          </p>
          {general && (
            <DialogFailure message={t(loadFailed ? "errors.save.reloadFailed" : disposalFailure(dispose.error), { name: asset?.name })} />
          )}
          <DialogFooter className="gap-2 sm:gap-0">
            <Button type="button" variant="outline" className={cn(OUTLINE_BUTTON, "aria-disabled:opacity-50")}
              aria-disabled={busy || undefined} onClick={() => { if (!busy) close(); }}>
              {t("disposal.cancel")}
            </Button>
            {/* One element throughout, so focus stays on it when its job changes. */}
            <Button type="submit" variant={outOfDate ? "outline" : "default"} aria-disabled={busy || undefined}
              className={cn("aria-disabled:opacity-50", outOfDate ? OUTLINE_BUTTON : PRIMARY_BUTTON, FOCUS)}>
              {t(outOfDate ? "deleteDialog.loadLatest" : "actions.dispose")}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
