import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness } from './harness';
import { devToolsOffered } from '../src/game/devTools';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { LEVELS } from '../src/game/config/levels';

const asked = { dev: false, search: '', desktopFlag: false };

test('a shipped build offers the developer tools only when asked for', () => {
  assert.equal(devToolsOffered(asked), false, 'the game as players get it');
  assert.equal(devToolsOffered({ ...asked, search: '?lang=en' }), false);
  assert.equal(devToolsOffered({ ...asked, dev: true }), true, 'the dev server always has them');
  assert.equal(devToolsOffered({ ...asked, search: '?devtools' }), true, 'the browser build with ?devtools');
  assert.equal(devToolsOffered({ ...asked, search: '?slot=2&devtools=1' }), true);
  assert.equal(devToolsOffered({ ...asked, desktopFlag: true }), true, 'the desktop app started with --dev-tools');
});

test('a debug command that does something marks the career for good; one that fails does not', () => {
  const h = harness();
  assert.equal(h.s.progress.devToolsUsed, false, 'a new career is unmarked');
  assert.equal(h.cmd.debug.deliverNow('SH-none').ok, false);
  assert.equal(h.s.progress.devToolsUsed, false, 'a command that changed nothing leaves no mark');
  const cash = h.s.economy.cash;
  assert.ok(h.cmd.debug.addCash(5000).ok);
  assert.equal(h.s.economy.cash, cash + 5000, 'the command still does its job');
  assert.equal(h.s.progress.devToolsUsed, true);
  // the save keeps it
  const res = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))))!;
  assert.equal(res.state.progress.devToolsUsed, true);
});

test('the mark is the company’s: a site opened later shares it, and a loaded network is marked if any site was', () => {
  const n = new Network([createInitialState({ tutorial: false, seed: 20481 })]);
  n.progress.level = 4;
  n.progress.xp = LEVELS[3]!.xp;
  n.active.state.economy.cash = 400000;
  n.spread(n.active.state);
  assert.ok(n.openSite('riverside').ok);
  n.switchTo('riverside');
  assert.ok(createCommands(n.active).debug.refillBatteries().ok);
  for (const s of n.states) assert.equal(s.progress.devToolsUsed, true, s.siteId);
  // a save where only one site's copy says so (edited, or from a build that wrote it there alone)
  const [a, b] = JSON.parse(JSON.stringify(n.states)) as typeof n.states;
  a!.progress.devToolsUsed = false;
  assert.equal(new Network([a!, b!]).progress.devToolsUsed, true);
  b!.progress.devToolsUsed = false;
  assert.equal(new Network([a!, b!]).progress.devToolsUsed, false);
});
