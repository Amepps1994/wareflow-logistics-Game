import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { BREAKROOM_LEVELS, BREAK_SEATS, WELFARE, breakSeats, welfarePaceOf } from '../src/game/config/welfare';
import { UPGRADE_BY_ID } from '../src/game/config/upgrades';
import { upgradeLimit } from '../src/game/config/sites';
import { BREAK_SLOTS } from '../src/game/layout/walkways';
import { doorPace, gateFactor, members, operatorPace, siteWelfare, welfareChanged, welfarePace } from '../src/game/systems/staffSystem';
import { staffView } from '../src/game/ui-model/staff';
import type { GameState } from '../src/types/game';

/** Everyone a rookie with a trait that does not change the pace of their work. */
function plain(s: GameState): void {
  for (const m of members(s)) {
    m.trait = 'quickLearner';
    m.xp = 0;
  }
}

test('the breakroom is built in two stages as the building grows, and seats more people', () => {
  assert.equal(BREAK_SEATS[0], 8);
  assert.ok(BREAK_SLOTS.length >= breakSeats(2), 'a seat position for every seat');
  const h = harness({ start: 'unit' });
  const def = UPGRADE_BY_ID.breakroom;
  assert.equal(upgradeLimit(def, h.s), 0, 'no room for it in a small unit');
  h.s.economy.cash = 100000;
  assert.equal(h.cmd.purchaseUpgrade('breakroom').ok, false);
  h.s.building = { size: 2, expansions: 1 };
  assert.ok(h.cmd.purchaseUpgrade('breakroom').ok);
  assert.equal(breakSeats(h.s.upgrades.breakroom!), BREAKROOM_LEVELS[0]!.seats);
  assert.equal(h.cmd.purchaseUpgrade('breakroom').ok, false, 'the welfare suite needs a distribution centre');
  h.s.building = { size: 3, expansions: 2 };
  assert.ok(h.cmd.purchaseUpgrade('breakroom').ok);
  assert.equal(breakSeats(2), BREAKROOM_LEVELS[1]!.seats);
  assert.ok(h.s.notifications.some((n) => n.title === 'Upgrade: Staff breakroom'));
});

test('welfare starts neutral, the breakroom and a manager raise it, a full car park and a crowded break area lower it', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  const w0 = siteWelfare(s);
  assert.equal(w0.score, WELFARE.base);
  assert.equal(w0.pace, 1, 'a new site works at the pace the game was built on');
  assert.equal(welfarePaceOf(WELFARE.neutral), 1);
  assert.equal(welfarePaceOf(100), WELFARE.paceMax);
  assert.equal(welfarePaceOf(0), WELFARE.paceMin);
  s.upgrades.breakroom = 1;
  h.run(1);
  assert.equal(siteWelfare(s).score, WELFARE.base + WELFARE.breakroom[1]!);
  s.upgrades.breakroom = 2;
  s.upgrades.siteOffice = 3;
  assert.ok(h.cmd.setOfficeCount('manager', 1).ok);
  h.run(1);
  assert.equal(siteWelfare(s).score, WELFARE.base + WELFARE.breakroom[2]! + WELFARE.manager);
  assert.ok(siteWelfare(s).pace > 1);
  // the car park ran out today
  s.carPark.overflowToday = 2;
  h.run(1);
  assert.equal(siteWelfare(s).score, WELFARE.base + WELFARE.breakroom[2]! + WELFARE.manager - 2 * WELFARE.roadEach);
  s.carPark.overflowToday = 20;
  h.run(1);
  assert.equal(siteWelfare(s).score, WELFARE.base + WELFARE.breakroom[2]! + WELFARE.manager - WELFARE.roadCap);
  assert.ok(siteWelfare(s).reasons.some((r) => r.label.includes('parked on the road')));
  // more people on break than seats (set by hand: the staff system would send them to their posts)
  s.carPark.overflowToday = 0;
  s.upgrades.breakroom = 0;
  for (const m of members(s)) {
    m.status = 'idle';
    m.post = { kind: 'break', slot: 0 };
  }
  welfareChanged(s);
  assert.ok(siteWelfare(s).reasons.some((r) => r.delta === -WELFARE.crowded), 'crowded');
  const v = staffView(s);
  assert.ok(v.issues.some((i) => i.key === 'seats'));
  assert.equal(v.welfare.seats, 8);
});

test('welfare sets the pace of the work on the floor', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  plain(s);
  const f = s.forklifts['FL-01']!;
  const pace0 = welfarePace(s);
  assert.equal(pace0, 1);
  assert.ok(Math.abs(operatorPace(s, f).drive - pace0) < 1e-9);
  assert.ok(Math.abs(doorPace(s, 'D1') - pace0) < 1e-9, 'the checker at Dock 1 works at the welfare pace');
  assert.ok(Math.abs(gateFactor(s) - 1 / pace0) < 1e-9);
  s.upgrades.breakroom = 2;
  h.run(1);
  const pace1 = welfarePace(s);
  assert.ok(pace1 > pace0);
  assert.ok(Math.abs(operatorPace(s, f).drive - pace1) < 1e-9);
  assert.ok(Math.abs(operatorPace(s, f).handling - pace1) < 1e-9);
  assert.ok(gateFactor(s) < 1 / pace0);
});
