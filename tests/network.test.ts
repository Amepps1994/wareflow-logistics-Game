import { test } from 'node:test';
import assert from 'node:assert/strict';
import { FAST_FORWARD_DECISION_SPEED, Network, realSecondsLeft } from '../src/game/simulation/Network';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { forceOffer } from '../src/game/systems/contractSystem';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import { makeContext } from '../src/game/simulation/context';
import { earn, notify } from '../src/game/simulation/helpers';
import { forkliftDocks, getLayout } from '../src/game/layout/siteLayout';
import { siteLive } from '../src/game/ui-model/network';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { SITE_BY_ID, canBuyUpgrade, needsBiggerSize, upgradeEffectText, upgradeLimit } from '../src/game/config/sites';
import { UPGRADE_BY_ID } from '../src/game/config/upgrades';
import { LEVELS } from '../src/game/config/levels';
import { CREDIT_LIMIT, EVENTS, TICK } from '../src/game/config/balance';
import type { GameState, SimEffect, UpgradeId } from '../src/types/game';

type ToastFx = Extract<SimEffect, { type: 'toast' }>;
const toasts = (fx: SimEffect[]) => fx.filter((e): e is ToastFx => e.type === 'toast');

function network(level = 4, cash = 400000, reputation = 90): Network {
  const n = new Network([createInitialState({ tutorial: false, seed: 20481 })]);
  n.progress.level = level;
  n.progress.xp = LEVELS[level - 1]!.xp;
  n.active.state.economy.cash = cash;
  n.active.state.reputation = reputation;
  n.spread(n.active.state);
  return n;
}

const runFor = (n: Network, seconds: number) => {
  for (let i = 0; i < Math.round(seconds / TICK); i++) {
    n.tick();
    if (i % 60 === 0) n.drainEffects();
    for (const s of n.states) for (const ev of s.events) if (!ev.resolved && s.time - ev.createdAt > 3) ev.expiresAt = s.time;
  }
};

test('a site opens only at its network level, with the reputation and the cash for it', () => {
  const n = network(1, 25000, 60);
  assert.match(n.openBlocker('riverside')!, /level 2/);
  n.progress.level = 2;
  assert.equal(n.openBlocker('riverside'), 'Needs 65 reputation (you have 60).');
  n.active.state.reputation = 80;
  n.spread(n.active.state);
  assert.match(n.openBlocker('riverside')!, /\$30,000/);
  n.active.state.economy.cash = 40000;
  const r = n.openSite('riverside');
  assert.ok(r.ok, r.message);
  assert.equal(n.sites.size, 2);
  for (const s of n.states) assert.equal(s.economy.cash, 10000, `${s.siteId} sees the company cash`);
  assert.match(n.openBlocker('riverside')!, /already open/);
});

test('each site opens with its own fixtures, fleet and stock, each bigger than the last', () => {
  const n = network();
  for (const id of ['riverside', 'eastport', 'regional'] as const) assert.ok(n.openSite(id).ok);
  for (const id of ['riverside', 'eastport', 'regional'] as const) {
    const def = SITE_BY_ID[id];
    const s = n.sites.get(id)!.state;
    const L = getLayout(s);
    assert.deepEqual(s.building, { size: def.size, expansions: 0, sorting: true, hub: true }, `${id} opens at its size, as a parcel hub with its sort hall built in`);
    assert.ok(L.sortingArea && Object.values(s.docks).some((d) => d.conveyor === 'fitted'), `${id} opens with a conveyor`);
    assert.equal(forkliftDocks(L).length, def.hubStart.docks, `${id} loading docks`);
    assert.equal(L.docks.filter((d) => d.side === 'north').length, def.hubStart.inDocks, `${id} inbound doors`);
    assert.equal(L.rackFaces, def.start.rackFaces, `${id} rack lines`);
    assert.equal(L.coldRoom, def.start.coldRoom, `${id} cold room`);
    assert.equal(Object.keys(s.forklifts).length, def.forklifts, `${id} forklifts`);
    // each forklift's panel names docks the site has (four-dock Riverside's used to say "Docks 3–5")
    for (const f of Object.values(s.forklifts)) for (const k of f.homeZone.match(/\d+/g)!.map(Number)) assert.ok(k <= forkliftDocks(L).length, `${id} ${f.id}: ${f.homeZone}`);
    const stored = Object.values(s.pallets).filter((p) => p.loc.kind === 'slot');
    for (const p of stored) {
      const slot = L.slots[(p.loc as { slotId: string }).slotId]!;
      if (p.sku === 'PEA-F') assert.equal(slot.zone, 'cold', 'frozen food is in the cold room');
      if (p.sku === 'SLV-H') assert.equal(slot.zone, 'hazard', 'solvent is in the hazard cage');
      if (p.sku === 'MCH-P') assert.equal(slot.level, 0, 'oversize goods stay on the floor level');
    }
    for (const [sku, units] of Object.entries(def.stock)) {
      const have = stored.filter((p) => p.sku === sku).reduce((a, p) => a + p.units, 0);
      assert.equal(have, units, `${id} ${sku}`);
    }
    assert.ok(Object.values(s.trucks).some((t) => t.direction === 'inbound'), `${id} has a delivery booked`);
    assert.ok(Number(Object.keys(s.trucks)[0]!.slice(4)) > def.counters.truck, 'truck ids from the site range');
  }
  const eastport = n.sites.get('eastport')!.state;
  assert.ok(eastport.activeSkus.includes('PEA-F'), 'Eastport takes frozen contracts from day one');
  // Riverside is a warehouse (vans and lorries), Eastport and Regional distribution centres (artics too)
  const kinds = (id: 'riverside' | 'eastport' | 'regional') => new Set(Object.values(n.sites.get(id)!.state.contracts.active).flatMap((c) => c.terms.truckKinds));
  assert.ok(!kinds('riverside').has('semi'), 'no artics at Riverside');
  assert.ok(kinds('regional').has('semi'), 'artics at Regional');
  const size = (id: 'riverside' | 'eastport' | 'regional') => SITE_BY_ID[id].start.docks * 10 + SITE_BY_ID[id].start.rackFaces;
  assert.ok(size('riverside') <= size('eastport') && size('eastport') <= size('regional'), 'each site at least as big as the one before');
});

