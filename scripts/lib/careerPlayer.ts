/**
 * The career check's simple player (scripts/career.ts), shared with the multi-day regression suite
 * (scripts/peaks.ts) so both play by the same rules. Every ten game minutes it accepts the most valuable offer that
 * keeps the estimated rush-hour workload under a limit (and every renewal that does), and buys a forklift, a dock or
 * rack space when the load calls for it and the cash allows, and grows the warehouse as soon as it may and can afford
 * it with some cash to spare. Events take their defaults, or with `decide` their first option when the cash allows.
 *
 * Policies: `grow` (the first site only), `save` (from the level that opens the second site, buy nothing more bar
 * rack space until the cash to open it is there), `expand` (as `save`, then open it and run both sites by the same
 * rules) and `hybrid` (grow the first warehouse out of the van unit first, then as `expand`).
 */
import type { Simulation } from '../../src/game/simulation/Simulation';
import type { Network } from '../../src/game/simulation/Network';
import { createCommands, type Commands } from '../../src/game/simulation/commands';
import { getLayout } from '../../src/game/layout/siteLayout';
import { storageCounts } from '../../src/game/simulation/helpers';
import { dailyValue, missingFor, workload } from '../../src/game/systems/contractSystem';
import { capacityForecast, doorRemedy, type CapacityForecast, type CapacityId } from '../../src/game/systems/capacityForecast';
import { UPGRADES, upgradeCost } from '../../src/game/config/upgrades';
import { WORKLOAD } from '../../src/game/config/contracts';
import { SITES, canBuyUpgrade, effectiveFixtures } from '../../src/game/config/sites';
import { growBlocker, nextSize } from '../../src/game/config/warehouse';
import { clockString } from '../../src/utils/format';
import type { ContractTerms, GameState, UpgradeId } from '../../src/types/game';

/** What the forecast-guided player buys for each limit the Contracts tab names (the remedy the tab itself offers first). */
const REMEDY: Record<CapacityId, UpgradeId> = {
  forklifts: 'buyForklift',
  docks: 'extraDock',
  doorLanes: 'extraDock',
  sorting: 'forkliftSpeed',
  sorters: 'automatedSorting',
  charging: 'fastCharger',
  storage: 'expandedStorage',
};

export type PlayerPolicy = 'grow' | 'save' | 'expand' | 'hybrid';

export interface PlayerOptions {
  /** Rush-hour workload limit for new contracts (as the Contracts tab shows it). */
  maxLoad: number;
  /** Answer each event with its first option when the cash allows (otherwise every event takes its default). */
  decide: boolean;
  policy: PlayerPolicy;
  /** Buy nothing (no forklift, dock, rack space, size or speed): a fixed site, as the regression suite's Regional runs have. */
  fixedFleet?: boolean;
}

/** Game ticks between the player's rounds of decisions (ten game minutes). */
export const DECIDE_EVERY = 10 * 6 * 30;

export class CareerPlayer {
  readonly second = SITES.find((x) => x.openCost > 0)!;
  /** When the second site became affordable, and when it opened (sim seconds), or null. */
  affordAt: number | null = null;
  openedAt: number | null = null;
  readonly tally = { accepted: 0, renewed: 0, declined: 0, bought: [] as string[] };
  /** Cash spent on upgrades, warehouse sizes and sites. */
  capitalSpent = 0;
  /** When the first contract was signed (sim seconds). */
  firstContract: number | null = null;
  /**
   * Play by the capacity forecast instead of the 1.12 estimate (`--player=forecast` in the workload audit, the suite and
   * the career check): offers and renewals judged by its overall figure, and room made and upgrades bought for the limit
   * it names, with the remedy the Contracts tab offers for it (REMEDY) rather than a forklift or a dock by default. The
   * suite's baselines keep the 1.12 estimate, so they stay comparable.
   */
  useForecast = false;
  /** What it did since the caller last emptied this, as report lines. */
  readonly log: string[] = [];
  private readonly commands = new Map<Simulation, Commands>();
  /** The site it is deciding for (the first, unless a round of decisions is going round the sites). */
  private sim: Simulation;
  private cmd: Commands;
  private readonly hybrid: boolean;
  private readonly expand: boolean;
  private readonly saveForSite: boolean;

