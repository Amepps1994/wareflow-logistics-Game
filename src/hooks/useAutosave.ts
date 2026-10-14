/**
 * Autosave: every 30 s of real time while playing, right after a new game or
 * load, and whenever the tab is hidden or closed. Saving is skipped on the
 * title screen and after bankruptcy so a finished run never overwrites the
 * last playable save, in a practice run (it takes no slot), and once the
 * player has opened this career in another tab (that tab saves it from then
 * on) or replaced or deleted it there: this one pauses and says so. While
 * the tab plays the career in its slot it holds that slot's playing lock, so
 * a title screen in another tab can say the career is open here.
 */
import { useEffect } from 'react';
import { useGameStore, type GameStore } from '../stores/gameStore';
import { useUiStore } from '../stores/uiStore';
import { activeSaveSlot, saveNetwork, setPlayingSlot, slotClaimElsewhere, slotOwnerKey } from '../game/save/saveSystem';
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

/** The slot whose career this tab plays now: none on the title screen, in a practice run (it takes no slot) or once another tab has taken it. */
export function playingSlot(g: GameStore): number | null {
  return g.started && !g.practice && !g.openElsewhere ? activeSaveSlot() : null;
}

export function useAutosave(): void {
  useEffect(() => {
    const interval = window.setInterval(saveNow, SAVE.autosaveSeconds * 1000);
    const onVisibility = () => {
      if (document.visibilityState === 'hidden') saveNow();
    };
    const onStorage = (e: StorageEvent) => noticeSlotClaim(e.key);
    setPlayingSlot(playingSlot(useGameStore.getState()));
    const unsub = useGameStore.subscribe((s, prev) => {
      setPlayingSlot(playingSlot(s));
      if (s.session !== prev.session && s.started) window.setTimeout(saveNow, 0);
    });
    document.addEventListener('visibilitychange', onVisibility);
    window.addEventListener('pagehide', saveNow);
    window.addEventListener('beforeunload', saveNow);
    window.addEventListener('storage', onStorage);
    return () => {
      window.clearInterval(interval);
      unsub();
      setPlayingSlot(null);
      document.removeEventListener('visibilitychange', onVisibility);
      window.removeEventListener('pagehide', saveNow);
      window.removeEventListener('beforeunload', saveNow);
      window.removeEventListener('storage', onStorage);
    };
  }, []);
}
