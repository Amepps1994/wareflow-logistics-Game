import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { checkInvariants } from './invariants';
import { getLayout } from '../src/game/layout/siteLayout';
import { triggerEvent } from '../src/game/systems/eventSystem';
import {
  DEFAULT_SETTINGS,
  activeSaveSlot,
  checkSaveText,
  claimSlot,
  deleteSave,
  exportSave,
  importSave,
  latestSave,
  loadGame,
  makeSaveFile,
  restoreSave,
  saveFileName,
  saveGame,
  saveSlots,
  saveSummary,
  setActiveSaveSlot,
  slotOwnerKey,
  slotTakenElsewhere,
  withDeviceSettings,
} from '../src/game/save/saveSystem';
import { SAVE, TICK } from '../src/game/config/balance';
import { XP_CURVE } from '../src/game/config/levels';
import { Network } from '../src/game/simulation/Network';
import { createCommands } from '../src/game/simulation/commands';
import type { GameState } from '../src/types/game';

test('a save round-trips through JSON', () => {
  const h = harness();
  h.run(200, () => {
    for (const ev of h.s.events) if (!ev.resolved) h.cmd.resolveEvent(ev.id, ev.defaultOption);
    return false;
  });
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, { ...DEFAULT_SETTINGS, volume: 0.3 })));
  const res = restoreSave(file)!;
  assert.ok(res);
  assert.equal(res.state.time, h.s.time);
  assert.equal(res.state.economy.cash, h.s.economy.cash);
  assert.deepEqual(Object.keys(res.state.trucks).sort(), Object.keys(h.s.trucks).sort());
  assert.deepEqual(Object.keys(res.state.pallets).length, Object.keys(h.s.pallets).length);
  assert.equal(res.settings.volume, 0.3);
});

test('older saves are migrated forward and missing fields filled in', () => {
  const h = harness();
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  file.version = 1;
  for (const f of Object.values<Record<string, unknown>>(file.state.forklifts)) {
    delete f.parkedAt;
    delete f.idleSince;
  }
  delete file.state.lowStockAlerted;
  delete file.state.lastQueueAlert;
  // from before clients collected the stock they left
  for (const sh of Object.values<Record<string, unknown>>(file.state.shipments)) delete sh.collection;
  const res = restoreSave(file)!;
  assert.ok(res, 'v1 save accepted');
  for (const f of Object.values(res.state.forklifts)) assert.ok('parkedAt' in f && 'idleSince' in f);
  assert.ok(Array.isArray(res.state.lowStockAlerted));
  assert.ok(Object.keys(res.state.shipments).length > 0);
  for (const sh of Object.values(res.state.shipments)) assert.equal(sh.collection, false, `${sh.id} is an order of the site's`);
  assert.equal(res.state.schema, SAVE.version);
  // from before the forklifts-per-door setting: two, as it always was
  const old = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  delete old.state.settings.forkliftsPerDoor;
  assert.equal(restoreSave(old)!.state.settings.forkliftsPerDoor, 2);
});

test('a save from before fees were kept apart loads with none, and books the next one', () => {
  const h = harness();
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  delete file.state.economy.feesToday;
  delete file.state.economy.feesTotal;
  const res = restoreSave(file)!;
  assert.equal(res.state.economy.feesToday, 0);
  assert.equal(res.state.economy.feesTotal, 0);
  const sim = new Network([res.state]).active;
  assert.ok(createCommands(sim).trainShift('day').ok);
  assert.ok(sim.state.economy.feesToday > 0, 'a number, not NaN');
  assert.equal(sim.state.economy.feesTotal, sim.state.economy.feesToday);
});

test('a save from before booked wages were kept apart loads with the wages booked so far that day', () => {
  const h = harness();
  h.run(600);
  const paid = h.s.economy.wagesPaidToday;
  assert.ok(paid > 0, 'the set-up: wages on the books');
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  delete file.state.economy.wagesPaidToday;
  const res = restoreSave(file)!;
  assert.equal(res.state.economy.wagesPaidToday, paid, 'not $0 until midnight');
});

