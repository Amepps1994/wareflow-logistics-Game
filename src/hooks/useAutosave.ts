/**
 * Autosave: every 30 s of real time while playing, right after a new game or
 * load, and whenever the tab is hidden or closed. Saving is skipped on the
 * title screen and after bankruptcy so a finished run never overwrites the
 * last playable save, in a practice run (it takes no slot), and once the
 * player has opened this career in another tab (that tab saves it from then
 * on) or replaced or deleted it there: this one pauses and says so.
 */
import { useEffect } from 'react';
import { useGameStore } from '../stores/gameStore';
import { useUiStore } from '../stores/uiStore';
import { activeSaveSlot, saveNetwork, slotClaimElsewhere, slotOwnerKey } from '../game/save/saveSystem';
import { SAVE } from '../game/config/balance';

export function saveNow(): boolean {
  const g = useGameStore.getState();
  if (!g.started || g.network.gameOver || g.practice || g.openElsewhere) return false;
  if (saveNetwork(g.network, useUiStore.getState().settings)) return true;
  // refused because another tab owns the slot now (a storage event this tab missed while frozen, say)
  const taken = slotClaimElsewhere();
  if (taken) g.markOpenElsewhere(taken);
  return false;
}

/** A storage change in another tab: when it claimed this career's slot (opened, replaced or deleted it), stop saving here and pause. */
export function noticeSlotClaim(key: string | null): void {
  const g = useGameStore.getState();
  if (key !== slotOwnerKey(activeSaveSlot()) || !g.started || g.network.gameOver || g.practice || g.openElsewhere) return;
  const taken = slotClaimElsewhere();
  if (taken) g.markOpenElsewhere(taken);
}

export function useAutosave(): void {
  useEffect(() => {
    const interval = window.setInterval(saveNow, SAVE.autosaveSeconds * 1000);
    const onVisibility = () => {
      if (document.visibilityState === 'hidden') saveNow();
    };
    const onStorage = (e: StorageEvent) => noticeSlotClaim(e.key);
    const unsub = useGameStore.subscribe((s, prev) => {
      if (s.session !== prev.session && s.started) window.setTimeout(saveNow, 0);
    });
    document.addEventListener('visibilitychange', onVisibility);
    window.addEventListener('pagehide', saveNow);
    window.addEventListener('beforeunload', saveNow);
    window.addEventListener('storage', onStorage);
    return () => {
      window.clearInterval(interval);
      unsub();
      document.removeEventListener('visibilitychange', onVisibility);
      window.removeEventListener('pagehide', saveNow);
      window.removeEventListener('beforeunload', saveNow);
      window.removeEventListener('storage', onStorage);
    };
  }, []);
}