test('open sites run in step and share one company account', () => {
  const n = network();
  n.openSite('riverside');
  runFor(n, 120);
  const [a, b] = n.states as [GameState, GameState];
  assert.equal(a.time, b.time);
  assert.equal(a.economy.cash, b.economy.cash);
  assert.equal(a.reputation, b.reputation);
  // money earned at Riverside is money at Southfield too
  const before = a.economy.cash;
  const sim = n.sites.get('riverside')!;
  earn(makeContext(sim.state, sim.effects, TICK), 5000, 'test');
  n.tick();
  assert.ok(a.economy.cash > before + 4000, `${before} → ${a.economy.cash}`);
  // shared progress
  b.progress.xp += 123;
  assert.equal(a.progress.xp, b.progress.xp);
});

test('commands at the site on screen spend the shared cash', () => {
  const n = network();
  n.openSite('riverside');
  n.switchTo('southfield');
  const cmd = createCommands(n.active);
  const cash = n.active.state.economy.cash;
  assert.ok(cmd.purchaseUpgrade('extraDock').ok);
  n.spread(n.active.state);
  assert.equal(n.sites.get('riverside')!.state.economy.cash, cash - 12000);
  assert.equal(n.sites.get('riverside')!.state.docks.D5, undefined, 'the dock was built at Southfield only');
});

test("a fee paid at one site is that site's cost and fee of the day, and the company's net counts it once", () => {
  const n = network();
  n.openSite('riverside');
  n.switchTo('southfield');
  const cmd = createCommands(n.active);
  const south = n.sites.get('southfield')!.state;
  const river = n.sites.get('riverside')!.state;
  // the top bar's company net: every site's revenue less its costs and penalties
  const net = () => n.states.reduce((a, st) => a + st.economy.revenueToday - st.economy.costsToday - st.economy.penaltiesToday, 0);
  const before = net();
  const cash = south.economy.cash;
  assert.ok(cmd.trainShift('day').ok);
  n.spread(n.active.state);
  const paid = cash - south.economy.cash;
  assert.ok(paid > 0);
  assert.equal(river.economy.cash, cash - paid, 'out of the shared account');
  assert.equal(south.economy.feesToday, paid);
  assert.equal(river.economy.feesToday, 0, 'the other site paid nothing');
  assert.equal(before - net(), paid);
});

test('bankruptcy at any site ends the game everywhere', () => {
  const n = network();
  n.openSite('riverside');
  n.sites.get('riverside')!.state.economy.cash = CREDIT_LIMIT - 500;
  n.tick();
  assert.ok(n.states.every((s) => s.gameOver));
  const t = n.active.state.time;
  n.advance(0.2);
  assert.equal(n.active.state.time, t, 'nothing moves after the game is over');
});

