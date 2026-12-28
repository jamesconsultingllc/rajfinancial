/** One labelled field of the asset form: the label, help, control, unit and error. */
import { type SyntheticEvent, useContext, useState } from "react";
import { useController, useFormContext } from "react-hook-form";
import { useTranslation } from "react-i18next";
import { AlertCircle, CalendarIcon } from "lucide-react";
import { format, parseISO } from "date-fns";
import { cn } from "@/lib/utils";
import { Label } from "@/components/ui/label";
import { Input } from "@/components/ui/input";
import { Textarea } from "@/components/ui/textarea";
import { Calendar } from "@/components/ui/calendar";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { FieldInfo } from "@/components/ui/field-info";
import { formatNumber, parseDate, parseNumber } from "./asset-form-values";
import { SPAN, type FieldWidth } from "./asset-form-layout";
import type { AssetFormValues } from "./asset-form-schema";
import { fieldId, FormLockContext, useMessage } from "./field-utils";
import { MENU_ITEM, CONTROL, FOCUS } from "./styles";

/** The list item that empties an optional choice; a list item cannot have an empty value. */
const NO_CHOICE = "__none";

export interface AssetFieldProps {
  /** Path of the value in the form, e.g. `details.Vehicle.make`. */
  path: string;
  /** Key in the `fields` namespace; defaults to the last part of the path. */
  name?: string;
  width: FieldWidth;
  kind?: "text" | "number" | "money" | "date" | "select" | "textarea";
  required?: boolean;
  helpKey?: string;
  unit?: "sqft" | "acres" | "percent" | "months";
  grouped?: boolean;
  options?: { value: string; label: string }[];
  note?: string;
  onSelected?: (value: string) => void;
}

