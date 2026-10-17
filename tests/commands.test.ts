import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { getLayout } from '../src/game/layout/siteLayout';
import { UPGRADE_BY_ID, upgradeCost } from '../src/game/config/upgrades';
import { CREDIT_LIMIT, ECONOMY } from '../src/game/config/balance';

test('an extra dock is built into the layout and paid for', () => {
  const h = harness();
  const cost = upgradeCost(UPGRADE_BY_ID.extraDock, 0);
  const cash = h.s.economy.cash;
  const r = h.cmd.purchaseUpgrade('extraDock');
  assert.ok(r.ok, r.message);
  assert.equal(h.s.economy.cash, cash - cost);
  assert.ok(h.s.docks.D4);
  assert.equal(getLayout(h.s).docks.length, 4);
  for (const sid of getLayout(h.s).docks[3]!.stageSlots) assert.ok(h.s.slots[sid], `${sid} has state`);
});

test('more storage adds rack positions', () => {
  const h = harness();
  const before = getLayout(h.s).capacity;
  h.cmd.purchaseUpgrade('expandedStorage');
  assert.ok(getLayout(h.s).capacity > before);
});

test('a new forklift joins the fleet and the running costs', () => {
  const h = harness();
  h.cmd.purchaseUpgrade('buyForklift');
  assert.equal(Object.keys(h.s.forklifts).length, 3);
  assert.ok(h.s.forklifts['FL-03']);
});

test('a purchase is shown as well as logged, with what this site got and the way to what is left to do', () => {
  const h = harness();
  h.sim.drainEffects();
  assert.ok(h.cmd.purchaseUpgrade('extraDock').ok);
  const toast = h.sim.drainEffects().find((e) => e.type === 'toast');
  assert.ok(toast && toast.type === 'toast', 'a toast says what was bought');
  assert.equal(toast.title, `Upgrade: ${UPGRADE_BY_ID.extraDock.name}`);
  assert.match(toast.body ?? '', /dock checker/);
  assert.equal(toast.link, 'staff', 'it opens the Staff tab, where the checker is added');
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

test('an expedited reorder books one truck: not while a delivery of the product is already booked, not for a product under no contract, not past the credit line', () => {
  const h = harness();
  quiet(h.s);
  const inbound = () => Object.values(h.s.shipments).filter((sh) => sh.type === 'inbound' && sh.status !== 'delivered' && sh.status !== 'cancelled');
  // the opening delivery on the road already carries boxes
  const booked = inbound().find((sh) => sh.lines.some((l) => l.sku === 'BX-M'))!;
  assert.ok(booked, 'a delivery of BX-M is on its way');
  const r = h.cmd.reorderSku('BX-M');
  assert.equal(r.ok, false);
  assert.match(r.message, new RegExp(`^${booked.id} already brings .+ and (arrives in about \\d+ min|is at the site now)\\.$`));
  // a product nobody takes (the solvent can be stored here, it just has no client)
  assert.ok(!h.s.activeSkus.includes('SLV-H'));
  assert.match(h.cmd.reorderSku('SLV-H').message, /^No active client takes .+: it is not under contract right now\.$/);
  // past the credit line
  assert.ok(h.s.activeSkus.includes('WTR-24') && !inbound().some((sh) => sh.lines.some((l) => l.sku === 'WTR-24')));
  h.s.economy.cash = CREDIT_LIMIT + ECONOMY.reorderFee - 1;
  const short = h.cmd.reorderSku('WTR-24');
  assert.equal(short.ok, false);
  assert.match(short.message, /credit line; \$449 of credit is left/);
  assert.equal(inbound().length, 1, 'nothing was booked');
  // with the fee covered it books once; the second click finds that truck already booked
  h.s.economy.cash = 5000;
  assert.ok(h.cmd.reorderSku('WTR-24').ok);
  assert.equal(h.s.economy.cash, 5000 - ECONOMY.reorderFee);
  assert.equal(inbound().length, 2);
  const twice = h.cmd.reorderSku('WTR-24');
  assert.equal(twice.ok, false);
  assert.match(twice.message, /already brings/);
  assert.equal(h.s.economy.cash, 5000 - ECONOMY.reorderFee, 'the fee was taken once');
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
  assert.equal(h.s.settings.forkliftsPerDoor, 2, 'two per door to start with');
  assert.ok(h.cmd.setForkliftsPerDoor(1).ok);
  assert.equal(h.s.settings.forkliftsPerDoor, 1);
  assert.ok(h.cmd.setForkliftsPerDoor(3).ok, 'anything but one means two');
  assert.equal(h.s.settings.forkliftsPerDoor, 2);
});