test('a decision saved before its paid option carried a price gets it back from the label', () => {
  const h = harness();
  const ev = triggerEvent(h.ctx(), 'dockFault')!;
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  const events = file.state.events as { id: string; options: Record<string, unknown>[] }[];
  for (const o of events.find((e) => e.id === ev.id)!.options) delete o.cost;
  const res = restoreSave(file)!;
  const saved = res.state.events.find((e) => e.id === ev.id)!;
  assert.equal(saved.options.find((o) => o.id === 'repair')?.cost, 800);
  assert.equal(saved.options.find((o) => o.id === 'schedule')?.cost, undefined);
});

test('saves from a newer version or with a broken state are refused', () => {
  const h = harness();
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  assert.equal(restoreSave({ ...file, version: SAVE.version + 1 }), null);
  assert.equal(restoreSave({ ...file, state: { nonsense: true } }), null);
  assert.equal(restoreSave('not a save'), null);
  assert.equal(restoreSave(null), null);
});

test('a hand-edited save with the wrong kinds of values loads with those parts made good, and runs', () => {
  const h = harness({ seed: 5 });
  h.run(60);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  const st = file.state;
  st.progress = null;
  st.events = null;
  st.notifications = null;
  st.stalls = 'none';
  st.economy.cash = '40000';
  st.economy.revenueTotal = null; // what JSON makes of Infinity
  st.day = 'three';
  st.tutorial = 7;
  st.settings = [];
  st.scheduler.nextEventAt = 'soon';
  const gone = Object.keys(st.trucks).at(-1)!;
  st.trucks[gone] = null;
  const text = JSON.stringify(file);
  assert.ok(checkSaveText(text).ok, 'it is still recognisably a save');
  const res = restoreSave(JSON.parse(text))!;
  assert.ok(res);
  const s = res.state;
  assert.ok(typeof s.economy.cash === 'number' && Number.isFinite(s.economy.cash), 'cash is a number again, not "40000" (which would grow into $NaN)');
  assert.equal(s.economy.revenueTotal, 0);
  assert.equal(s.day, 1);
  assert.deepEqual(s.progress, { level: 1, xp: 0, xpCurve: XP_CURVE.version, shipmentsCompleted: 0, devToolsUsed: false });
  assert.deepEqual(s.events, []);
  assert.deepEqual(s.notifications, []);
  assert.ok(Array.isArray(s.stalls));
  assert.equal(s.tutorial.active, false);
  assert.equal(s.settings.autopilot, true);
  assert.equal(typeof s.scheduler.nextEventAt, 'number');
  assert.ok(!(gone in s.trucks), 'a nulled truck is dropped rather than left to crash the yard');
  // and the game it describes can be played: the world builds, runs for a few minutes and the cash stays a number
  const net = new Network([s, ...res.others], res.selectedSite);
  for (let i = 0; i < Math.round(300 / TICK); i++) net.active.tick();
  assert.ok(Number.isFinite(net.active.state.economy.cash));
  assert.ok(net.active.state.time > 299);
});