export function AssetField({
  path, name = path.slice(path.lastIndexOf(".") + 1), width, kind = "text",
  required, helpKey, unit, grouped, options, note, onSelected,
}: AssetFieldProps) {
  const { t } = useTranslation("assets");
  const message = useMessage();
  const { control } = useFormContext<AssetFormValues>();
  const { field, fieldState } = useController({ control, name: path as "name" });
  const value = (field.value as string | undefined) ?? "";
  const locked = useContext(FormLockContext);
  // Refuses to open a list without disabling the control, which would drop focus.
  const hold = (event: SyntheticEvent) => {
    if (locked) event.preventDefault();
  };

  const id = fieldId(path);
  const label = t(`fields.${name}`);
  // "Lot size" reads as "About lot size", but "VIN" stays in capitals.
  const inSentence = /^.[a-z]/.test(label) ? label[0].toLowerCase() + label.slice(1) : label;
  const error = fieldState.error?.message;
  const spokenUnit = kind === "money" ? "usd" : unit;
  const describedBy = [
    spokenUnit && `${id}-unit`,
    note && `${id}-note`,
    error && `${id}-error`,
  ].filter(Boolean).join(" ") || undefined;
  const aria = {
    id,
    "aria-required": required || undefined,
    "aria-invalid": error ? true : undefined,
    "aria-describedby": describedBy,
  };
  const classes = cn(CONTROL, error && "border-2 border-destructive");

  /** Adds thousands separators once a number is typed in full. */
  function tidy() {
    if (!locked && (kind === "money" || grouped)) {
      const number = parseNumber(value);
      if (number !== undefined && number >= 0) {
        const next = formatNumber(number, kind === "money" ? "money" : "grouped");
        if (next !== value) field.onChange(next);
      }
    }
    field.onBlur();
  }

  return (
    <div className={cn("min-w-0", SPAN[width])}>
      <div className="mb-1.5 flex min-h-6 items-center gap-1">
        <Label htmlFor={id} id={`${id}-label`} className="text-sm font-medium text-foreground">
          {label}
          {required && <span aria-hidden="true"> *</span>}
        </Label>
        {helpKey && <FieldInfo textKey={helpKey} label={t("editor.about", { field: inSentence })} />}
      </div>

      {kind === "select" ? (
        <Select
          value={value}
          // Radix reports "" while it syncs its hidden native select; that is not a choice.
          onValueChange={(next) => {
            if (!next || locked) return;
            if (next === NO_CHOICE) return field.onChange("");
            field.onChange(next);
            onSelected?.(next);
          }}
        >
          <SelectTrigger
            {...aria}
            ref={field.ref}
            onBlur={field.onBlur}
            aria-disabled={locked || undefined}
            onPointerDown={hold}
            onClick={hold}
            onKeyDown={(event) => {
              if (event.key !== "Tab") hold(event);
            }}
            aria-labelledby={`${id}-label ${id}`}
            className={cn(classes, "text-left [&>svg]:shrink-0 [&>svg]:opacity-100")}
          >
            <SelectValue placeholder={t("editor.selectPlaceholder")} />
          </SelectTrigger>
          <SelectContent>
            {!required && path.startsWith("details.") && value && (
              <SelectItem value={NO_CHOICE} className={MENU_ITEM}>{t("editor.noChoice")}</SelectItem>
            )}
            {options?.map((option) => (
              <SelectItem key={option.value} value={option.value} className={MENU_ITEM}>{option.label}</SelectItem>
            ))}
          </SelectContent>
        </Select>
      ) : kind === "textarea" ? (
        <Textarea {...aria} {...field} value={value} rows={3} readOnly={locked} className={classes} />
      ) : (
        <div className="relative">
          {kind === "money" && (
            <span aria-hidden="true" className="absolute left-3 top-1/2 -translate-y-1/2 text-base text-foreground md:text-sm">
              {t("units.usd")}
            </span>
          )}
          <Input
            {...aria}
            {...field}
            value={value}
            readOnly={locked}
            onBlur={tidy}
            type="text"
            autoComplete="off"
            inputMode={kind === "money" || kind === "number" ? "decimal" : undefined}
            placeholder={kind === "date" ? t("editor.dateFormat") : undefined}
            className={cn(
              classes,
              kind === "money" && "pl-7",
              (kind === "date" || unit) && "pr-10",
              (unit === "sqft" || unit === "acres" || unit === "months") && "pr-16",
              kind === "date" && "placeholder:text-foreground placeholder:opacity-80",
            )}
          />
          {unit && (
            <span aria-hidden="true" className="absolute right-3 top-1/2 -translate-y-1/2 text-sm text-foreground">
              {t(`units.${unit}`)}
            </span>
          )}
          {kind === "date" && (
            <CalendarButton value={value} locked={locked} label={t("editor.chooseDate", { field: inSentence })} onChoose={field.onChange} />
          )}
        </div>
      )}

      {spokenUnit && <span id={`${id}-unit`} className="sr-only">{t(`units.spoken.${spokenUnit}`)}</span>}
      {note && <p id={`${id}-note`} className="mt-1.5 text-sm text-foreground">{note}</p>}
      {error && (
        <p id={`${id}-error`} className="mt-1.5 flex gap-1.5 text-sm font-medium text-foreground">
          <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-destructive" aria-hidden="true" />
          {message(error)}
        </p>
      )}
    </div>
  );
}

function CalendarButton({ value, locked, label, onChoose }: {
  value: string;
  locked: boolean;
  label: string;
  onChoose: (text: string) => void;
}) {
  const [open, setOpen] = useState(false);
  const iso = parseDate(value);
  const selected = iso ? parseISO(iso) : undefined;

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <button
          type="button"
          aria-label={label}
          aria-disabled={locked || undefined}
          onClick={(event) => {
            if (locked) event.preventDefault();
          }}
          className={cn(
            "absolute right-1 top-1/2 inline-flex h-8 w-8 -translate-y-1/2 items-center justify-center rounded-md text-foreground focus-visible:outline-none focus-visible:ring-2",
            FOCUS,
          )}
        >
          <CalendarIcon className="h-4 w-4" aria-hidden="true" />
        </button>
      </PopoverTrigger>
      <PopoverContent className="w-auto p-0" align="end" aria-label={label}>
        <Calendar
          mode="single"
          selected={selected}
          defaultMonth={selected}
          showOutsideDays={false}
          initialFocus
          classNames={{
            head_cell: "text-foreground rounded-md w-9 font-normal text-[0.8rem]",
            nav_button: "h-7 w-7 inline-flex items-center justify-center rounded-md border border-muted-foreground/80 bg-transparent p-0",
          }}
          onSelect={(date) => {
            if (date) onChoose(format(date, "MM/dd/yyyy"));
            setOpen(false);
          }}
        />
      </PopoverContent>
    </Popover>
  );
}
