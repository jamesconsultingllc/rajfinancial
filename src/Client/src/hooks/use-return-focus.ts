import { type RefObject, useRef } from "react";
import { focusOrHeading } from "@/lib/focus";

/**
 * For a dialog opened from state rather than a `DialogTrigger`, which would
 * otherwise drop focus on the document when it closes. Spread on the content.
 */
export function useReturnFocus(target?: RefObject<HTMLElement>) {
  const previous = useRef<HTMLElement | null>(null);
  return {
    onOpenAutoFocus: () => {
      previous.current = document.activeElement as HTMLElement | null;
    },
    onCloseAutoFocus: (event: Event) => {
      if (focusOrHeading(target?.current ?? previous.current)) event.preventDefault();
    },
  };
}