  constructor(
    readonly opts: PlayerOptions,
    readonly home: Simulation,
    readonly net: Network | null,
  ) {
    this.hybrid = opts.policy === 'hybrid';
    this.expand = opts.policy === 'expand' || this.hybrid;
    this.saveForSite = opts.policy === 'save' || this.expand;
    this.sim = home;
    this.cmd = this.commandsFor(home);
  }

  commandsFor(x: Simulation): Commands {
    let c = this.commands.get(x);
    if (!c) this.commands.set(x, (c = createCommands(x)));
    return c;
  }

  /** Every open site, in network order. */
  sims(): Simulation[] {
    const net = this.net;
    return net ? net.order().map((id) => net.sites.get(id)!) : [this.home];
  }

  private s(): GameState {
    return this.sim.state;
  }

  /**
   * After a command, the company's cash (and reputation) is shared with every site, as the game's own command runner
   * does (stores/gameStore.ts runCommand): otherwise the next site in the same round of decisions would judge against
   * cash already spent here. (Before 19 October 2026 the player did not, and a two-site career overspent.)
   */
  private share(x: Simulation): void {
    this.net?.spread(x.state);
  }

  /** Answer or let lapse every open event (call each tick). */
  handleEvents(): void {
    for (const x of this.sims()) {
      for (const ev of x.state.events) {
        if (ev.resolved) continue;
        const primary = ev.options.find((o) => o.tone === 'primary');
        if (this.opts.decide && primary && x.state.economy.cash - (primary.cost ?? 0) > 4000 && this.commandsFor(x).resolveEvent(ev.id, primary.id).ok) {
          this.share(x);
          continue;
        }
        ev.expiresAt = x.state.time;
      }
    }
  }

  /** Note when the second site comes within reach (call each tick, after handleEvents). */
  checkAfford(): void {
    const s = this.home.state;
    const second = this.second;
    if (this.affordAt === null && s.progress.level >= second.unlockLevel && s.economy.cash >= second.openCost && s.reputation >= second.minReputation) {
      this.affordAt = s.time;
      this.log.push(`  ${clockString(s.time)} d${s.day} could open ${second.name} ($${second.openCost}) from here`);
    }
  }

  /** Expanding: open the second site as soon as the cash is there with a cushion for wages (call each tick). */
  maybeOpen(i: number): void {
    const net = this.net;
    const s = this.home.state;
    if (!this.expand || !net || this.openedAt !== null || this.affordAt === null || s.economy.cash < this.second.openCost + 4000 || i % 300 !== 0) return;
    if (this.hybrid && (this.home.state.building?.size ?? 99) < 2) return;
    const r = net.openSite(this.second.id);
    if (r.ok) {
      this.capitalSpent += this.second.openCost;
      this.openedAt = s.time;
      this.tally.bought.push(`open ${this.second.name}@d${s.day} ${clockString(s.time)}`);
      this.log.push(`  ${clockString(s.time)} d${s.day} opened ${this.second.name} ($${this.second.openCost})`);
    } else if (i % (300 * 60) === 0) this.log.push(`  ${clockString(s.time)} d${s.day} cannot open ${this.second.name} yet: ${r.message}`);
  }

  /** Every ten game minutes: the same rules at every open site (call each tick). */
  decide(i: number): void {
    if (i % DECIDE_EVERY !== 0) return;
    for (const x of this.sims()) {
      this.sim = x;
      this.cmd = this.commandsFor(x);
      this.decideOffers();
      this.decideUpgrades();
    }
    this.sim = this.home;
    this.cmd = this.commandsFor(this.home);
  }

  /** Workload if `terms` replaced the terms of contract `id` (a renewal), or were added. */
  private loadWith(terms: ContractTerms, replaces: string | null, skus: string[] = []): number {
    if (this.useForecast) {
      const f = capacityForecast(this.s(), replaces ? { replace: { contractId: replaces, terms } } : { add: { terms, skus } });
      return f.overall ?? 0;
    }
    const c = replaces ? this.s().contracts.active[replaces] : undefined;
    if (!c) return workload(this.s(), terms).peak;
    const old = c.terms;
    c.terms = terms;
    try {
      return workload(this.s()).peak;
    } finally {
      c.terms = old;
    }
  }

