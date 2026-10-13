/**
 * Network — every open site, simulated together.
 *
 * Each site is its own `Simulation` (its own trucks, forklifts, stock and
 * clock-driven systems). The network steps all of them in lockstep with the
 * same fixed tick, so the site on screen and the ones in the background share
 * one clock and one game speed.
 *
 * The company is shared: cash and reputation are handed from site to site
 * like a baton during a tick (each site starts its tick with the value the
 * previous one ended with), then copied to every site; all sites hold the same
 * `progress` object. Anything that changed a site's cash or reputation between
 * ticks (a command, an event decision) is folded into the company total first,
 * so no site's change is lost when the baton passes. Only the site on screen sends sounds and effects to the
 * UI; serious problems at the others are forwarded as alerts naming the site.
 *
 * Career goals (config/goals.ts) belong to the company too: the network
 * checks them once a sim second and pays each reward into the company cash.
 */
import type { GameState, Progress, SimEffect } from '../../types/game';
import { DAY_SIM_SECONDS, MAX_FRAME_DT, MAX_TICKS_PER_FRAME, TICK } from '../config/balance';
import { GOALS, goalFacts, goalStatus, goalsMet } from '../config/goals';
import { addLedger, notify } from './helpers';
import { makeContext } from './context';
import { fmtMoney } from '../../utils/format';
import { cashBlocker, levelBlocker } from '../ui-model/blockers';
import { SITES, isSiteId, siteDef, type SiteId } from '../config/sites';
import { Simulation, type GameSpeed } from './Simulation';
import { createSiteState } from './createInitialState';
import { nextShiftWages } from '../systems/economySystem';

export interface NetworkResult {
  ok: boolean;
  message: string;
}

/** Minimum sim seconds between forwarded warnings from the same background site. */
const ALERT_GAP = 90;

/** Fast-forward runs at this speed while a decision is open on screen. */
export const FAST_FORWARD_DECISION_SPEED = 2;

export class Network {
  readonly sites = new Map<SiteId, Simulation>();
  activeId: SiteId;
  speed: GameSpeed = 1;
  /** Interpolation factor between the last two ticks (all sites tick together). */
  alpha = 1;
  /** Shared progress record (the same object sits in every site's state). */
  progress: Progress;
  private acc = 0;
  private lastAlert = new Map<SiteId, number>();
  /** Company cash and reputation as last copied to every site. */
  private cash = 0;
  private rep = 0;

  constructor(states: GameState[], activeId?: string) {
    if (!states.length) throw new Error('A network needs at least one site.');
    for (const st of states) {
      const id = isSiteId(st.siteId) ? st.siteId : 'southfield';
      st.siteId = id;
      this.sites.set(id, new Simulation(st));
    }
    this.activeId = isSiteId(activeId) && this.sites.has(activeId) ? activeId : (this.order()[0] ?? 'southfield');
    // one progress record for the company: the most advanced of the saved copies
    const best = states.reduce((a, b) => (b.progress.xp > a.progress.xp ? b : a));
    this.progress = { ...best.progress, level: Math.max(...states.map((x) => x.progress.level)) };
    for (const st of states) st.progress = this.progress;
    // a career from before goals: what it has already done counts, without a burst of rewards
    if (!Array.isArray(this.progress.goals)) {
      this.progress.goals = goalsMet(states, this.progress);
      // a copy: checkGoals adds to goals
      this.progress.goalsCarried = [...this.progress.goals];
    }
    this.spread(this.active.state);
  }

  /** Open sites in network order (WH-01 first). */
  order(): SiteId[] {
    return SITES.map((s) => s.id).filter((id) => this.sites.has(id));
  }

  get active(): Simulation {
    return this.sites.get(this.activeId)!;
  }

  get states(): GameState[] {
    return this.order().map((id) => this.sites.get(id)!.state);
  }

  get gameOver(): boolean {
    for (const sim of this.sites.values()) if (sim.state.gameOver) return true;
    return false;
  }

