import { useId, useLayoutEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import * as Menu from "@radix-ui/react-dropdown-menu";
import { Check, ChevronDown } from "lucide-react";
import { DropdownMenuContent, DropdownMenuSeparator } from "@/components/ui/dropdown-menu";
import { cn } from "@/lib/utils";
import { ASSET_TYPE_LABELS, type AssetType } from "@/types/assets";
import { CONTROL, RING } from "./styles";

/** Every type, in the order the list offers them. */
export const CATEGORIES = Object.keys(ASSET_TYPE_LABELS) as AssetType[];

function Choice({ label, checked, onChange, className }: {
  label: string; checked: boolean; onChange: (checked: boolean) => void; className?: string;
}) {
  return (
    <Menu.CheckboxItem
      checked={checked}
      onCheckedChange={onChange}
      // The menu stays open for further choices.
      onSelect={(event) => event.preventDefault()}
      className={cn(
        "group flex min-h-9 cursor-default select-none items-center gap-3 rounded-md px-2 text-sm font-medium text-foreground outline-none data-[highlighted]:bg-secondary data-[highlighted]:ring-2 data-[highlighted]:ring-inset data-[highlighted]:ring-gold-dark dark:data-[highlighted]:ring-ring",
        className,
      )}
    >
      <span aria-hidden="true"
        className="flex h-[18px] w-[18px] shrink-0 items-center justify-center rounded border border-muted-foreground/80 group-data-[state=checked]:border-gold-dark group-data-[state=checked]:bg-gold-dark dark:group-data-[state=checked]:border-primary dark:group-data-[state=checked]:bg-primary">
        <Menu.ItemIndicator><Check className="h-3.5 w-3.5 text-primary-foreground" /></Menu.ItemIndicator>
      </span>
      {label}
    </Menu.CheckboxItem>
  );
}

const TABBABLE = 'a[href], button, input, select, textarea, [tabindex]';

/** What Tab, or Shift+Tab, would reach from the element. */
function beside(element: HTMLElement, back: boolean) {
  const all = [...document.querySelectorAll<HTMLElement>(TABBABLE)].filter((each) =>
    each === element || (each.tabIndex >= 0 && !each.matches(":disabled, [data-radix-focus-guard]")
      && !each.closest('[inert], [hidden], [role="menu"]') && each.checkVisibility?.() !== false));
  return all[all.indexOf(element) + (back ? -1 : 1)] ?? element;
}

/** Whether the text fits its box; followed as the box changes size. */
function useFits(text: string) {
  const box = useRef<HTMLSpanElement>(null);
  const measure = useRef<HTMLSpanElement>(null);
  const [fits, setFits] = useState(true);
  useLayoutEffect(() => {
    const check = () => {
      if (box.current && measure.current) setFits(measure.current.scrollWidth <= box.current.clientWidth);
    };
    check();
    if (typeof ResizeObserver === "undefined" || !box.current) return;
    const observer = new ResizeObserver(check);
    observer.observe(box.current);
    return () => observer.disconnect();
  }, [text]);
  return { box, measure, fits };
}

/**
 * Which categories the list shows; none chosen means all of them. A menu of checkboxes: its button
 * names the choice, or says how many there are when the names do not fit.
 */
export function CategoryFilter({ value, onChange }: { value: AssetType[]; onChange: (value: AssetType[]) => void }) {
  const { t } = useTranslation("assets");
  const id = useId();
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  // Set when Tab closed the menu: focus then goes on, not back to the button.
  const tabbed = useRef<"on" | "back">();
  const names = value.map((type) => t(`filters.${type}`)).join(", ");
  const { box, measure, fits } = useFits(names);
  const collapsed = value.length > 0 && !fits;
  const text = value.length === 0 ? t("categories.all")
    : collapsed ? t("categories.count", { count: value.length }) : names;
  const choose = (type: AssetType, checked: boolean) =>
    onChange(CATEGORIES.filter((each) => (each === type ? checked : value.includes(each))));

  return (
    <div className="flex w-full items-center gap-2 text-sm font-medium text-foreground sm:w-auto">
      <span id={`${id}-label`}>{t("categories.label")}</span>
      {/* Not modal: the list behind changes with each choice, and is not hidden from anyone. */}
      <Menu.Root modal={false} open={open} onOpenChange={setOpen}>
        <Menu.Trigger
          id={`${id}-button`}
          ref={button}
          aria-labelledby={`${id}-label ${id}-value`}
          aria-describedby={collapsed ? `${id}-names` : undefined}
          className={cn("relative flex h-10 min-w-0 flex-1 items-center gap-2 rounded-md border px-3 sm:w-56 sm:flex-none", CONTROL, RING)}
        >
          <span ref={box} className="relative min-w-0 flex-1 overflow-hidden text-left">
            <span id={`${id}-value`} className="block truncate">{text}</span>
            <span ref={measure} aria-hidden="true" className="invisible absolute left-0 top-0 whitespace-nowrap">{names}</span>
          </span>
          <ChevronDown className="h-4 w-4 shrink-0" aria-hidden="true" />
        </Menu.Trigger>
        {collapsed && <span id={`${id}-names`} className="sr-only">{names}</span>}
        <DropdownMenuContent align="end" collisionPadding={8}
          onKeyDown={(event) => {
            if (event.key !== "Tab") return;
            event.preventDefault();
            tabbed.current = event.shiftKey ? "back" : "on";
            setOpen(false);
          }}
          onCloseAutoFocus={(event) => {
            const way = tabbed.current;
            tabbed.current = undefined;
            if (!way || !button.current) return;
            event.preventDefault();
            beside(button.current, way === "back").focus();
          }}
          className="max-h-[var(--radix-dropdown-menu-content-available-height)] w-64 overflow-y-auto">
          <Choice label={t("categories.all")} checked={value.length === 0} onChange={() => onChange([])}
            className="font-bold" />
          <DropdownMenuSeparator />
          {CATEGORIES.map((type) => (
            <Choice key={type} label={t(`filters.${type}`)} checked={value.includes(type)}
              onChange={(checked) => choose(type, checked)} />
          ))}
        </DropdownMenuContent>
      </Menu.Root>
    </div>
  );
}