test('a save with a racked pallet and a docked truck nulled loads with nothing still pointing at them, and the slot takes stock again', () => {
  const h = harness({ seed: 5 });
  h.run(60);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  const st = file.state;
  const slotId = 'R-1-1-1';
  const pallet = st.slots[slotId].palletId as string;
  const truck = Object.values<any>(st.trucks).find((t) => t.status === 'unloading');
  assert.ok(pallet && truck?.cargo.length, 'the set-up: a pallet in that rack slot and an inbound truck at a door with pallets still aboard');
  st.pallets[pallet] = null;
  st.trucks[truck.id] = null;
  const res = restoreSave(JSON.parse(JSON.stringify(file)))!;
  assert.ok(res);
  const gone = new Set<string>([pallet, truck.id, ...truck.cargo]);
  const stale = (id: string | null | undefined) => !!id && gone.has(id);
  const nothingPointsAtThem = (s: GameState) => {
    for (const x of Object.values(s.slots)) assert.ok(!stale(x.palletId) && !stale(x.reservedBy), 'a slot still holds what is gone');
    for (const k of Object.values(s.tasks)) assert.ok(!stale(k.palletId) && !stale(k.truckId), `${k.id} still works on what is gone`);
    for (const d of Object.values(s.docks)) assert.ok(!stale(d.truckId) && !d.queue.some(stale), `${d.id} still waits for the truck`);
    for (const t of Object.values(s.trucks)) assert.ok(!t.cargo.some(stale));
    for (const f of Object.values(s.forklifts)) assert.ok(!stale(f.carried));
    for (const sh of Object.values(s.shipments)) {
      assert.ok(!sh.palletIds.some(stale), `${sh.id} still lists a pallet that is gone`);
      const over = sh.status === 'delivered' || sh.status === 'cancelled' || sh.status === 'inTransit';
      if (sh.truckId && !s.trucks[sh.truckId]) assert.ok(over, `${sh.id} is ${sh.status}, waiting on a truck that is gone`);
    }
    assert.ok(!s.stalls.some(stale) && !stale(s.gate.entryTruck));
  };
  const s = res.state;
  nothingPointsAtThem(s);
  assert.equal(s.slots[slotId]!.palletId, null, 'the rack slot is free, not taken for the rest of the career');
  assert.equal(s.docks[truck.assignedDock]!.status, 'available', 'the door the truck stood at is free');
  assert.equal(s.shipments[truck.shipmentId]!.status, 'cancelled', 'its delivery is over, like one whose truck was turned away');
  // the slot can be used: a forklift with a pallet on its hands is sent there, and the pallet lands
  const net = new Network([s, ...res.others], res.selectedSite);
  const cmd = createCommands(net.active);
  const f = Object.values(net.active.state.forklifts).find((x) => x.taskId && net.active.state.tasks[x.taskId]?.palletId);
  assert.ok(f, 'a forklift with a pallet on its hands');
  const pid = net.active.state.tasks[f.taskId!]!.palletId;
  const r = cmd.forkliftStoreAt(f.id, slotId);
  assert.ok(r.ok, `the slot takes a pallet again: ${r.message}`);
  let landed = false;
  for (let i = 0; i < Math.round(600 / TICK); i++) {
    net.active.tick();
    landed ||= net.active.state.slots[slotId]!.palletId === pid;
  }
  assert.ok(landed, 'the pallet was put in the slot');
  const after = net.active.state;
  nothingPointsAtThem(after);
  assert.ok(Number.isFinite(after.economy.cash));
});

test('a pallet lifted off a truck that has since left is still carried to its rack slot after a load', () => {
  const h = harness();
  // the last pallet comes off TRK-2481, which drives off while the forklift is still on its way to the racks
  const carrying = () =>
    Object.values(h.s.tasks).find((k) => k.type === 'unload' && k.status === 'active' && k.truckId === 'TRK-2481' && h.s.pallets[k.palletId ?? '']?.loc.kind === 'forklift');
  assert.ok(h.run(600, () => h.s.trucks['TRK-2481']?.cargo.length === 0 && !!carrying()), 'the set-up: the last pallet on the forks');
  const task = carrying()!;
  const slot = task.destSlot!;
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  // saved once the truck has left the map
  delete file.state.trucks['TRK-2481'];
  for (const d of Object.values<any>(file.state.docks)) if (d.truckId === 'TRK-2481') d.truckId = null;
  const s = restoreSave(file)!.state;
  // it used to drop the job, so the pallet was set down in a staging lane and its rack slot let go
  const kept = s.tasks[task.id];
  assert.ok(kept, 'the job is kept');
  assert.equal(kept.truckId, null, 'and no longer points at the truck');
  assert.equal(s.forklifts[task.forkliftId!]!.taskId, task.id);
  assert.equal(s.slots[slot]!.reservedBy, task.id);
  const net = new Network([s]);
  for (let i = 0; i < Math.round(120 / TICK) && s.slots[slot]!.palletId !== task.palletId; i++) net.active.tick();
  assert.equal(s.slots[slot]!.palletId, task.palletId, 'the pallet lands in its rack slot');
});

