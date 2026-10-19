/**
 * Career run: a simple player on top of the autopilot, for pacing the
 * progression and the economy. Every ten game minutes it accepts the most
 * valuable offer that keeps the estimated workload under a limit (and every
 * renewal that does), and buys a forklift, a dock or rack space when the
 * load calls for it and the cash allows, and grows the warehouse as soon as
 * it may and can afford it with some cash to spare. Events take their
 * defaults, unless the sixth argument is `decide`: then it answers each with
 * its first option when the cash allows, as an attentive player would. With
 * `save` as the seventh, once it reaches the level that opens the second site
 * it buys nothing more (bar rack space when the racks are nearly full) until
 * it has the cash to open it, and says when that was. With `expand` instead it
 * also opens the second site then (without growing the first warehouse
 * before it), and runs both sites by the same rules from there. It
 * starts as a new career does, in the small van unit, unless the fifth
 * argument is `classic` (the three-dock building from before warehouse
 * sizes). `network` as the eighth runs the career as the game does, through
 * the site network (goals, the daily target and their rewards included);
 * `expand` always does, so compare it with `grow network`. `hybrid` instead of
 * `expand` grows the first warehouse once (out of the van unit) before it
 * starts saving for the second site, then opens it as `expand` does.
 *
 * The last line, `summary-json: {...}`, has the run's numbers for tables
 * (revenue, costs, penalties, the lowest cash after the first game hour, the
 * capital spent on upgrades, sizes and sites, levels, reputation, on time).
 * `--save=<file>` (anywhere after the arguments) also writes the career as a
 * saved game at the end: a site earned by playing, for screenshots.
 *
 * Reports every few game hours (level, XP, cash, profit, on-time share,
 * workload, clients, and what moved reputation that day) and, at the end,
 * when each level was reached.
 *
 * Usage: npm run sim:career -- [gameHours=48] [seed=20481] [maxLoad=0.85] [reportEvery=4] [unit|classic] [decide|defaults] [grow|save|expand] [network]
 * (maxLoad is the rush-hour workload, as the Contracts tab shows it.)
 */
