/**
 * Pause for decisions (Settings → View): when an event on the site on
 * screen asks for a decision, the game pauses so there is all the time needed
 * to read it, and carries on at the speed it was running once that decision
 * is settled, even if the player looks at another site meanwhile. A decision
 * at another site waits for the player (its timer is held), so it pauses the
 * game when the player first gets there, as it would have on screen; one the
 * player has already seen does not pause it again, and a decision still open
 * in a loaded save does. Unpausing by hand while a decision waits is
 * respected: the game is not paused again for it.
 */
import { useEffect } from 'react';
import { useGameStore } from '../stores/gameStore';
import { useUiStore } from '../stores/uiStore';
import type { Network } from '../game/simulation/Network';

/** Open decisions at every site, as "site:event" so ids from different sites never clash. */
function openDecisions(n: Network): { all: string[]; onScreen: string[] } {
  const all: string[] = [];
  const onScreen: string[] = [];
  for (const [id, sim] of n.sites) {
    for (const e of sim.state.events) {
      if (e.resolved) continue;
      const key = `${id}:${e.id}`;
      all.push(key);
      if (id === n.activeId) onScreen.push(key);
    }
  }
  return { all, onScreen };
}

/** Watch the game for decisions to pause on; returns the unsubscribe. */
export function watchDecisionPauses(): () => void {
  let network = useGameStore.getState().network;
  /** Decisions the player has had on screen (a card seen once is not news when the player comes back to it). */
  let seen = new Set(openDecisions(network).onScreen);
  /** The decisions the game is paused for (emptied if the player unpauses). */
  let held: string[] = [];
  return useGameStore.subscribe((g) => {
    if (g.network !== network) {
      // a new game or a loaded save: a decision open on screen counts as new, so a game saved while paused for
      // one pauses again on Continue
      network = g.network;
      seen = new Set();
      held = [];
    }
    const open = openDecisions(network);
    const fresh = open.onScreen.filter((k) => !seen.has(k));
    // remember what has been on screen, and forget what has been settled
    seen = new Set([...[...seen].filter((k) => open.all.includes(k)), ...open.onScreen]);
    if (held.length && g.speed !== 0) held = [];
    if (fresh.length && g.started && useUiStore.getState().settings.pauseForDecisions && (g.speed !== 0 || held.length)) {
      if (g.speed !== 0) {
        held = fresh;
        g.setSpeed(0);
      } else held.push(...fresh); // one more arriving while paused for the first is waited for too
    } else if (held.length && !held.some((k) => open.all.includes(k))) {
      // settled wherever the player is looking now
      held = [];
      if (g.started && g.speed === 0) g.setSpeed(g.resumeSpeed);
    }
  });
}

export function usePauseForDecisions(): void {
  useEffect(() => watchDecisionPauses(), []);
}