test('a version 4 save (before staff, the yard tractor and storage strategies) loads with a crew on duty', () => {
  const h = harness();
  h.run(30);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, unknown> & { state: Record<string, unknown> & { forklifts: Record<string, Record<string, unknown>> } };
  file.version = 4;
  for (const k of ['staff', 'staffing', 'yard', 'slotting']) delete file.state[k];
  for (const f of Object.values(file.state.forklifts)) delete f.driverId;
  const res = restoreSave(file)!;
  assert.ok(res, 'it loads');
  assert.equal(res.state.schema, SAVE.version);
  assert.equal(res.state.slotting.strategy, 'nearest');
  assert.equal(res.state.yard.tractor, null);
  assert.ok(Object.values(res.state.forklifts).every((f) => f.driverId && res.state.staff[f.driverId]?.status === 'working'));
});

/** A Map-backed stand-in for the browser's localStorage. */
function fakeStorage(): Storage & { data: Map<string, string> } {
  const data = new Map<string, string>();
  return {
    data,
    get length() {
      return data.size;
    },
    clear: () => data.clear(),
    getItem: (k: string) => data.get(k) ?? null,
    key: (i: number) => [...data.keys()][i] ?? null,
    removeItem: (k: string) => void data.delete(k),
    setItem: (k: string, v: string) => void data.set(k, String(v)),
  };
}

function withStorage(fn: (ls: ReturnType<typeof fakeStorage>) => void): void {
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  const ls = fakeStorage();
  g.localStorage = ls;
  try {
    fn(ls);
  } finally {
    g.localStorage = before;
    setActiveSaveSlot(1);
  }
}

test('three save slots: slot 1 is the save from before slots, and each slot keeps its own career', () => {
  withStorage((ls) => {
    const a = harness({ seed: 1 });
    const b = harness({ seed: 2 });
    b.s.economy.cash = 12345;
    // a save written before slots existed shows up in slot 1
    ls.setItem(SAVE.key, JSON.stringify(makeSaveFile(a.s, DEFAULT_SETTINGS)));
    assert.equal(activeSaveSlot(), 1);
    assert.deepEqual(
      saveSlots().map((x) => x.used),
      [true, false, false],
    );
    assert.ok(saveGame(b.s, DEFAULT_SETTINGS, [], 2));
    assert.ok(ls.getItem(`${SAVE.key}.2`), 'slot 2 has its own key');
    assert.equal(loadGame(1)!.state.seed, 1, 'slot 1 untouched');
    assert.equal(loadGame(2)!.state.economy.cash, 12345);
    const slots = saveSlots();
    assert.deepEqual(
      slots.map((x) => x.summary?.slot ?? null),
      [1, 2, null],
    );
    // the active slot is where saves go by default
    setActiveSaveSlot(3);
    assert.ok(saveGame(a.s, DEFAULT_SETTINGS));
    assert.equal(saveSummary(3)!.slot, 3);
    setActiveSaveSlot(7);
    assert.equal(activeSaveSlot(), 3, 'no such slot');
    deleteSave(2);
    assert.deepEqual(
      saveSlots().map((x) => x.used),
      [true, false, true],
    );
  });
});

test('a save from before the developer-tools mark loads unmarked; a marked career says so on its saved game', () => {
  const h = harness();
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  delete file.state.progress.devToolsUsed;
  assert.equal(restoreSave(file)!.state.progress.devToolsUsed, false);
  file.state.progress.devToolsUsed = 'yes';
  assert.equal(restoreSave(file)!.state.progress.devToolsUsed, false, 'only a real true counts');
  withStorage(() => {
    assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], 1));
    assert.equal(saveSummary(1)!.devToolsUsed, false);
    h.cmd.debug.addCash(1000);
    assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], 2));
    assert.equal(saveSummary(2)!.devToolsUsed, true, 'the title screen shows Developer tools used');
  });
});

test('Continue picks the most recently saved career this version can load', () => {
  withStorage((ls) => {
    const h = harness();
    const at = (iso: string, version: number = SAVE.version) => JSON.stringify({ ...makeSaveFile(h.s, DEFAULT_SETTINGS), savedAt: iso, version });
    ls.setItem(SAVE.key, at('2026-10-01T10:00:00Z'));
    ls.setItem(`${SAVE.key}.2`, at('2026-10-03T10:00:00Z'));
    ls.setItem(`${SAVE.key}.3`, at('2026-10-05T10:00:00Z', SAVE.version + 1));
    assert.equal(latestSave()!.slot, 2, 'a save from a newer version is skipped');
  });
});