test('background sites forward serious alerts and contract news, naming the site', () => {
  const n = network();
  n.openSite('riverside');
  n.switchTo('southfield');
  n.drainEffects();
  const sim = n.sites.get('riverside')!;
  const ctx = makeContext(sim.state, sim.effects, TICK);
  notify(ctx, 'info', 'Day 2 begins');
  notify(ctx, 'critical', 'Storage full', 'No room for inbound pallets.');
  notify(ctx, 'warning', 'Low stock: Electronics');
  notify(ctx, 'info', 'Oakridge Market would like to renew', 'Their contract ends in 4 h.', null, true, 'contracts');
  const out = toasts(n.drainEffects());
  assert.deepEqual(
    out.map((t) => t.title),
    ['Riverside Hub: Storage full', 'Riverside Hub: Oakridge Market would like to renew'],
    'plain info is dropped, the warning straight after a critical alert is held back, contract news always comes through',
  );
  assert.equal(out[0]!.siteId, 'riverside');
  assert.equal(out[1]!.siteId, 'riverside');
  assert.equal(out[1]!.link, 'contracts', 'its button still opens the Contracts tab there');
  assert.equal(out[1]!.severity, 'info');
});

test('a decision at a background site is announced once, counts in the site menu and keeps its full timer until the player arrives', () => {
  const n = network();
  n.openSite('riverside');
  n.switchTo('southfield');
  n.drainEffects();
  const sim = n.sites.get('riverside')!;
  for (const e of sim.state.events) e.resolved = true;
  const before = siteLive(sim.state).alerts;
  const ctx = makeContext(sim.state, sim.effects, TICK);
  const ev = triggerEvent(ctx, 'trafficDelay') ?? triggerEvent(ctx, 'peakSurge');
  assert.ok(ev, 'a decision is open at Riverside');
  const out = toasts(n.drainEffects());
  assert.equal(out.length, 1);
  assert.equal(out[0]!.title, `Riverside Hub: Decision needed: ${ev.title}`);
  assert.equal(out[0]!.severity, 'warning');
  assert.equal(out[0]!.siteId, 'riverside', 'the toast takes the player there');
  const def = ev.options.find((o) => o.id === ev.defaultOption)!.label;
  assert.equal(out[0]!.body, `Its ${EVENTS.decisionTimeout} s timer waits until you are there; ${def} if it runs out.`);
  assert.equal(toasts(n.drainEffects()).length, 0, 'told once');
  assert.equal(siteLive(sim.state).alerts, before + 1, 'the site menu counts it');
  forceOffer(ctx);
  assert.equal(siteLive(sim.state).alerts, before + 2, 'and an offer waiting for an answer');
  // the timer holds while the site is in the background, well past the timeout, and so does the gap to the next event
  const left = ev.expiresAt - sim.state.time;
  const gap = sim.state.scheduler.nextEventAt - sim.state.time;
  for (let i = 0; i < Math.round((EVENTS.decisionTimeout + 15) / TICK); i++) n.tick();
  assert.equal(ev.resolved, false, 'no default applied behind the player\'s back');
  assert.ok(Math.abs(ev.expiresAt - sim.state.time - left) < 1e-6, `the full ${left} s are still there`);
  assert.ok(Math.abs(ev.expiresAt - ev.createdAt - EVENTS.decisionTimeout) < 1e-6, 'the countdown bar is still full');
  assert.ok(Math.abs(sim.state.scheduler.nextEventAt - sim.state.time - gap) < 1e-6, 'the next event there waits as long');
  // on screen it runs out as usual, and the next card does not land on top of it
  n.switchTo('riverside');
  for (let i = 0; i < Math.round((EVENTS.decisionTimeout + 2) / TICK); i++) n.tick();
  assert.equal(ev.resolved, true);
  assert.equal(ev.chosen, ev.defaultOption);
  assert.equal(sim.state.events.filter((e) => !e.resolved).length, 0, 'no second decision straight after the first');
});

