import { test } from 'node:test';
import assert from 'node:assert/strict';
import { useGameStore } from '../src/stores/gameStore';
import { useUiStore } from '../src/stores/uiStore';
import { watchDecisionPauses } from '../src/hooks/usePauseForDecisions';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { makeContext } from '../src/game/simulation/context';
import { LEVELS } from '../src/game/config/levels';
import { TICK } from '../src/game/config/balance';

test('Pause for decisions: a decision held at another site pauses the game when the player first gets there, not again', () => {
  const store = useGameStore.getState();
  store.newGame({ tutorial: false, seed: 20481 });
  useUiStore.getState().updateSettings({ pauseForDecisions: true });
  const g = () => useGameStore.getState();
  const n = g().network;
  for (const s of n.states) s.scheduler.nextEventAt = 1e12;
  n.progress.level = 2;
  n.progress.xp = LEVELS[1]!.xp;
  n.active.state.economy.cash = 400000;
  n.spread(n.active.state);
  const home = n.activeId;
  const stop = watchDecisionPauses();
  try {
    assert.ok(g().openSite('riverside').ok);
    g().switchSite(home);
    g().setSpeed(1);
    const sim = n.sites.get('riverside')!;
    for (const e of sim.state.events) e.resolved = true;
    sim.state.scheduler.nextEventAt = 1e12;
    const ev = triggerEvent(makeContext(sim.state, sim.effects, TICK), 'peakSurge') ?? triggerEvent(makeContext(sim.state, sim.effects, TICK), 'trafficDelay');
    assert.ok(ev, 'a decision opens at Riverside, out of sight');
    g().bump();
    assert.equal(g().speed, 1, 'a decision out of sight does not pause the game');
    g().switchSite('riverside');
    assert.equal(g().speed, 0, 'it pauses when the player gets there and the card comes on screen');
    // the player looks elsewhere and comes back: the card is not news any more
    g().setSpeed(1);
    g().switchSite(home);
    g().switchSite('riverside');
    assert.equal(g().speed, 1, 'a card already seen does not pause it again');
    // settled; the next one at Riverside pauses on arrival too, and settling it carries on at the speed it was running
    g().commands.resolveEvent(ev.id, ev.defaultOption);
    g().switchSite(home);
    g().setSpeed(4);
    const ev2 = triggerEvent(makeContext(sim.state, sim.effects, TICK), 'peakSurge') ?? triggerEvent(makeContext(sim.state, sim.effects, TICK), 'trafficDelay');
    assert.ok(ev2);
    g().bump();
    assert.equal(g().speed, 4);
    g().switchSite('riverside');
    assert.equal(g().speed, 0);
    g().commands.resolveEvent(ev2.id, ev2.defaultOption);
    g().bump();
    assert.equal(g().speed, 4, 'settled: back to the speed it was running');
  } finally {
    stop();
    useUiStore.getState().updateSettings({ pauseForDecisions: false });
  }
});
