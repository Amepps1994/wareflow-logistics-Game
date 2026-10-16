/**
 * Keeps the camera framing in sync with the HUD: measures the panels that
 * cover the world and passes the uncovered rectangle to the camera rig (via
 * the UI store), so "focus" centres objects in the visible part of the screen.
 *
 * It also mirrors the layout onto the HUD root as custom properties:
 * --right-space is the width the right column takes (0 with no page open and
 * nothing selected, 50px collapsed, else --right-w), which the camera toolbar
 * and the tracking panel keep clear of; --track-h is the tracking panel's
 * measured height plus a gap (0 while it is hidden), which bounds the left
 * stack so a collapsed or hidden panel gives the stack its room back.
 */
import { useEffect, useLayoutEffect, type RefObject } from 'react';
// The custom properties land on the <main> element App passes as root (the HUD inherits them).
import { useUiStore } from '../stores/uiStore';
import { useGameStore } from '../stores/gameStore';

const PHONE = '(max-width: 760px)';

/** Panels the framing and the left stack's budget depend on; any of them resizing (collapsing or hiding included) triggers a re-measure. */
const WATCHED = ['[data-hud="right"]', '[data-hud="track"]', '[data-hud="top"]', '[data-hud="left"]'];

/** Gap kept between the left stack and the tracking panel, in CSS px. */
const TRACK_GAP = 12;

/** Phone-width layout: the operations panel is a sheet that opens on selection. */
export function isPhone(): boolean {
  return typeof window !== 'undefined' && typeof window.matchMedia === 'function' && window.matchMedia(PHONE).matches;
}

export function useHudLayout(root: RefObject<HTMLElement | null>): void {
  const collapsed = useUiStore((u) => u.rightCollapsed);
  const bottomCollapsed = useUiStore((u) => u.bottomCollapsed);
  const trackCollapsed = useUiStore((u) => u.trackCollapsed);
  const pageOpen = useUiStore((u) => u.pageOpen);
  // the Overview page brings the tracking panel and the KPI strip with it
  const rightTab = useUiStore((u) => u.rightTab);
  const selected = useUiStore((u) => u.selection !== null);

  useEffect(() => {
    if (isPhone()) useUiStore.getState().setRightCollapsed(true);
    return useUiStore.subscribe((u, prev) => {
      if (u.selection === prev.selection || !isPhone()) return;
      u.setRightCollapsed(!u.selection);
    });
  }, []);
  const started = useGameStore((g) => g.started);

  useLayoutEffect(() => {
    const el = root.current;
    if (!el) return;
    // the operations panel is hidden until a tab opens its page or something is selected
    const rightHidden = !pageOpen && !selected;
    el.style.setProperty('--right-space', rightHidden ? '0px' : collapsed ? '50px' : 'var(--right-w)');
    const measure = () => {
      const W = window.innerWidth;
      const H = window.innerHeight;
      // a hidden panel (display: none) measures 0 x 0 and counts as absent
      const rect = (sel: string) => {
        const r = el.querySelector(sel)?.getBoundingClientRect();
        return r && r.width > 0 && r.height > 0 ? r : null;
      };
      const right = rect('[data-hud="right"]');
      const track = rect('[data-hud="track"]');
      const top = rect('[data-hud="top"]');
      // the left column (decisions, tutorial, goals) measures 0 x 0 while it has no cards
      const left = rect('[data-hud="left"]');
      el.style.setProperty('--track-h', track ? `${Math.round(track.height) + TRACK_GAP}px` : '0px');
      // a full-width sheet (phones) floats over the world instead of framing it
      const sheet = right && right.width > W * 0.6;
      const insets = {
        left: left && !sheet ? Math.max(0, Math.round(left.right + 4)) : 0,
        right: right && !sheet ? Math.max(0, Math.round(W - right.left + 4)) : 0,
        top: top ? Math.round(top.bottom + 24) : 0,
        bottom: track ? Math.max(0, Math.round(H - track.top + 4)) : 0,
      };
      useUiStore.getState().setInsets(insets);
    };
    measure();
    const ro = new ResizeObserver(measure);
    for (const sel of WATCHED) {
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
  }, [root, collapsed, bottomCollapsed, trackCollapsed, pageOpen, rightTab, selected, started]);
}