  /** Copy the company values from one site's state to every other site. */
  spread(from: GameState): void {
    for (const sim of this.sites.values()) {
      const s = sim.state;
      s.progress = this.progress;
      if (s === from) continue;
      s.economy.cash = from.economy.cash;
      s.reputation = from.reputation;
      if (from.gameOver) s.gameOver = true;
    }
    this.cash = from.economy.cash;
    this.rep = from.reputation;
  }

  /**
   * Fold changes made at any site since the last spread into one company
   * total (two sites each earning $100 between ticks is $200, not $100).
   */
  private settle(): void {
    let cash = this.cash;
    let rep = this.rep;
    for (const sim of this.sites.values()) {
      cash += sim.state.economy.cash - this.cash;
      rep += sim.state.reputation - this.rep;
    }
    rep = Math.max(0, Math.min(100, rep));
    for (const sim of this.sites.values()) {
      sim.state.economy.cash = cash;
      sim.state.reputation = rep;
    }
    this.cash = cash;
    this.rep = rep;
  }

  /** Advance by a real-time delta (seconds); returns the number of ticks run. */
  advance(realDt: number): number {
    const dt = Math.min(Math.max(realDt, 0), MAX_FRAME_DT);
    if (this.speed === 0 || this.gameOver) {
      this.setAlpha(1);
      return 0;
    }
    this.acc += dt * this.effectiveSpeed();
    let n = 0;
    while (this.acc >= TICK && n < MAX_TICKS_PER_FRAME) {
      this.tick();
      this.acc -= TICK;
      n++;
    }
    if (n >= MAX_TICKS_PER_FRAME && this.acc > TICK) this.acc = 0;
    this.setAlpha(Math.min(1, this.acc / TICK));
    return n;
  }

  /** The site on screen is waiting for the player to decide something. */
  get decisionOpen(): boolean {
    return this.active.state.events.some((e) => !e.resolved);
  }

  /**
   * Speed the clock really runs at: fast-forward (8×) eases to 2× while the
   * site on screen waits for a decision, so there is time to read it, and
   * picks up again once it is settled.
   */
  effectiveSpeed(): GameSpeed {
    return this.speed === 8 && this.decisionOpen ? FAST_FORWARD_DECISION_SPEED : this.speed;
  }

  private setAlpha(a: number): void {
    this.alpha = a;
    for (const sim of this.sites.values()) sim.alpha = a;
  }

  /** One fixed tick for every site, passing the company cash and reputation along. */
  tick(): void {
    this.settle();
    let lead = this.active.state;
    for (const id of this.order()) {
      const sim = this.sites.get(id)!;
      const s = sim.state;
      if (s !== lead) {
        s.economy.cash = lead.economy.cash;
        s.reputation = lead.reputation;
        if (lead.gameOver) s.gameOver = true;
      }
      sim.tick();
      lead = s;
    }
    this.spread(lead);
    if (lead.tick % 30 === 3) this.checkCash();
    if (lead.tick % 30 === 17) this.checkGoals();
  }

  /**
   * One low-cash warning a day for the company, once the balance no longer covers the next
   * shift's wages at every site together (not during the guided shift, not once the game is over).
   * Raised through the site on screen; every site records the time so a save from any of them keeps it.
   */
  checkCash(): void {
    const lead = this.active.state;
    if (lead.gameOver || lead.tutorial.active) return;
    const warnedAt = Math.max(...this.states.map((st) => st.cashWarnedAt));
    if (warnedAt >= 0 && lead.time - warnedAt <= DAY_SIM_SECONDS) return;
    const need = Math.ceil(this.states.reduce((sum, st) => sum + nextShiftWages(st), 0));
    const cash = lead.economy.cash;
    if (cash >= need) return;
    for (const st of this.states) st.cashWarnedAt = lead.time;
    const ctx = makeContext(lead, this.active.effects, TICK);
    notify(
      ctx,
      'warning',
      'Cash is running low',
      `${fmtMoney(cash)} in the account against ${fmtMoney(need)} for the next shift's wages. Deliver the orders you have and hold off on purchases until it recovers.`,
      null,
      true,
      'performance',
    );
  }

