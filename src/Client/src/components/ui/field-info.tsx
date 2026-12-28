/**
 * Contextual help for form fields.
 *
 * @description Renders a small HelpCircle button that opens explanatory text
 * on click, tap or Enter. A popover rather than a tooltip, so that it works on
 * touch screens. Sits beside a form label, not inside it.
 *
 * Uses i18next to resolve the help text from translation keys.
 * Accessible: button and popover share a name, 44x44 min touch target.
 *
 * @example
 * <FieldInfo textKey="help.Vehicle.vin" ns="assets" />
 */
import { useTranslation } from "react-i18next";
import { HelpCircle } from "lucide-react";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";

interface FieldInfoProps {
  /** Translation key for the help text (e.g., "help.Vehicle.vin") */
  textKey: string;
  /** i18next namespace (defaults to "assets") */
  ns?: string;
  /** Accessible name; say which field the help is about */
  label?: string;
}

export function FieldInfo({ textKey, ns = "assets", label = "More info" }: FieldInfoProps) {
  const { t } = useTranslation(ns);
  const text = t(textKey);

  // Don't render if the key resolves to itself (missing translation)
  if (text === textKey) {
    return null;
  }

  return (
    <Popover>
      <PopoverTrigger asChild>
        <button
          type="button"
          className="group inline-flex items-center justify-center -m-2.5 min-w-[44px] min-h-[44px] shrink-0 rounded-full focus:outline-none"
          aria-label={label}
        >
          {/* The ring is on the icon so that nothing around the button covers it. */}
          <span className="inline-flex h-6 w-6 items-center justify-center rounded-full group-focus-visible:ring-2 group-focus-visible:ring-gold-dark dark:group-focus-visible:ring-ring">
            <HelpCircle className="h-4 w-4 text-foreground" aria-hidden="true" />
          </span>
        </button>
      </PopoverTrigger>
      <PopoverContent side="top" aria-label={label} className="w-auto max-w-xs text-sm">
        {text}
      </PopoverContent>
    </Popover>
  );
}