test('a decision the player watched on screen is not announced again when they leave, and the notice says what is left on its timer', () => {
  const n = network();
  n.openSite('riverside');
  n.switchTo('riverside');
  n.drainEffects();
  const sim = n.sites.get('riverside')!;
  for (const e of sim.state.events) e.resolved = true;
  const ctx = makeContext(sim.state, sim.effects, TICK);
  const ev = triggerEvent(ctx, 'peakSurge') ?? triggerEvent(ctx, 'trafficDelay');
  assert.ok(ev, 'a decision is open on screen');
  n.drainEffects();
  for (let i = 0; i < Math.round(30 / TICK); i++) n.tick();
  n.switchTo('southfield');
  assert.equal(toasts(n.drainEffects()).filter((t) => t.title.includes('Decision needed')).length, 0, 'the player saw it already');
  // a card that opened out of sight says how long it really has, in the real seconds the card will count at this speed
  const late = triggerEvent(ctx, 'peakSurge') ?? triggerEvent(ctx, 'trafficDelay');
  assert.ok(late);
  late.expiresAt = sim.state.time + 20;
  n.speed = 8;
  const out = toasts(n.drainEffects()).filter((t) => t.title.includes('Decision needed'));
  assert.equal(out.length, 1);
  const body = out[0]?.body ?? '';
  assert.ok(body.startsWith(`Its ${realSecondsLeft(20, 8)} s timer waits`), body);
  assert.equal(realSecondsLeft(20, 8), 10);
});

test('a new network level is announced at the site on screen, whichever site raised it', () => {
  const n = network(2);
  n.openSite('riverside');
  n.switchTo('riverside');
  n.drainEffects();
  n.progress.xp = LEVELS[2]!.xp;
  for (let i = 0; i < 31; i++) n.tick();
  assert.equal(n.progress.level, 3);
  const fx = n.drainEffects();
  const toast = toasts(fx).find((t) => t.title.startsWith('Network level 3'));
  assert.ok(toast, 'the level-up reaches the player at Riverside');
  assert.equal(toast.siteId, undefined, 'as company news, not an alert from another site');
  assert.ok(fx.some((e) => e.type === 'sound' && e.id === 'success'));
  assert.ok(n.active.state.notifications.some((x) => x.title.startsWith('Network level 3')), 'and sits in the bell of the site on screen');
  assert.equal(n.sites.get('southfield')!.state.notifications.filter((x) => x.title.startsWith('Network level')).length, 0, 'told once, not at every site');
});

test('the building limits what each site can still add', () => {
  const site = (siteId: string, size?: 1 | 2 | 3, upgrades = {}) => ({ siteId, upgrades, building: size ? { size, expansions: 0 } : null });
  // a site from before warehouse sizes keeps the room its building had
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, site('southfield')), 2);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, site('riverside')), 1);
  // a small unit has no room for another dock until it grows; a warehouse has room for a fourth
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, site('southfield', 1)), 0);
  assert.equal(needsBiggerSize(UPGRADE_BY_ID.extraDock, site('southfield', 1)), true);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, site('southfield', 2)), 1);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.expandedStorage, site('southfield', 1)), 1);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, site('riverside', 2)), 0);
  assert.equal(needsBiggerSize(UPGRADE_BY_ID.extraDock, site('riverside', 2)), true);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, site('regional', 3)), 0);
  assert.equal(needsBiggerSize(UPGRADE_BY_ID.extraDock, site('regional', 3)), false, 'nothing bigger to grow into');
  assert.equal(upgradeLimit(UPGRADE_BY_ID.coldRoom, site('eastport', 3)), 0);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.expandedStorage, site('regional', 3)), 0);
  const n = network();
  n.openSite('regional');
  const r = createCommands(n.sites.get('regional')!).purchaseUpgrade('extraDock');
  assert.equal(r.ok, false);
  assert.equal(canBuyUpgrade(site('regional', 3), 'extraDock'), false);
  assert.equal(canBuyUpgrade(site('riverside'), 'extraDock'), true);
  assert.equal(canBuyUpgrade(site('riverside', undefined, { extraDock: 1 }), 'extraDock'), false);
  // the card names the dock a site would actually build, and a third charger only where there are two
  assert.equal(upgradeEffectText(UPGRADE_BY_ID.extraDock, 1, site('southfield')), 'Builds Dock 4');
  assert.equal(upgradeEffectText(UPGRADE_BY_ID.extraDock, 1, site('riverside')), 'Builds Dock 5');
  assert.equal(upgradeEffectText(UPGRADE_BY_ID.fastCharger, 1, site('southfield')), 'Charging +60% and a third charger');
  assert.equal(upgradeEffectText(UPGRADE_BY_ID.fastCharger, 1, site('eastport', 3)), 'Charging +60%');
  assert.equal(upgradeEffectText(UPGRADE_BY_ID.expandedStorage, 1, site('southfield')), '+20% warehouse capacity');
  assert.equal(upgradeEffectText(UPGRADE_BY_ID.expandedStorage, 1, site('southfield', 1)), '+33% warehouse capacity');
  assert.equal(upgradeEffectText(UPGRADE_BY_ID.expandedStorage, 1, site('riverside')), '+17% warehouse capacity');
  // the purchase toast repeats the card's line, not the generic effect text
  n.active.state.economy.cash = 1e6;
  n.spread(n.active.state);
  const buy = (id: UpgradeId) => createCommands(n.sites.get('southfield')!).purchaseUpgrade(id);
  assert.equal(buy('extraDock').message, 'Additional loading dock purchased. Builds Dock 4. Add a dock checker for the new door in the Staff tab.');
  assert.equal(buy('fastCharger').message, 'Forklift charger purchased. Charging +60% and a third charger');
  assert.equal(buy('expandedStorage').message, 'Expanded storage purchased. +20% warehouse capacity');
  assert.equal(buy('extraDock').message, 'Additional loading dock purchased. Builds Dock 5. Add a dock checker for the new door in the Staff tab.');
});

