/**
 * Mirrors the settings that style the whole page onto <html>: the UI size as
 * the --ui-scale custom property (tokens.css multiplies every type and layout
 * size by it; the world is untouched), data-reduced-motion (global.css cuts
 * every animation under it), data-density="narrow" when the window is
 * 1280 CSS px or less at Standard size, so Large switches to the narrow
 * layout earlier, data-bar-tight when it is 1500 CSS px or less at Standard
 * (the top bar's first space-saving step; at Large the bar is wider, so it
 * must tighten at 1725 px or the Settings gear leaves the screen on a 1536 px
 * window), data-bar-narrow when it is 1100 CSS px or less at Standard (a
 * practice run's bar drops the site's name there to fit its chip, at 1265 px
 * at Large), and data-short when it is under 640 CSS px tall at Standard
 * (the left stack then takes the room down to the bottom gutter, over the
 * tracking panel, so a decision's buttons stay reachable). Called once from
 * App, before the title/game branch, so the title screen follows the settings
 * too.
 */
import { useEffect, useLayoutEffect } from 'react';
import { useUiStore } from '../stores/uiStore';
import { UI_SCALE } from '../game/save/saveSystem';

/** Window width, in CSS px at Standard size, at or under which the HUD uses its narrow layout. */
export const NARROW_MAX_WIDTH = 1280;

/** Window height, in CSS px at Standard size, under which the HUD uses its short layout (data-short on <html>). */
export const SHORT_MAX_HEIGHT = 640;

/** Window width, in CSS px at Standard size, at or under which the top bar drops the profile name, full site name and day label (data-bar-tight on <html>). */
export const BAR_TIGHT_MAX_WIDTH = 1500;

/** Window width, in CSS px at Standard size, at or under which a practice run's top bar drops the site's name to fit its chip (data-bar-narrow on <html>). */
export const BAR_NARROW_MAX_WIDTH = 1100;

let reducedQuery: MediaQueryList | null | undefined;

/** Less motion was asked for: Settings → Reduced motion, or the OS preference (CSS reads both on its own). */
export function reducedMotion(): boolean {
  if (useUiStore.getState().settings.reducedMotion) return true;
  if (reducedQuery === undefined) reducedQuery = typeof window !== 'undefined' && typeof window.matchMedia === 'function' ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
  return !!reducedQuery?.matches;
}

export function useDocumentSettings(): void {
  const uiScale = useUiStore((u) => u.settings.uiScale);
  const reduced = useUiStore((u) => u.settings.reducedMotion);

  useEffect(() => {
    document.documentElement.toggleAttribute('data-reduced-motion', reduced);
  }, [reduced]);

  // before paint, so the first frame is already at the chosen size
  useLayoutEffect(() => {
    const html = document.documentElement;
    const scale = UI_SCALE[uiScale];
    html.style.setProperty('--ui-scale', String(scale));
    const density = () => {
      if (window.innerWidth / scale <= NARROW_MAX_WIDTH) html.setAttribute('data-density', 'narrow');
      else html.removeAttribute('data-density');
      // Compact keeps the plain 1500 px media query: a smaller bar fits where Standard's does
      html.toggleAttribute('data-bar-tight', window.innerWidth / Math.max(1, scale) <= BAR_TIGHT_MAX_WIDTH);
      html.toggleAttribute('data-bar-narrow', window.innerWidth / Math.max(1, scale) <= BAR_NARROW_MAX_WIDTH);
      // the raw height counts too: the camera toolbar's buttons do not scale, so a 600 px window is short at Compact as well
      html.toggleAttribute('data-short', Math.min(window.innerHeight, window.innerHeight / scale) < SHORT_MAX_HEIGHT);
    };
    density();
    window.addEventListener('resize', density);
    return () => window.removeEventListener('resize', density);
  }, [uiScale]);
}