  /** Pay out any career goal met since the last check (into the company cash, through the site on screen). */
  checkGoals(): void {
    const done = (this.progress.goals ??= []);
    // the guided first shift has its own steps; goals met during it pay out when it ends
    if (done.length >= GOALS.length || this.active.state.tutorial.active) return;
    const facts = goalFacts(this.states, this.progress);
    const met = GOALS.filter((g) => !done.includes(g.id) && goalStatus(g, facts).done);
    if (!met.length) return;
    done.push(...met.map((g) => g.id));
    // several can land in one check (a forklift bought and a client signed in the same pause): only the last notice
    // points at what comes next, so none names a goal that is already done
    const next = GOALS.find((x) => !done.includes(x.id));
    const s = this.active.state;
    const ctx = makeContext(s, this.active.effects, TICK);
    met.forEach((g, i) => {
      s.economy.cash += g.reward;
      addLedger(ctx, 'revenue', g.reward, `Goal: ${g.title}`);
      const after = i < met.length - 1 ? '' : next ? ` Next: ${next.title}.` : ' Every goal is done.';
      notify(ctx, 'success', `Goal complete: ${g.title}`, `${fmtMoney(g.reward, { sign: true })} to the company.${after}`, null, true, 'goals');
    });
    ctx.fx.push({ type: 'sound', id: 'success' });
    // into the company total now, so switching site and acting there before the next tick cannot drop it
    this.settle();
  }

  /** Effects for the UI: everything from the site on screen, alerts from the rest. */
  drainEffects(): SimEffect[] {
    const out = this.active.drainEffects();
    for (const [id, sim] of this.sites) {
      if (id === this.activeId) continue;
      const fx = sim.drainEffects();
      for (const e of fx) {
        if (e.type !== 'toast') continue;
        if (e.severity !== 'critical' && e.severity !== 'warning') continue;
        const t = sim.state.time;
        if (e.severity === 'warning' && t - (this.lastAlert.get(id) ?? -Infinity) < ALERT_GAP) continue;
        this.lastAlert.set(id, t);
        out.push({ ...e, title: `${siteDef(id).short}: ${e.title}`, siteId: id });
        out.push({ type: 'sound', id: 'warning' });
      }
    }
    return out;
  }

  /** Can this site be opened now? Returns the reason it cannot (worded as everywhere else, see ui-model/blockers), or null. */
  openBlocker(id: SiteId): string | null {
    const def = siteDef(id);
    if (this.sites.has(id)) return `${def.name} is already open.`;
    return levelBlocker(this.progress.level, def.unlockLevel) ?? cashBlocker(this.active.state.economy.cash, def.openCost, def.name);
  }

  /** Lease, fit out and staff a new site; it starts running straight away. */
  openSite(id: SiteId): NetworkResult {
    const why = this.openBlocker(id);
    if (why) return { ok: false, message: why };
    const lead = this.active.state;
    const index = SITES.findIndex((s) => s.id === id);
    const state = createSiteState(id, {
      seed: (lead.seed * 7919 + index * 104729) % 2147483647,
      time: lead.time,
      tick: lead.tick,
      day: lead.day,
      cash: lead.economy.cash,
      reputation: lead.reputation,
      progress: this.progress,
      settings: { taskPolicy: lead.settings.taskPolicy, chargeThreshold: lead.settings.chargeThreshold },
    });
    this.sites.set(id, new Simulation(state));
    this.spread(state);
    return { ok: true, message: `${siteDef(id).name} is open.` };
  }

  switchTo(id: SiteId): boolean {
    if (!this.sites.has(id) || id === this.activeId) return false;
    // leave the old site's pending effects behind (its sounds should not play here)
    this.active.drainEffects();
    this.activeId = id;
    this.active.drainEffects();
    return true;
  }
}
