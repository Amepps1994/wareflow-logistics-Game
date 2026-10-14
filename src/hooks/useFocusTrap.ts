/**
 * Keeps keyboard focus inside a modal container while it is open: focuses the
 * container (or its first control) on activate, wraps Tab / Shift+Tab at the
 * ends, and hands focus back to whatever had it once it closes.
 */
import { useEffect, type RefObject } from 'react';

const FOCUSABLE = 'a[href], button, input, select, textarea, [tabindex]';

/** Open traps, oldest first; only the newest one steers Tab. */
const open: HTMLElement[] = [];

/** Tabbable descendants in DOM order, skipping disabled and aria-hidden ones. */
function tabbables(root: HTMLElement): HTMLElement[] {
  return Array.from(root.querySelectorAll<HTMLElement>(FOCUSABLE)).filter(
    (el) => el.tabIndex >= 0 && !el.hasAttribute('disabled') && !el.closest('[aria-hidden="true"]'),
  );
}

export function useFocusTrap(ref: RefObject<HTMLElement | null>, active: boolean, opts: { restore?: boolean; initial?: 'first' | 'container' } = {}) {
  const { restore = true, initial = 'container' } = opts;
  useEffect(() => {
    const root = ref.current;
    if (!active || !root) return;
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    ((initial === 'first' ? tabbables(root)[0] : undefined) ?? root).focus();
    open.push(root);
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key !== 'Tab' || open[open.length - 1] !== root) return;
      const list = tabbables(root);
      const cur = document.activeElement;
      const inside = cur instanceof HTMLElement && root.contains(cur);
      const i = inside ? list.indexOf(cur) : -1;
      // wrap at the ends; pull focus back in if it escaped (e.g. to the body)
      const wrap = !list.length || !inside || (e.shiftKey ? i <= 0 : i === list.length - 1);
      if (!wrap) return;
      e.preventDefault();
      (list.length ? list[e.shiftKey ? list.length - 1 : 0]! : root).focus();
    };
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('keydown', onKeyDown);
      open.splice(open.indexOf(root), 1);
      if (restore && opener?.isConnected) opener.focus();
    };
  }, [ref, active, restore, initial]);
}
