/**
 * Mirrors the settings that style the whole page onto <html>: the UI size as
 * the --ui-scale custom property (tokens.css multiplies every type and layout
 * size by it; the world is untouched), data-reduced-motion (global.css cuts
 * every animation under it) and data-density="narrow" when the window is
 * 1280 CSS px or less at Standard size, so Large switches to the narrow
 * layout earlier. Called once from App, before the title/game branch, so the
 * title screen follows the settings too.
 */
import { useEffect, useLayoutEffect } from 'react';
import { useUiStore } from '../stores/uiStore';
import { UI_SCALE } from '../game/save/saveSystem';

/** Window width, in CSS px at Standard size, at or under which the HUD uses its narrow layout. */
export const NARROW_MAX_WIDTH = 1280;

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
    };
    density();
    window.addEventListener('resize', density);
    return () => window.removeEventListener('resize', density);
  }, [uiScale]);
}
