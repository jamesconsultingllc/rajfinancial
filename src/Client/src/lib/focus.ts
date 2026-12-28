const pageHeading = () => document.querySelector<HTMLElement>("h1[tabindex]");

/**
 * Focuses `element`, or the page heading if it is gone. Should it be removed while it
 * still has the focus, for instance by a list read again, the heading takes over.
 */
export function focusOrHeading(element: HTMLElement | null | undefined) {
  const target = element?.isConnected ? element : pageHeading();
  if (!target) return false;
  target.focus();
  const watch = new MutationObserver(() => {
    if (target.isConnected) return;
    stop();
    if (document.activeElement === document.body) pageHeading()?.focus();
  });
  // Once the person is somewhere else, what happens here no longer matters.
  const stop = () => {
    watch.disconnect();
    document.removeEventListener("focusin", stop);
    document.removeEventListener("pointerdown", stop);
  };
  watch.observe(document.body, { childList: true, subtree: true });
  document.addEventListener("focusin", stop);
  document.addEventListener("pointerdown", stop);
  return true;
}