  /** Forklift and dock load with `terms` added and `forklifts`/`docks` more of each. */
  private loadIfBought(terms: ContractTerms, forklifts: number, docks: number): { fl: number; dk: number } {
    const w = workload(this.s(), terms);
    const n = Object.keys(this.s().forklifts).length;
    const fx = effectiveFixtures(this.s());
    const d = fx.docks + (fx.inDocks ?? 0);
    return { fl: (w.peakForklifts * Math.pow(n, WORKLOAD.fleetExponent)) / Math.pow(n + forklifts, WORKLOAD.fleetExponent), dk: (w.peakDocks * d) / (d + docks) };
  }

  /**
   * The door to buy for a door shortage: at a hub (separate inbound and loading doors) the kind that is the tighter,
   * as the Contracts tab names it; the classic building's dock is open to both.
   */
  private doorUpgrade(terms?: ContractTerms): UpgradeId {
    const s = this.s();
    if (!s.building?.hub) return 'extraDock';
    if (this.useForecast) return doorRemedy(s, capacityForecast(s, terms ? { add: { terms } } : undefined).dimensions.find((x) => x.id === 'docks'));
    const w = workload(s, terms);
    return w.docksIn >= w.docksOut && canBuyUpgrade(s, 'inboundDock') ? 'inboundDock' : 'extraDock';
  }

  /** Upgrades that would make room for an offer (at most one forklift and one dock), if they are affordable. */
  private roomFor(terms: ContractTerms, skus: string[] = []): UpgradeId[] | null {
    if (this.useForecast) return this.forecastRoomFor(terms, skus);
    for (const [f, d] of [[1, 0], [0, 1], [1, 1]] as const) {
      const l = this.loadIfBought(terms, f, d);
      if (Math.max(l.fl, l.dk) > this.opts.maxLoad) continue;
      const ids: UpgradeId[] = [...(f ? (['buyForklift'] as const) : []), ...(d ? [this.doorUpgrade(terms)] : [])];
      // a small unit has no room for another dock: that offer waits until the building grows
      if (ids.some((id) => !canBuyUpgrade(this.s(), id))) continue;
      const cost = ids.reduce((a, id) => {
        const def = UPGRADES.find((u) => u.id === id)!;
        const lvl = this.s().upgrades[id] ?? 0;
        return lvl >= def.maxLevel ? Infinity : a + upgradeCost(def, lvl);
      }, 0);
      if (this.s().economy.cash >= cost + 4000) return ids;
    }
    return null;
  }

  /** With the forecast: the named bottleneck's remedy, if the offer then fits under the limit and the cash allows. */
  private forecastRoomFor(terms: ContractTerms, skus: string[]): UpgradeId[] | null {
    const s = this.s();
    const f = capacityForecast(s, { add: { terms, skus } });
    const id = f.bottleneck ? this.remedy(f) : null;
    if (!id || !canBuyUpgrade(s, id)) return null;
    const def = UPGRADES.find((u) => u.id === id)!;
    const lvl = s.upgrades[id] ?? 0;
    if (lvl >= def.maxLevel || s.progress.level < def.requiresLevel || s.economy.cash < upgradeCost(def, lvl) + 4000) return null;
    const g = capacityForecast(s, { add: { terms, skus }, upgrade: id });
    return (g.overall ?? 0) <= this.opts.maxLoad ? [id] : null;
  }

  /** The named bottleneck's remedy (the door kind that gives, at a hub). */
  private remedy(f: CapacityForecast): UpgradeId | null {
    if (!f.bottleneck) return null;
    if (f.bottleneck === 'docks') return doorRemedy(this.s(), f.dimensions.find((x) => x.id === 'docks'));
    return REMEDY[f.bottleneck];
  }