test('a whole network round-trips through a save', () => {
  const n = network();
  n.openSite('riverside');
  n.openSite('eastport');
  n.switchTo('riverside');
  runFor(n, 60);
  const active = n.active.state;
  const file = JSON.parse(JSON.stringify(makeSaveFile(active, DEFAULT_SETTINGS, n.states.filter((s) => s !== active))));
  const res = restoreSave(file)!;
  assert.ok(res);
  assert.equal(res.selectedSite, 'riverside');
  assert.deepEqual(res.others.map((s) => s.siteId).sort(), ['eastport', 'southfield']);
  const m = new Network([res.state, ...res.others], res.selectedSite);
  assert.equal(m.activeId, 'riverside');
  assert.equal(m.states.length, 3);
  assert.ok(m.states.every((s) => s.progress === m.progress), 'progress is one shared record again');
  assert.ok(m.states.every((s) => s.time === active.time));
  runFor(m, 10);
});

test('a single-site save from version 3 loads as a one-site network', () => {
  const s = createInitialState({ tutorial: false, seed: 3 });
  const file = JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS))) as Record<string, any>;
  file.version = 3;
  delete file.others;
  for (const t of Object.values<Record<string, unknown>>(file.state.trucks)) if (t.waitStartAt === -1e9) t.waitStartAt = -1;
  const res = restoreSave(file)!;
  assert.ok(res);
  assert.deepEqual(res.others, []);
  const t = Object.values(res.state.trucks).find((x) => x.id === 'TRK-2481')!;
  assert.ok(t.waitStartAt < -1e6, 'old -1 timestamps become NOT_SET');
});

test('the decision countdown reads in real seconds at the speed the clock runs while it waits', () => {
  assert.equal(realSecondsLeft(45, 1), 45);
  assert.equal(realSecondsLeft(45, 2), 23);
  assert.equal(realSecondsLeft(45, 4), 23, '4× eases to 2×, so it is never shorter than 8×');
  assert.equal(realSecondsLeft(45, 8), 23);
  assert.equal(realSecondsLeft(45, 0), 45, 'paused: what it will be at 1×');
  assert.equal(realSecondsLeft(0, 8), 0);
});

test('fast-forward (4× and 8×) eases to 2× while a decision is open on screen, and only for the site on screen', () => {
  const n = network();
  for (const ev of n.active.state.events) ev.resolved = true;
  n.speed = 8;
  assert.equal(n.effectiveSpeed(), 8);
  assert.equal(n.advance(0.1), 24, '8× runs 0.8 sim seconds in a tenth of a second');
  const ev = triggerEvent(makeContext(n.active.state, n.active.effects, TICK), 'trafficDelay') ?? triggerEvent(makeContext(n.active.state, n.active.effects, TICK), 'forkliftBreakdown');
  assert.ok(ev, 'a decision is open');
  assert.equal(n.effectiveSpeed(), FAST_FORWARD_DECISION_SPEED);
  assert.equal(n.advance(0.1), 6, 'eased to 2× while it waits');
  n.speed = 4;
  assert.equal(n.effectiveSpeed(), FAST_FORWARD_DECISION_SPEED, '4× eases too: it used to give half the reading time of 8×');
  n.speed = 2;
  assert.equal(n.effectiveSpeed(), 2, '2× and 1× are left alone');
  n.speed = 8;
  ev.resolved = true;
  assert.equal(n.effectiveSpeed(), 8, 'back to full speed once it is settled');
  // a decision at a site in the background takes its default there; it does not slow the clock
  n.openSite('riverside');
  n.switchTo('riverside');
  for (const e of n.active.state.events) e.resolved = true;
  ev.resolved = false;
  assert.equal(n.effectiveSpeed(), 8);
});
