/**
 * Pause for decisions (Settings → Operations): when an event on the site on
 * screen asks for a decision, the game pauses so there is all the time needed
 * to read it, and carries on at the speed it was running once that decision
 * is settled, even if the player looks at another site meanwhile. Events at
 * other sites, or ones already open when the player switches to a site, do not
 * pause it; a decision still open in a loaded save does. Unpausing by hand
 * while a decision waits is respected: the game is not paused again for it.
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

export function usePauseForDecisions(): void {
  useEffect(() => {
    let network = useGameStore.getState().network;
    let seen = new Set(openDecisions(network).all);
    /** The decisions the game is paused for (emptied if the player unpauses). */
    let held: string[] = [];
    return useGameStore.subscribe((g) => {
      if (g.network !== network) {
        // a new game or a loaded save: a decision open on screen counts as new, so a game saved while paused for
        // one pauses again on Continue
        network = g.network;
        const now = openDecisions(network);
        seen = new Set(now.all.filter((k) => !now.onScreen.includes(k)));
        held = [];
      }
      const open = openDecisions(network);
      const fresh = open.onScreen.filter((k) => !seen.has(k));
      seen = new Set(open.all);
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
  }, []);
}