  private decideOffers(): void {
    const s = this.s();
    const offers = [...s.contracts.offers].sort((a, b) => dailyValue(b.terms) - dailyValue(a.terms));
    for (const o of offers) {
      if (missingFor(s, o.skus)) continue;
      const load = this.loadWith(o.terms, o.renewalOf, o.skus);
      if (load > this.opts.maxLoad + (o.renewalOf ? 0.05 : 0)) {
        // a player makes room for a good client: another forklift or dock
        const ids = o.renewalOf || this.saving() || this.opts.fixedFleet ? null : this.roomFor(o.terms, o.skus);
        if (!ids) continue;
        for (const id of ids) this.buy(id, 0);
      }
      const r = this.cmd.acceptOffer(o.id);
      if (!r.ok) continue;
      this.share(this.sim);
      if (o.renewalOf) this.tally.renewed++;
      else this.tally.accepted++;
      this.firstContract ??= this.s().time;
      this.log.push(`  ${clockString(this.s().time)} d${this.s().day} ${o.renewalOf ? 'renewed' : 'signed'} ${o.client} (load ${Math.round(load * 100)}%, $${dailyValue(o.terms)}/day)`);
      return; // one decision at a time: the workload has changed
    }
  }

  private buy(id: UpgradeId, reserve: number): boolean {
    const s = this.s();
    const def = UPGRADES.find((u) => u.id === id)!;
    const lvl = s.upgrades[id] ?? 0;
    if (lvl >= def.maxLevel || s.progress.level < def.requiresLevel) return false;
    const cost = upgradeCost(def, lvl);
    if (s.economy.cash < cost + reserve) return false;
    const r = this.cmd.purchaseUpgrade(id);
    if (r.ok) {
      this.share(this.sim);
      this.capitalSpent += cost;
      this.tally.bought.push(`${id}@d${this.s().day} ${clockString(this.s().time)}`);
      this.log.push(`  ${clockString(this.s().time)} d${this.s().day} bought ${def.name} ($${cost})`);
    }
    return r.ok;
  }

  /** Saving for the second site: it may open, and the cash is not there yet (with `expand`: it is not open yet). */
  saving(): boolean {
    // hybrid: the first site grows out of the van unit first
    if (this.hybrid && this.sim === this.home && (this.home.state.building?.size ?? 99) < 2) return false;
    return this.saveForSite && (this.expand ? this.openedAt === null : this.affordAt === null) && this.s().progress.level >= this.second.unlockLevel;
  }

  private decideUpgrades(): void {
    const s = this.s();
    if (this.opts.fixedFleet) return;
    if (this.saving()) {
      const L = getLayout(s);
      const c = storageCounts(s, L);
      if (c.capacity && c.used / c.capacity > 0.95) this.buy('expandedStorage', 3000);
      return;
    }
    // grow the building as soon as it may, with a cushion left for wages
    const next = nextSize(s);
    if (next && !growBlocker(s, s.progress.level, s.reputation) && s.economy.cash >= next.cost + 8000) {
      const r = this.cmd.expandWarehouse();
      if (r.ok) {
        this.share(this.sim);
        this.capitalSpent += next.cost;
        this.tally.bought.push(`grow to ${next.name}@d${s.day} ${clockString(s.time)}`);
        this.log.push(`  ${clockString(s.time)} d${s.day} grew into a ${next.name.toLowerCase()} ($${next.cost})`);
        return;
      }
    }
    const w = workload(s);
    const L = getLayout(s);
    const c = storageCounts(s, L);
    if (c.capacity && c.used / c.capacity > 0.85 && this.buy('expandedStorage', 3000)) return;
    if (this.useForecast) {
      // the limit the Contracts tab names, and its own remedy (not a forklift by default)
      const f = capacityForecast(s);
      const id = this.remedy(f);
      if (id && (f.overall ?? 0) > this.opts.maxLoad - 0.05 && this.buy(id, 4000)) return;
    } else if (w.peakForklifts > this.opts.maxLoad - 0.05 && this.buy('buyForklift', 4000)) return;
    if (!this.useForecast && w.peakDocks > this.opts.maxLoad - 0.05 && this.buy(this.doorUpgrade(), 4000)) return;
    // nothing pressing: chargers and speed when the cash is plentiful
    if (s.economy.cash > 40000) {
      if (this.buy('fastCharger', 20000)) return;
      if (this.buy('forkliftSpeed', 25000)) return;
      if (this.buy('yardTractor', 25000)) return;
    }
  }
}
