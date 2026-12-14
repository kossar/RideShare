import { useEffect, useRef } from "react";

/**
 * Smoothly scrolls an error/alert element into view (and optionally focuses it)
 * so off-screen feedback is immediately visible and announced to assistive tech.
 */
export function scrollElementIntoView(element: HTMLElement | null, focus = false): void {
  if (!element) {
    return;
  }
  if (typeof element.scrollIntoView === "function") {
    element.scrollIntoView({ behavior: "smooth", block: "nearest" });
  }
  if (focus && typeof element.focus === "function") {
    element.focus({ preventScroll: true });
  }
}

/**
 * Returns a ref to attach to an error container that scrolls into view whenever
 * `active` is true and `triggerKey` updates.
 */
export function useScrollOnError(
  active: boolean,
  triggerKey: number | string | boolean,
  focus = false
) {
  const ref = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (!active) {
      return;
    }
    scrollElementIntoView(ref.current, focus);
  }, [active, triggerKey, focus]);

  return ref;
}
