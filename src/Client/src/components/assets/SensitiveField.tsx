/**
 * A protected number. A stored one is shown masked, as text, and stays unless the
 * person chooses to replace or remove it.
 */
import { useContext, useEffect, useRef } from "react";
import { useFormContext, useWatch } from "react-hook-form";
import { useTranslation } from "react-i18next";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";
import type { SensitiveName, SensitiveValueDto } from "@/types/assets";
import { AssetField, type AssetFieldProps } from "./AssetField";
import { SPAN } from "./asset-form-layout";
import type { AssetFormValues } from "./asset-form-schema";
import { fieldId, FormLockContext } from "./field-utils";
import { OUTLINE_BUTTON } from "./styles";

const BUTTON = cn(OUTLINE_BUTTON, "aria-disabled:opacity-50");

interface SensitiveFieldProps extends Pick<AssetFieldProps, "width" | "required" | "helpKey"> {
  field: SensitiveName;
  /** Key in the `fields` namespace. */
  name: string;
  stored?: SensitiveValueDto;
}

export function SensitiveField({ field, name, stored, width, required, helpKey }: SensitiveFieldProps) {
  const { t } = useTranslation("assets");
  const { control, setValue, clearErrors } = useFormContext<AssetFormValues>();
  const op = useWatch({ control, name: `sensitive.${field}.op` });
  const path = `sensitive.${field}.value`;
  const id = fieldId(path);
  const replaceButton = useRef<HTMLButtonElement>(null);
  const keepButton = useRef<HTMLButtonElement>(null);
  const previous = useRef(op);
  // As for the fields: the buttons keep focus but do nothing while a save is pending.
  const locked = useContext(FormLockContext);

  // The control that was used is gone, so focus moves to what took its place.
  useEffect(() => {
    if (previous.current === op) return;
    previous.current = op;
    if (op === "replace") document.getElementById(id)?.focus();
    else if (op === "clear") keepButton.current?.focus();
    else replaceButton.current?.focus();
  }, [op, id]);

  function choose(next: "keep" | "replace" | "clear") {
    if (locked) return;
    clearErrors(`sensitive.${field}.value`);
    setValue(`sensitive.${field}`, { op: next, value: "" }, { shouldDirty: true });
  }

  const input = <AssetField path={path} name={name} width={width} required={required} helpKey={helpKey} />;
  if (!stored?.hasValue) return input;

  const keep = (
    <Button ref={keepButton} type="button" variant="outline" size="sm" className={cn(BUTTON, "mt-2")} aria-disabled={locked || undefined} onClick={() => choose("keep")}>
      {t("sensitive.keep")}
    </Button>
  );

  if (op === "replace") {
    return (
      <div className={cn("min-w-0", SPAN[width])}>
        <AssetField path={path} name={name} width={12} required={required} helpKey={helpKey} />
        {keep}
      </div>
    );
  }

  const labelId = `${id}-label`;
  const suffix = stored.masked?.replace(/^[^\p{L}\p{N}-]+/u, "");

  return (
    <div role="group" aria-labelledby={labelId} className={cn("min-w-0", SPAN[width])}>
      <p id={labelId} className="mb-1.5 flex min-h-6 items-center text-sm font-medium text-foreground">
        {t(`fields.${name}`)}
      </p>
      {op === "clear" ? (
        <>
          <p className="text-sm text-foreground">{t("sensitive.willRemove")}</p>
          {keep}
        </>
      ) : (
        <div className="flex min-h-10 flex-wrap items-center gap-2">
          <p className="w-full text-sm text-foreground">
            {suffix ? t("sensitive.endingIn", { suffix }) : t("sensitive.saved")}
          </p>
          <Button ref={replaceButton} type="button" variant="outline" size="sm" className={BUTTON}
            aria-describedby={labelId} aria-disabled={locked || undefined} onClick={() => choose("replace")}>
            {t("sensitive.replace")}
          </Button>
          <Button type="button" variant="outline" size="sm" className={BUTTON}
            aria-describedby={labelId} aria-disabled={locked || undefined} onClick={() => choose("clear")}>
            {t("sensitive.remove")}
          </Button>
        </div>
      )}
    </div>
  );
}
