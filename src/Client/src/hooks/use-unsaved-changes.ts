import { useEffect, useRef } from "react";
import { useBlocker } from "react-router-dom";

/**
 * Holds in-app navigation, and asks the browser to warn before closing or
 * reloading, while `dirty`. `allowNext` lets the next navigation through, for
 * leaving after a save or changing the address of the same form.
 */
export function useUnsavedChanges(dirty: boolean) {
  const allowed = useRef(false);
  const blocker = useBlocker(() => {
    if (allowed.current) {
      allowed.current = false;
      return false;
    }
    return dirty;
  });

  useEffect(() => {
    if (!dirty) return;
    const warn = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = "";
    };
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);

  return { blocker, allowNext: () => { allowed.current = true; } };
}
