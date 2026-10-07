/**
 * Keeps the camera framing in sync with the HUD: measures the panels that
 * cover the world and passes the uncovered rectangle to the camera rig (via
 * the UI store), so "focus" centres objects in the visible part of the screen.
 * Also mirrors a couple of settings onto the document (reduced motion).
 */
import { useEffect, useLayoutEffect, type RefObject } from 'react';
import { useUiStore } from '../stores/uiStore';
import { useGameStore } from '../stores/gameStore';

const PHONE = '(max-width: 760px)';

/** Phone-width layout: the operations panel is a sheet that opens on selection. */
export function isPhone(): boolean {
  return typeof window !== 'undefined' && typeof window.matchMedia === 'function' && window.matchMedia(PHONE).matches;
}

export function useHudLayout(root: RefObject<HTMLElement | null>): void {
  const collapsed = useUiStore((u) => u.rightCollapsed);

  useEffect(() => {
    if (isPhone()) useUiStore.getState().setRightCollapsed(true);
    return useUiStore.subscribe((u, prev) => {
      if (u.selection === prev.selection || !isPhone()) return;
      u.setRightCollapsed(!u.selection);
    });
  }, []);
  const started = useGameStore((g) => g.started);
  const reduced = useUiStore((u) => u.settings.reducedMotion);

  useEffect(() => {
    document.documentElement.toggleAttribute('data-reduced-motion', reduced);
  }, [reduced]);

  useLayoutEffect(() => {
    const el = root.current;
    if (!el) return;
    el.style.setProperty('--right-space', collapsed ? '50px' : 'var(--right-w)');
    const measure = () => {
      const W = window.innerWidth;
      const H = window.innerHeight;
      const rect = (sel: string) => el.querySelector(sel)?.getBoundingClientRect() ?? null;
      const right = rect('[data-hud="right"]');
      const track = rect('[data-hud="track"]');
      const top = rect('[data-hud="top"]');
      // a full-width sheet (phones) floats over the world instead of framing it
      const sheet = right && right.width > W * 0.6;
      const insets = {
        left: 0,
        right: right && !sheet ? Math.max(0, Math.round(W - right.left + 4)) : 0,
        top: top ? Math.round(top.bottom + 24) : 0,
        bottom: track ? Math.max(0, Math.round(H - track.top + 4)) : 0,
      };
      useUiStore.getState().setInsets(insets);
    };
    measure();
    const ro = new ResizeObserver(measure);
    for (const sel of ['[data-hud="right"]', '[data-hud="track"]', '[data-hud="top"]']) {
      const target = el.querySelector(sel);
      if (target) ro.observe(target);
    }
    window.addEventListener('resize', measure);
    // panels animate in; measure again once they settle
    const t = window.setTimeout(measure, 600);
    return () => {
      ro.disconnect();
      window.removeEventListener('resize', measure);
      window.clearTimeout(t);
    };
  }, [root, collapsed, started]);
}