test('an unreadable save keeps its slot and goes to that slot’s backup when loaded', () => {
  withStorage((ls) => {
    ls.setItem(`${SAVE.key}.2`, '{ broken');
    const slot = saveSlots()[1]!;
    assert.equal(slot.used, true, 'a new game will not take the slot without asking');
    assert.equal(slot.summary, null);
    assert.equal(loadGame(2), null);
    assert.equal(ls.getItem(`${SAVE.key}.2.backup`), '{ broken');
    assert.equal(ls.getItem(SAVE.backupKey), null, 'slot 1’s backup untouched');
  });
});

test('loading a save keeps this computer’s display settings and the player’s own', () => {
  const saved = { ...DEFAULT_SETTINGS, volume: 0.2, labels: 'all' as const, graphics: 'high' as const, dayNight: true, frameCap: 0 as const, showFps: false, pauseInBackground: false, pauseForDecisions: false, autoUpdate: true };
  const current = { ...DEFAULT_SETTINGS, volume: 0.9, sound: false, ambience: false, reducedMotion: true, edgePan: true, graphics: 'low' as const, dayNight: false, frameCap: 30 as const, showFps: true, pauseInBackground: true, pauseForDecisions: true, autoUpdate: false };
  const out = withDeviceSettings(saved, current);
  assert.equal(out.labels, 'all', 'career settings come from the save');
  assert.equal(out.volume, 0.9, 'the sound level belongs to whoever plays here, not to the career');
  assert.equal(out.sound, false, 'a muted game stays muted when another career is loaded');
  assert.equal(out.ambience, false);
  assert.equal(out.reducedMotion, true, 'reduced motion is a preference of the person, not of the career');
  assert.equal(out.edgePan, true);
  assert.equal(out.graphics, 'low');
  assert.equal(out.dayNight, false, 'day and night belongs to the computer');
  // a save from before day and night had no such setting: this computer's choice stands
  const old = { ...saved } as Partial<typeof saved>;
  delete old.dayNight;
  assert.equal(withDeviceSettings(old as typeof saved, DEFAULT_SETTINGS).dayNight, true);
  assert.equal(out.frameCap, 30);
  assert.equal(out.showFps, true);
  assert.equal(out.pauseInBackground, true);
  assert.equal(out.pauseForDecisions, true, 'pausing for decisions is a habit of whoever plays here, not of the career');
  assert.equal(out.autoUpdate, false, 'automatic updates belong to the computer');
});

test('a save exported to a file imports into another slot unchanged', () => {
  withStorage((ls) => {
    const a = harness({ seed: 3 });
    a.s.economy.cash = 54321;
    assert.ok(saveGame(a.s, DEFAULT_SETTINGS, [], 1));
    assert.equal(exportSave(2), null, 'nothing to export from an empty slot');
    const text = exportSave(1)!;
    assert.equal(text, ls.getItem(SAVE.key), 'the file is the save as stored');
    assert.match(saveFileName(1, saveSummary(1)), /^WareFlow slot 1, day 1\.json$/);
    const res = importSave(text, 3);
    assert.ok(res.ok && res.summary.day === 1 && res.summary.sites === 1);
    assert.equal(loadGame(3)!.state.economy.cash, 54321);
  });
});

test('an import that is not a usable save is refused and stores nothing', () => {
  withStorage((ls) => {
    const a = harness({ seed: 4 });
    const newer = JSON.stringify({ ...makeSaveFile(a.s, DEFAULT_SETTINGS), version: SAVE.version + 1 });
    const bad = [
      ['not json at all', /not a WareFlow save/],
      ['{"hello": "world"}', /not a WareFlow save/],
      [JSON.stringify({ version: SAVE.version, state: { time: 'soon' } }), /not a WareFlow save/],
      [newer, /newer version/],
    ] as const;
    for (const [text, why] of bad) {
      const check = checkSaveText(text);
      assert.ok(!check.ok && why.test(check.message), `${text.slice(0, 30)}: ${check.ok ? 'accepted' : check.message}`);
      assert.equal(importSave(text, 2).ok, false);
    }
    assert.equal(ls.data.size, 0, 'no slot was written');
  });
});