import { createInitialState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { Network } from '../src/game/simulation/Network';
import { createCommands, type Commands } from '../src/game/simulation/commands';
import { getLayout } from '../src/game/layout/siteLayout';
import { storageCounts } from '../src/game/simulation/helpers';
import { dockUtilization, forkliftUtilization, onTimeRate } from '../src/game/systems/metricsSystem';
import { dailyValue, missingFor, workload } from '../src/game/systems/contractSystem';
import { UPGRADES, upgradeCost } from '../src/game/config/upgrades';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { WORKLOAD } from '../src/game/config/contracts';
import { SITES, canBuyUpgrade, effectiveFixtures } from '../src/game/config/sites';
import { growBlocker, nextSize } from '../src/game/config/warehouse';
import { clockString } from '../src/utils/format';
import type { ContractTerms, GameState, UpgradeId } from '../src/types/game';
import { DEFAULT_SETTINGS, makeSaveFile } from '../src/game/save/saveSystem';
import { writeFileSync } from 'node:fs';

const rawArgv = ((globalThis as { process?: { argv: string[] } }).process?.argv ?? []).slice(2);
const saveOut = rawArgv.find((a) => a.startsWith('--save='))?.slice(7);
const argv = rawArgv.filter((a) => !a.startsWith('--save='));
const hours = Number(argv[0] ?? 48);
const seed = Number(argv[1] || 20481);
const maxLoad = Number(argv[2] || 0.85);
const reportEvery = Number(argv[3] || 4);
const start = argv[4] === 'classic' ? 'classic' : 'unit';
/** `decide`: answer each event with its first (primary) option when the cash allows; otherwise every event takes its default. */
const decide = argv[5] === 'decide';
/** `expand`: as `save`, and open the second site once the cash is there, then run both. */
const hybrid = argv[6] === 'hybrid';
const expand = argv[6] === 'expand' || hybrid;
/** `save`: from the level that opens the second site, save up for it instead of buying more. */
const saveForSite = argv[6] === 'save' || expand;
const second = SITES.find((x) => x.openCost > 0)!;
let affordAt: number | null = null;
let openedAt: number | null = null;

const first = createInitialState({ tutorial: false, seed, start });
/** The site network, as the game runs a career (null: the first site's simulation on its own, as before). */
const net = expand || argv[7] === 'network' ? new Network([first]) : null;
const home = net ? net.active : new Simulation(first);
const commands = new Map<Simulation, Commands>();
const commandsFor = (x: Simulation): Commands => {
  let c = commands.get(x);
  if (!c) commands.set(x, (c = createCommands(x)));
  return c;
};
/** The site the player is deciding for (the first, unless the loop below is going round the sites). */
let sim = home;
let cmd = commandsFor(home);
const s = (): GameState => sim.state;
const sims = (): Simulation[] => (net ? net.order().map((id) => net.sites.get(id)!) : [home]);
const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

const log: string[] = [];
const levelAt: Record<number, number> = { 1: 0 };
const tally = { accepted: 0, renewed: 0, declined: 0, bought: [] as string[] };
/** Pacing marks: the first paid delivery and the first contract signed (game seconds). */
const firsts: { paid: number | null; contract: number | null } = { paid: null, contract: null };
/**
 * When something new to decide came up: a decision card, a contract offer, a level, an upgrade or the warehouse's next
 * size coming within reach of the cash. The longest stretch without one is the passive play a player would sit
 * through (at whatever speed they choose).
 */
const choiceAt: number[] = [0];
/** The same without the contract offers: a decision card, a level, an upgrade or a size newly in reach. */
const majorAt: number[] = [0];
const seenEvents = new Set<string>();
const seenOffers = new Set<string>();
const affordable = new Set<string>();

/** Workload if `terms` replaced the terms of contract `id` (a renewal), or were added. */
function loadWith(terms: ContractTerms, replaces: string | null): number {
  const c = replaces ? s().contracts.active[replaces] : undefined;
  if (!c) return workload(s(), terms).peak;
  const old = c.terms;
  c.terms = terms;
  try {
    return workload(s()).peak;
  } finally {
    c.terms = old;
  }
}

/** Forklift and dock load with `terms` added and `forklifts`/`docks` more of each. */
function loadIfBought(terms: ContractTerms, forklifts: number, docks: number): { fl: number; dk: number } {
  const w = workload(s(), terms);
  const n = Object.keys(s().forklifts).length;
  const d = effectiveFixtures(s()).docks;
  return { fl: (w.peakForklifts * Math.pow(n, WORKLOAD.fleetExponent)) / Math.pow(n + forklifts, WORKLOAD.fleetExponent), dk: (w.peakDocks * d) / (d + docks) };
}

/** Upgrades that would make room for an offer (at most one forklift and one dock), if they are affordable. */
function roomFor(terms: ContractTerms): UpgradeId[] | null {
  for (const [f, d] of [[1, 0], [0, 1], [1, 1]] as const) {
    const l = loadIfBought(terms, f, d);
    if (Math.max(l.fl, l.dk) > maxLoad) continue;
    const ids: UpgradeId[] = [...(f ? (['buyForklift'] as const) : []), ...(d ? (['extraDock'] as const) : [])];
    // a small unit has no room for another dock: that offer waits until the building grows
    if (ids.some((id) => !canBuyUpgrade(s(), id))) continue;
    const cost = ids.reduce((a, id) => {
      const def = UPGRADES.find((u) => u.id === id)!;
      const lvl = s().upgrades[id] ?? 0;
      return lvl >= def.maxLevel ? Infinity : a + upgradeCost(def, lvl);
    }, 0);
    if (s().economy.cash >= cost + 4000) return ids;
  }
  return null;
}

function decideOffers(): void {
  const offers = [...s().contracts.offers].sort((a, b) => dailyValue(b.terms) - dailyValue(a.terms));
  for (const o of offers) {
    if (missingFor(s(), o.skus)) continue;
    const load = loadWith(o.terms, o.renewalOf);
    if (load > maxLoad + (o.renewalOf ? 0.05 : 0)) {
      // a player makes room for a good client: another forklift or dock
      const ids = o.renewalOf || saving() ? null : roomFor(o.terms);
      if (!ids) continue;
      for (const id of ids) buy(id, 0);
    }
    const r = cmd.acceptOffer(o.id);
    if (!r.ok) continue;
    if (o.renewalOf) tally.renewed++;
    else tally.accepted++;
    firsts.contract ??= s().time;
    log.push(`  ${clockString(s().time)} d${s().day} ${o.renewalOf ? 'renewed' : 'signed'} ${o.client} (load ${Math.round(load * 100)}%, $${dailyValue(o.terms)}/day)`);
    return; // one decision at a time: the workload has changed
  }
}

function buy(id: UpgradeId, reserve: number): boolean {
  const def = UPGRADES.find((u) => u.id === id)!;
  const lvl = s().upgrades[id] ?? 0;
  if (lvl >= def.maxLevel || s().progress.level < def.requiresLevel) return false;
  const cost = upgradeCost(def, lvl);
  if (s().economy.cash < cost + reserve) return false;
  const r = cmd.purchaseUpgrade(id);
  if (r.ok) {
    capital.spent += cost;
    tally.bought.push(`${id}@d${s().day} ${clockString(s().time)}`);
    log.push(`  ${clockString(s().time)} d${s().day} bought ${def.name} ($${cost})`);
  }
  return r.ok;
}

/** Saving for the second site: it may open, and the cash is not there yet (with `expand`: it is not open yet). */
function saving(): boolean {
  // hybrid: the first site grows out of the van unit first
  if (hybrid && sim === home && (home.state.building?.size ?? 99) < 2) return false;
  return saveForSite && (expand ? openedAt === null : affordAt === null) && s().progress.level >= second.unlockLevel;
}

/** Cash spent on upgrades, warehouse sizes and sites (capital), and the lowest cash after the first game hour (runway). */
const capital = { spent: 0, minCash: Infinity };

/** Revenue, and costs with penalties, over every open site so far. */
function totals(): { rev: number; cost: number } {
  return sims().reduce((a, x) => ({ rev: a.rev + x.state.economy.revenueTotal, cost: a.cost + x.state.economy.costsTotal + x.state.economy.penaltiesTotal }), { rev: 0, cost: 0 });
}

function decideUpgrades(): void {
  if (saving()) {
    const L = getLayout(s());
    const c = storageCounts(s(), L);
    if (c.capacity && c.used / c.capacity > 0.95) buy('expandedStorage', 3000);
    return;
  }
  // grow the building as soon as it may, with a cushion left for wages
  const next = nextSize(s());
  if (next && !growBlocker(s(), s().progress.level, s().reputation) && s().economy.cash >= next.cost + 8000) {
    const r = cmd.expandWarehouse();
    if (r.ok) {
      capital.spent += next.cost;
      tally.bought.push(`grow to ${next.name}@d${s().day} ${clockString(s().time)}`);
      log.push(`  ${clockString(s().time)} d${s().day} grew into a ${next.name.toLowerCase()} ($${next.cost})`);
      return;
    }
  }
  const w = workload(s());
  const L = getLayout(s());
  const c = storageCounts(s(), L);
  if (c.capacity && c.used / c.capacity > 0.85 && buy('expandedStorage', 3000)) return;
  if (w.peakForklifts > maxLoad - 0.05 && buy('buyForklift', 4000)) return;
  if (w.peakDocks > maxLoad - 0.05 && buy('extraDock', 4000)) return;
  // nothing pressing: chargers and speed when the cash is plentiful
  if (s().economy.cash > 40000) {
    if (buy('fastCharger', 20000)) return;
    if (buy('forkliftSpeed', 25000)) return;
    if (buy('yardTractor', 25000)) return;
  }
}

const t0 = Date.now();
let lastDone = 0;
let lastDoneAt = 0;
let stuckWarned = false;
let lastCash = s().economy.cash;
let lastRev = totals().rev;
let lastCost = totals().cost;
console.log(`career: ${hours} game hours, seed ${seed}, accept offers up to ${Math.round(maxLoad * 100)}% rush-hour workload, ${start === 'unit' ? 'from the small van unit' : 'from the classic three-dock building'}`);
console.log('time     lvl    xp     cash   rev/h  cost/h profit/h onTime  rep  fl%  dk%  clients offers');
const totalTicks = Math.round(hours * HOUR * 30);
for (let i = 0; i < totalTicks; i++) {
  if (net) net.tick();
  else home.tick();
  if (i % 60 === 0) (net ?? home).drainEffects();
  for (const x of sims()) {
    for (const ev of x.state.events) {
      if (ev.resolved) continue;
      const primary = ev.options.find((o) => o.tone === 'primary');
      if (decide && primary && x.state.economy.cash - (primary.cost ?? 0) > 4000 && commandsFor(x).resolveEvent(ev.id, primary.id).ok) continue;
      ev.expiresAt = x.state.time;
    }
  }
  if (s().progress.level > Object.keys(levelAt).length) {
    levelAt[s().progress.level] = s().time;
    choiceAt.push(s().time);
    majorAt.push(s().time);
  }
  if (firsts.paid === null && s().progress.shipmentsCompleted > 0 && s().economy.revenueTotal > 0) firsts.paid = s().time;
  if (i % 300 === 0 && s().time > HOUR) capital.minCash = Math.min(capital.minCash, s().economy.cash);
  if (i % 300 === 0) {
    // new things to decide: a card, an offer, an upgrade or the next size the cash now reaches (an offer alone is the
    // routine kind: they come every half hour or so)
    let fresh = false;
    let offer = false;
    for (const ev of s().events) if (!seenEvents.has(ev.id) && seenEvents.add(ev.id) && ev.options.length > 1) fresh = true;
    for (const o of s().contracts.offers) if (!seenOffers.has(o.id) && seenOffers.add(o.id)) offer = true;
    for (const def of UPGRADES) {
      const lvl = s().upgrades[def.id] ?? 0;
      const key = `${def.id}:${lvl}`;
      if (affordable.has(key) || lvl >= def.maxLevel || !canBuyUpgrade(s(), def.id) || s().progress.level < def.requiresLevel) continue;
      if (s().economy.cash >= upgradeCost(def, lvl)) {
        affordable.add(key);
        fresh = true;
      }
    }
    const grow = nextSize(s());
    if (grow && !affordable.has(`size:${grow.name}`) && !growBlocker(s(), s().progress.level, s().reputation) && s().economy.cash >= grow.cost) {
      affordable.add(`size:${grow.name}`);
      fresh = true;
    }
    if (fresh || offer) choiceAt.push(s().time);
    if (fresh) majorAt.push(s().time);
  }
  if (affordAt === null && s().progress.level >= second.unlockLevel && s().economy.cash >= second.openCost && s().reputation >= second.minReputation) {
    affordAt = s().time;
    log.push(`  ${clockString(s().time)} d${s().day} could open ${second.name} ($${second.openCost}) from here`);
  }
  // expanding: open it as soon as the cash is there with a cushion for wages
  if (expand && net && openedAt === null && affordAt !== null && s().economy.cash >= second.openCost + 4000 && i % 300 === 0 && !(hybrid && (home.state.building?.size ?? 99) < 2)) {
    const r = net.openSite(second.id);
    if (r.ok) {
      capital.spent += second.openCost;
      openedAt = s().time;
      tally.bought.push(`open ${second.name}@d${s().day} ${clockString(s().time)}`);
      log.push(`  ${clockString(s().time)} d${s().day} opened ${second.name} ($${second.openCost})`);
    } else if (i % (300 * 60) === 0) log.push(`  ${clockString(s().time)} d${s().day} cannot open ${second.name} yet: ${r.message}`);
  }
  // a yard where nothing has finished for two game hours while trucks wait is stuck
  if (i % 300 === 0) {
    // a truck finishing at a door counts as much as an order delivered: a quiet spell between deliveries is not a jam
    const done = s().progress.shipmentsCompleted + s().metrics.outboundTrucksToday + s().metrics.inboundTrucksToday;
    if (done !== lastDone) {
      lastDone = done;
      lastDoneAt = s().time;
    } else if (s().time - lastDoneAt > 2 * HOUR && Object.values(s().trucks).filter((t) => t.spawned).length >= 3 && !stuckWarned) {
      stuckWarned = true;
      log.push(`  ${clockString(s().time)} d${s().day} STUCK: no truck finished and no order was delivered for 2 h; trucks: ${Object.values(s().trucks).filter((t) => t.spawned).map((t) => `${t.id} ${t.status}`).join(', ')}`);
      for (const f of Object.values(s().forklifts)) {
        const st = f.steps[f.stepIndex];
        const bits = [`${f.id} ${f.status} at (${f.x.toFixed(1)}, ${f.z.toFixed(1)}) heading ${f.heading.toFixed(2)} op=${st?.op ?? 'none'}`];
        if (st?.op === 'drive') bits.push(`next ${st.path.slice(f.stepProgress === 0.5 ? 0 : Math.floor(f.stepProgress), 3).map((p) => `(${p.x.toFixed(1)},${p.z.toFixed(1)})`).join(' ')}`);
        if (f.waitingFor) bits.push(`waitingFor=${f.waitingFor}`);
        if (f.locks.length) bits.push(`locks=${f.locks.join('+')}`);
        if (f.taskId) bits.push(`task=${f.taskId}`);
        if (f.blockedBy) bits.push(`blockedBy=${f.blockedBy} for ${f.blockedFor.toFixed(0)}s`);
        if (f.junctions?.length) bits.push(`boxes=${f.junctions.map((j) => `${j.box}:${j.cells}/${j.dir}`).join('+')}`);
        if (!f.driverId) bits.push('no driver');
        if (f.brokenUntil > s().time) bits.push('broken');
        log.push(`      ${bits.join(' ')}`);
      }
    }
  }
  if (i % (10 * 6 * 30) === 0) {
    // the same player's rules at every open site
    for (const x of sims()) {
      sim = x;
      cmd = commandsFor(x);
      decideOffers();
      decideUpgrades();
    }
    sim = home;
    cmd = commandsFor(home);
  }
  if (i > 0 && i % Math.round(reportEvery * HOUR * 30) === 0) {
    const e = s().economy;
    const now = totals();
    const rev = (now.rev - lastRev) / reportEvery;
    const cost = (now.cost - lastCost) / reportEvery;
    const w = workload(s());
    const row = [
      `${clockString(s().time)} d${s().day}`.padEnd(8),
      String(s().progress.level).padStart(3),
      String(s().progress.xp).padStart(6),
      String(Math.round(e.cash)).padStart(8),
      String(Math.round(rev)).padStart(6),
      String(Math.round(cost)).padStart(6),
      String(Math.round((e.cash - lastCash) / reportEvery)).padStart(8),
      `${(onTimeRate(s()) * 100).toFixed(0)}%`.padStart(6),
      s().reputation.toFixed(0).padStart(4),
      String(Math.round(w.peakForklifts * 100)).padStart(4),
      String(Math.round(w.peakDocks * 100)).padStart(4),
      String(Object.keys(s().contracts.active).length).padStart(7),
      String(s().contracts.offers.length).padStart(6),
    ];
    const late = Object.entries(s().metrics.lateByCause ?? {})
      .sort((a, b) => b[1] - a[1])
      .map(([k, n]) => `${k} ${n}`)
      .join(', ');
    // what moved reputation today, biggest first
    const rep = Object.entries(s().metrics.repToday ?? {})
      .filter(([, n]) => Math.abs(n) >= 0.05)
      .sort((a, b) => Math.abs(b[1]) - Math.abs(a[1]))
      .map(([k, n]) => `${k} ${n > 0 ? '+' : ''}${n.toFixed(1)}`)
      .join(', ');
    console.log(`${row.join(' ')}  ${late ? `late today: ${late}` : ''}  util fl ${Math.round(forkliftUtilization(s()) * 100)}% dk ${Math.round(dockUtilization(s()) * 100)}%${rep ? `  rep today: ${rep}` : ''}`);
    for (const l of log.splice(0)) console.log(l);
    lastCash = e.cash;
    lastRev = now.rev;
    lastCost = now.cost;
  }
  if (s().gameOver) {
    console.log('GAME OVER');
    break;
  }
}
for (const l of log.splice(0)) console.log(l);
if (stuckWarned) console.log('WARNING: the yard got stuck at least once (see STUCK above)');
const levels = Object.entries(levelAt)
  .map(([lvl, t]) => `L${lvl} at ${(t / HOUR).toFixed(1)} h`)
  .join(', ');
const past = s().contracts.past;
const outcome = (k: string) => past.filter((c) => c.status === k).length;
console.log(`levels: ${levels}`);
const days = s().economy.days;
const firstProfit = days.find((d) => d.revenue - d.costs - d.penalties > 0);
console.log(
  `first profitable day: ${firstProfit ? `day ${firstProfit.day} (net $${Math.round(firstProfit.revenue - firstProfit.costs - firstProfit.penalties)})` : 'none yet'}; ` +
    `days net: ${days.map((d) => `d${d.day} ${Math.round((d.revenue - d.costs - d.penalties) / 100) / 10}k`).join(', ') || 'none closed'}; ` +
    `${second.name} ($${second.openCost}, level ${second.unlockLevel}, rep ${second.minReputation}) affordable: ${affordAt === null ? 'not within the run' : `at ${(affordAt / HOUR).toFixed(1)} h`}`,
);
console.log(
  `clients: ${Object.keys(s().contracts.active).length} active, signed ${tally.accepted}, renewed ${tally.renewed}; ended ${outcome('ended')}, walked away ${outcome('terminated')}, cancelled ${outcome('cancelled')} (last ${past.length} past)`,
);
console.log(`bought: ${tally.bought.join(', ') || 'nothing'}`);
{
  const e = s().economy;
  const at = (t: number | null) => (t === null ? 'not within the run' : `${(t / HOUR).toFixed(1)} h`);
  // stretches without anything new to decide, longest first, and the share of the run spent 2+ game hours from the last
  const end = s().time;
  const stretches = (at: number[], label: string) => {
    const marks = [...at, end].sort((a, b) => a - b);
    const gaps = marks.slice(1).map((t, k) => ({ from: marks[k]!, len: t - marks[k]! })).sort((a, b) => b.len - a.len);
    const quiet = gaps.reduce((n, g) => n + Math.max(0, g.len - 2 * HOUR), 0);
    return `${label}: ${at.length} in ${(end / HOUR).toFixed(0)} h, longest stretches without one ${gaps
      .slice(0, 3)
      .map((g) => `${(g.len / HOUR).toFixed(1)} h from ${(g.from / HOUR).toFixed(1)} h`)
      .join(', ')}, time 2+ h after the last ${((quiet / end) * 100).toFixed(0)}%`;
  };
  console.log(
    `first paid delivery: ${at(firsts.paid)}; first contract signed: ${at(firsts.contract)}; revenue $${Math.round(e.revenueTotal)}, costs $${Math.round(e.costsTotal)} (wages included), penalties $${Math.round(e.penaltiesTotal)}`,
  );
  if (net) {
    const t = totals();
    const each = sims().map((x) => `${x.state.siteId} $${Math.round(x.state.economy.revenueTotal)} revenue, on-time ${(onTimeRate(x.state) * 100).toFixed(0)}%`);
    console.log(`network: ${second.name} opened ${at(openedAt)}; all sites: revenue $${Math.round(t.rev)}, costs and penalties $${Math.round(t.cost)}; ${each.join('; ')}`);
  }
  console.log(stretches(choiceAt, 'new choices (offers included)'));
  console.log(stretches(majorAt, 'new choices besides offers (cards, levels, upgrades or a size in reach)'));
}
console.log(`final: cash $${Math.round(s().economy.cash)}, reputation ${s().reputation.toFixed(1)}, on-time ${(onTimeRate(s()) * 100).toFixed(1)}%`);
{
  const t = totals();
  const e = home.state.economy;
  console.log(
    `summary-json: ${JSON.stringify({
      seed,
      policy: hybrid ? 'hybrid' : expand ? 'expand' : saveForSite ? 'save' : net ? 'grow network' : 'grow',
      hours,
      levels: Object.fromEntries(Object.entries(levelAt).map(([l, x]) => [l, Math.round((x / HOUR) * 10) / 10])),
      secondSite: { affordableAt: affordAt === null ? null : Math.round((affordAt / HOUR) * 10) / 10, openedAt: openedAt === null ? null : Math.round((openedAt / HOUR) * 10) / 10 },
      revenue: Math.round(t.rev),
      costsAndPenalties: Math.round(t.cost),
      net: Math.round(t.rev - t.cost),
      firstSite: { revenue: Math.round(e.revenueTotal), costs: Math.round(e.costsTotal), penalties: Math.round(e.penaltiesTotal) },
      capitalSpent: Math.round(capital.spent),
      minCash: Number.isFinite(capital.minCash) ? Math.round(capital.minCash) : null,
      cash: Math.round(s().economy.cash),
      reputation: Math.round(s().reputation * 10) / 10,
      onTimePct: Math.round(onTimeRate(s()) * 1000) / 10,
      stuck: stuckWarned,
      gameOver: !!s().gameOver,
    })}`,
  );
}
if (saveOut) {
  writeFileSync(saveOut, JSON.stringify(makeSaveFile(home.state, DEFAULT_SETTINGS, sims().filter((x) => x !== home).map((x) => x.state))));
  console.log(`saved the career to ${saveOut}`);
}
console.log(`done in ${((Date.now() - t0) / 1000).toFixed(0)}s real`);
