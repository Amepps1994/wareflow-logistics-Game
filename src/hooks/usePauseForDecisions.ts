/**
 * Pause for decisions (Settings → Operations): when an event on the site on
 * screen asks for a decision, the game pauses so there is all the time needed
 * to read it, and carries on at the speed it was running once every open
 * decision is settled. Events at other sites, or ones already open when the
 * player switches to a site, do not pause it. Unpausing by hand while a
 * decision waits is respected: the game is not paused again for it.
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
    /** The game is paused because of a decision (cleared if the player unpauses). */
    let held = false;
    return useGameStore.subscribe((g) => {
      if (g.network !== network) {
        network = g.network;
        seen = new Set(openDecisions(network).all);
        held = false;
        return;
      }
      const open = openDecisions(network);
      const fresh = open.onScreen.some((k) => !seen.has(k));
      seen = new Set(open.all);
      if (held && g.speed !== 0) held = false;
      if (fresh && g.started && g.speed !== 0 && useUiStore.getState().settings.pauseForDecisions) {
        held = true;
        g.setSpeed(0);
      } else if (held && !open.onScreen.length) {
        held = false;
        if (g.started && g.speed === 0) g.setSpeed(g.resumeSpeed);
      }
    });
  }, []);
}