test('two tabs on one career: the tab that started or loaded it last owns the slot, and an older tab can no longer save over it', () => {
  withStorage((ls) => {
    const h = harness({ seed: 6 });
    // a slot nobody has claimed (a save from before owners, or a test) can be written by anyone
    assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], 1));
    assert.equal(slotTakenElsewhere(1), false);
    claimSlot(1);
    assert.ok(ls.getItem(slotOwnerKey(1)), 'the claim is stored next to the save');
    assert.equal(slotTakenElsewhere(1), false, 'this tab owns it');
    h.s.economy.cash = 111;
    assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], 1));
    // the player presses Continue on the same career in another tab, which claims it and saves its progress
    ls.setItem(slotOwnerKey(1), 'another-tab');
    const theirs = ls.getItem(SAVE.key);
    assert.equal(slotTakenElsewhere(1), true);
    h.s.economy.cash = 222;
    assert.equal(saveGame(h.s, DEFAULT_SETTINGS, [], 1), false, 'the older tab is refused');
    assert.equal(ls.getItem(SAVE.key), theirs, 'the newer tab’s save is untouched');
    assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], 2), 'other slots are not affected');
    // loading the career here again takes it back
    claimSlot(1);
    assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], 1));
    assert.equal(loadGame(1)!.state.economy.cash, 222);
    // an import replaces the career in a slot: a tab still playing that career must not write it back over the import
    ls.setItem(slotOwnerKey(3), 'another-tab');
    assert.ok(importSave(exportSave(1)!, 3).ok);
    assert.notEqual(ls.getItem(slotOwnerKey(3)), 'another-tab', 'the import claimed slot 3');
    assert.equal(slotTakenElsewhere(3), false);
  });
});

test('slot claims never stop a save where storage is missing or the claim cannot be read', () => {
  // a private window or a sandboxed preview: no storage at all
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  g.localStorage = undefined;
  try {
    claimSlot(1);
    assert.equal(slotTakenElsewhere(1), false);
  } finally {
    g.localStorage = before;
  }
  // storage that refuses to read the claim: the save goes ahead as it did before claims existed
  withStorage((ls) => {
    ls.getItem = (k: string) => {
      if (k.endsWith('.owner')) throw new Error('blocked');
      return ls.data.get(k) ?? null;
    };
    assert.equal(slotTakenElsewhere(1), false);
    assert.ok(saveGame(harness().s, DEFAULT_SETTINGS, [], 1));
    assert.ok(ls.data.get(SAVE.key));
  });
});

test('a cage in the hands of a sorter who is gone (or not pushing it) is set down in a row as the save loads, its booking cleared', () => {
  const h = harness({ start: 'unit' });
  quiet(h.s);
  const s = h.s;
  const L = getLayout(s);
  const stocked = Object.values(s.pallets).find((p) => p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack')!;
  const from = stocked.loc.kind === 'slot' ? stocked.loc.slotId : '';
  s.slots[from]!.palletId = null;
  stocked.loc = { kind: 'staff', memberId: 'ST-999' };
  const booked = L.rackSlotIds.find((id) => !s.slots[id]!.palletId && !s.slots[id]!.reservedBy)!;
  s.slots[booked]!.reservedBy = 'push:ST-999';
  const before = Object.keys(s.pallets).length;
  const res = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS))))!;
  const p = res.state.pallets[stocked.id]!;
  assert.ok(p, 'the cage is kept');
  assert.equal(p.loc.kind, 'slot');
  assert.equal(Object.keys(res.state.pallets).length, before);
  assert.ok(!Object.values(res.state.slots).some((st) => st.reservedBy?.startsWith('push:')));
  assert.deepEqual(checkInvariants(res.state), []);
});
