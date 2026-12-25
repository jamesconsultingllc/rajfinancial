import { type ReactNode, useId } from "react";
import { ChevronDown } from "lucide-react";
import { cn } from "@/lib/utils";
import { FOCUS } from "./styles";

const FIELD_GRID = "grid grid-cols-1 gap-x-4 gap-y-5 sm:grid-cols-2 lg:grid-cols-12";

interface AssetFormSectionProps {
  title: string;
  note?: string;
  /** `false` for content that is not a set of fields. */
  grid?: boolean;
  /** When given, the section has a button that shows and hides its content. */
  disclosure?: { open: boolean; onToggle: () => void };
  children: ReactNode;
}

export function AssetFormSection({ title, note, grid = true, disclosure, children }: AssetFormSectionProps) {
  const id = useId();
  const contentId = `${id}-content`;
  const open = disclosure?.open ?? true;

  return (
    <section
      aria-labelledby={id}
      className={cn(
        "grid gap-x-10 gap-y-4 border-t border-border px-4 first:border-t-0 md:px-6",
        open ? "py-6 xl:grid-cols-[13rem_minmax(0,1fr)]" : "py-4",
      )}
    >
      <div>
        <h2 id={id} className="text-base font-bold leading-6 text-foreground">
          {disclosure ? (
            <button
              type="button"
              aria-expanded={open}
              aria-controls={contentId}
              onClick={disclosure.onToggle}
              className={cn(
                "inline-flex min-h-8 items-center gap-2 rounded-sm text-left font-bold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:ring-offset-card",
                FOCUS,
              )}
            >
              {title}
              <ChevronDown className={cn("h-4 w-4 shrink-0", open && "rotate-180")} aria-hidden="true" />
            </button>
          ) : title}
        </h2>
        {note && <p className="mt-1 max-w-prose text-sm text-foreground">{note}</p>}
      </div>
      <div id={contentId} hidden={!open} className={cn(open && grid && FIELD_GRID, "min-w-0")}>
        {open && children}
      </div>
    </section>
  );
}
