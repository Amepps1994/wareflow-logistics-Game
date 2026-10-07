import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness } from './harness';
import { getLayout } from '../src/game/layout/siteLayout';
import { UPGRADE_BY_ID, upgradeCost } from '../src/game/config/upgrades';

test('an extra dock is built into the layout and paid for', () => {
  const h = harness();
  const cost = upgradeCost(UPGRADE_BY_ID.extraDock, 0);
  const cash = h.s.economy.cash;
  const r = h.cmd.purchaseUpgrade('extraDock');
  assert.ok(r.ok, r.message);
  assert.equal(h.s.economy.cash, cash - cost);
  assert.ok(h.s.docks.D4);
  assert.equal(getLayout(h.s.upgrades).docks.length, 4);
  for (const sid of getLayout(h.s.upgrades).docks[3]!.stageSlots) assert.ok(h.s.slots[sid], `${sid} has state`);
});

test('more storage adds rack positions', () => {
  const h = harness();
  const before = getLayout(h.s.upgrades).capacity;
  h.cmd.purchaseUpgrade('expandedStorage');
  assert.ok(getLayout(h.s.upgrades).capacity > before);
});

test('a new forklift joins the fleet and the running costs', () => {
  const h = harness();
  h.cmd.purchaseUpgrade('buyForklift');
  assert.equal(Object.keys(h.s.forklifts).length, 3);
  assert.ok(h.s.forklifts['FL-03']);
});

test('upgrades need cash and the right network level', () => {
  const h = harness();
  h.s.economy.cash = 100;
  assert.equal(h.cmd.purchaseUpgrade('extraDock').ok, false);
  h.s.economy.cash = 1e6;
  const r = h.cmd.purchaseUpgrade('coldRoom');
  assert.equal(r.ok, false);
  assert.match(r.message, /level 3/);
  for (let i = 0; i < 2; i++) h.cmd.purchaseUpgrade('extraDock');
  assert.equal(h.cmd.purchaseUpgrade('extraDock').ok, false, 'maximum reached');
});

test('dock assignment validates its inputs', () => {
  const h = harness({ tutorial: true });
  assert.equal(h.cmd.assignDock('TRK-0000', 'D2').ok, false);
  assert.equal(h.cmd.assignDock('TRK-2481', 'D9').ok, false);
  assert.equal(h.cmd.assignDock('TRK-2206', 'D2').ok, false, 'already docked elsewhere');
});

test('task policy changes which work comes first', () => {
  const h = harness();
  assert.ok(h.cmd.setTaskPolicy('inbound').ok);
  assert.equal(h.s.settings.taskPolicy, 'inbound');
  assert.ok(h.cmd.setChargeThreshold(35).ok);
  assert.equal(h.s.settings.chargeThreshold, 35);
});
