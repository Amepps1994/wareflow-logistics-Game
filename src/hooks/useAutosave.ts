/**
 * Autosave: every 30 s of real time while playing, right after a new game or
 * load, and whenever the tab is hidden or closed. Saving is skipped on the
 * title screen and after bankruptcy so a finished run never overwrites the
 * last playable save.
 */
import { useEffect } from 'react';
import { useGameStore } from '../stores/gameStore';
import { useUiStore } from '../stores/uiStore';
import { saveNetwork } from '../game/save/saveSystem';
import { SAVE } from '../game/config/balance';

export function saveNow(): boolean {
  const g = useGameStore.getState();
  if (!g.started || g.network.gameOver) return false;
  return saveNetwork(g.network, useUiStore.getState().settings);
}

export function useAutosave(): void {
  useEffect(() => {
    const interval = window.setInterval(saveNow, SAVE.autosaveSeconds * 1000);
    const onVisibility = () => {
      if (document.visibilityState === 'hidden') saveNow();
    };
    const unsub = useGameStore.subscribe((s, prev) => {
      if (s.session !== prev.session && s.started) window.setTimeout(saveNow, 0);
    });
    document.addEventListener('visibilitychange', onVisibility);
    window.addEventListener('pagehide', saveNow);
    window.addEventListener('beforeunload', saveNow);
    return () => {
      window.clearInterval(interval);
      unsub();
      document.removeEventListener('visibilitychange', onVisibility);
      window.removeEventListener('pagehide', saveNow);
      window.removeEventListener('beforeunload', saveNow);
    };
  }, []);
}
