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
 * UI; serious problems, contract news and new decisions at the others are forwarded as alerts naming the
 * site, and a decision there waits for the player: its timer only runs while its site is on screen.
 *
 * Career goals (config/goals.ts), the network level and the credit line belong to the company too: the
 * network checks them once a sim second and raises their notices through the site on screen.
 */
import type { GameState, Progress, SimEffect } from '../../types/game';
import { CREDIT_LIMIT, DAY_SIM_SECONDS, MAX_FRAME_DT, MAX_TICKS_PER_FRAME, TICK } from '../config/balance';
import { GOALS, GROWTH_GOALS, goalFacts, goalStatus, goalsMet } from '../config/goals';
import { DAILY, DAILY_KIND_NAME, dailyMet, dailyProgress, kindOf, makeDailyTarget, readDaily } from '../config/daily';
import { LEVELS } from '../config/levels';
import { addLedger, creditLeft, notify } from './helpers';
import { makeContext } from './context';
import { fmtMoney, hourOf } from '../../utils/format';
import { cashBlocker, levelBlocker, reputationBlocker } from '../ui-model/blockers';
import { SITES, isSiteId, siteDef, type SiteId } from '../config/sites';
import { PEAK, YEAR_DAYS, pctMore, peakInfo, peakSpan } from '../config/peak';
import { ACHIEVEMENTS, achievementFacts } from '../config/achievements';
import { desktop } from '../desktop';
import { Simulation, type GameSpeed } from './Simulation';
import { createSiteState } from './createInitialState';
import { nextShiftWages } from '../systems/economySystem';
import { syncRoster } from '../systems/staffSystem';

export interface NetworkResult {
  ok: boolean;
  message: string;
}

/** Minimum sim seconds between forwarded warnings from the same background site. */
const ALERT_GAP = 90;

/** The second credit alert comes once this much of the line is left (cash below −$10,000). */
const CREDIT_ALERT_LEFT = 5000;

/** Cash has to climb this far back over a credit threshold before dropping under it again is news (wages and sales move it to and fro). */
const CREDIT_ALERT_MARGIN = 1000;

/** How far into the credit line the company is: 0 in the black, 1 overdrawn, 2 close to the limit (each threshold raised by `margin`). */
function creditBand(cash: number, margin = 0): number {
  return cash >= margin ? 0 : cash - CREDIT_LIMIT >= CREDIT_ALERT_LEFT + margin ? 1 : 2;
}

/** Any faster speed runs at this one while a decision is open on screen. */
export const FAST_FORWARD_DECISION_SPEED = 2;

/** Real seconds a decision has left at this speed (the eased one above 2×; paused counts as 1×). */
export function realSecondsLeft(simSeconds: number, speed: GameSpeed): number {
  return Math.ceil(simSeconds / Math.max(1, Math.min(speed, FAST_FORWARD_DECISION_SPEED)));
}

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
  /** Decisions at background sites already announced (one notice each). */
  private seenDecisions = new Map<SiteId, Set<string>>();
  /** creditBand as last alerted, so each crossing is told once (a save loaded in debt is not a crossing). */
  private creditAlerted: number;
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
    this.creditAlerted = creditBand(this.active.state.economy.cash);
    // one progress record for the company: the most advanced of the saved copies, marked if any copy is
    const best = states.reduce((a, b) => (b.progress.xp > a.progress.xp ? b : a));
    this.progress = { ...best.progress, level: Math.max(...states.map((x) => x.progress.level)), devToolsUsed: states.some((x) => x.progress.devToolsUsed) };
    for (const st of states) st.progress = this.progress;
    // a career from before goals: what it has already done counts, without a burst of rewards
    if (!Array.isArray(this.progress.goals)) {
      this.progress.goals = goalsMet(states, this.progress);
      // a copy: checkGoals adds to goals
      this.progress.goalsCarried = [...this.progress.goals];
    }
    // a daily target that does not read right is set afresh
    const daily = readDaily(this.progress.daily);
    if (daily) this.progress.daily = daily;
    else delete this.progress.daily;
    // a career from before warehouse sizes: its buildings are already as big as growing makes them, so the growth
    // goals count as met (unpaid), like goals met before goals existed
    if (states.some((st) => !st.building)) {
      const goals = (this.progress.goals ??= []);
      for (const id of GROWTH_GOALS) {
        if (goals.includes(id)) continue;
        goals.push(id);
        (this.progress.goalsCarried ??= []).push(id);
      }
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
   * Speed the clock really runs at: 4× and 8× ease to 2× while the site on
   * screen waits for a decision, so there is time to read it, and pick up
   * again once it is settled.
   */
  effectiveSpeed(): GameSpeed {
    return this.speed > FAST_FORWARD_DECISION_SPEED && this.decisionOpen ? FAST_FORWARD_DECISION_SPEED : this.speed;
  }

  private setAlpha(a: number): void {
    this.alpha = a;
    for (const sim of this.sites.values()) sim.alpha = a;
  }

  /** One fixed tick for every site, passing the company cash and reputation along. */
  tick(): void {
    this.settle();
    const level = this.progress.level;
    let lead = this.active.state;
    for (const id of this.order()) {
      const sim = this.sites.get(id)!;
      const s = sim.state;
      if (s !== lead) {
        s.economy.cash = lead.economy.cash;
        s.reputation = lead.reputation;
        if (lead.gameOver) s.gameOver = true;
      }
      // a decision at a site not on screen waits for the player: its timer moves with the clock, and so does the
      // gap before the next event there (otherwise it would follow the answer on the very next tick)
      if (id !== this.activeId) {
        let held = false;
        for (const e of s.events) {
          if (e.resolved) continue;
          e.createdAt += TICK;
          e.expiresAt += TICK;
          held = true;
        }
        if (held) s.scheduler.nextEventAt += TICK;
      }
      sim.tick();
      lead = s;
    }
    this.spread(lead);
    if (this.progress.level > level) this.announceLevel();
    if (lead.tick % 30 === 3) this.checkCash();
    if (lead.tick % 30 === 5) this.checkCredit();
    if (lead.tick % 30 === 11) this.checkPeak();
    if (lead.tick % 30 === 17) this.checkGoals();
    if (lead.tick % 30 === 23) this.checkDaily();
    if (lead.tick % 30 === 29) this.checkAchievements();
  }

  /**
   * Achievements (config/achievements.ts), told through the site on screen and handed to the desktop app for Steam.
   * A career that has used the developer tools earns none; a career from before achievements gets the ones it has
   * already earned quietly the first time it is checked.
   */
  checkAchievements(): void {
    const lead = this.active.state;
    if (lead.gameOver || lead.tutorial.active || this.progress.devToolsUsed) return;
    const first = !this.progress.achievements;
    const earned = (this.progress.achievements ??= []);
    const have = new Set(earned.map((a) => a.id));
    if (have.size >= ACHIEVEMENTS.length) return;
    const facts = achievementFacts(this.states, this.progress);
    const fresh = ACHIEVEMENTS.filter((a) => !have.has(a.id) && a.done(facts));
    if (!fresh.length) return;
    const ctx = makeContext(lead, this.active.effects, TICK);
    for (const a of fresh) {
      earned.push({ id: a.id, at: lead.time, day: lead.day });
      if (!first) {
        notify(ctx, 'success', `Achievement: ${a.title}`, `${a.detail} ${earned.length} of ${ACHIEVEMENTS.length} earned.`, null, true, 'goals');
        desktop?.achievement?.(a.id);
      }
    }
    if (!first) ctx.fx.push({ type: 'sound', id: 'success' });
  }

  /**
   * The peak season (config/peak.ts), told through the site on screen: a notice a few days ahead, one when it
   * begins, and when it is over a report of what the company moved in it, with every site's agency crews released.
   */
  checkPeak(): void {
    const lead = this.active.state;
    if (lead.gameOver || lead.tutorial.active) return;
    const info = peakInfo(lead.day);
    const p = (this.progress.peak ??= {});
    const ctx = makeContext(lead, this.active.effects, TICK);
    if (info.phase === 'coming' && p.announcedYear !== info.year) {
      p.announcedYear = info.year;
      notify(
        ctx,
        'info',
        `Peak season in ${info.daysToStart} day${info.daysToStart === 1 ? '' : 's'}`,
        `For ${PEAK.days} days from day ${info.firstDay} (${peakSpan()}) the post and parcel carriers book ${pctMore(PEAK.volumeParcels)} more trucks and the other clients ${pctMore(PEAK.volumeGoods)} more, and every pallet pays ${pctMore(PEAK.pay)} more. Agency crews can be taken on from the Overview page from now.`,
        null,
        true,
      );
    } else if (info.phase === 'peak' && p.startedYear !== info.year) {
      p.startedYear = info.year;
      p.announcedYear = info.year;
      notify(ctx, 'info', 'Peak season has begun', `${PEAK.days} days of extra trucks at ${pctMore(PEAK.pay)} more a pallet. Keep the doors turning and the sort lanes clear; the Overview page keeps the score.`, null, true);
      ctx.fx.push({ type: 'sound', id: 'chime' });
    } else if (info.phase === 'none' && p.startedYear !== undefined && p.reportedYear !== p.startedYear) {
      const year = p.startedYear;
      p.reportedYear = year;
      // the days it ran that year (the records of the last fortnight cover them)
      const first = year * YEAR_DAYS + PEAK.startDoy;
      const last = first + PEAK.days - 1;
      let shipments = 0;
      let late = 0;
      let revenue = 0;
      for (const st of this.states) {
        for (const d of st.economy.days) {
          if (d.day < first || d.day > last) continue;
          shipments += d.shipments;
          late += d.late;
          revenue += d.revenue;
        }
      }
      let released = 0;
      for (const st of this.states) {
        if (!st.staffing.agency) continue;
        released += st.staffing.agency;
        st.staffing.agency = 0;
        syncRoster(st);
      }
      const onTime = shipments ? Math.round(((shipments - late) / shipments) * 100) : 100;
      notify(
        ctx,
        'success',
        'Peak season is over',
        `${shipments} shipments in ${PEAK.days} days, ${onTime}% on time, ${fmtMoney(revenue)} of revenue.${released ? ` The agency crews have been released: they go home at the end of their shift.` : ''}`,
        null,
        true,
        'performance',
      );
      ctx.fx.push({ type: 'sound', id: 'success' });
    }
  }

  /**
   * The daily target: set once the guided shift is over (for the hours left of that day), judged when the day has
   * closed at every site, and set again for the new day. A target met pays its reward and XP and adds to the streak;
   * a missed one starts the streak again. Told through the site on screen.
   */
  checkDaily(): void {
    const lead = this.active.state;
    if (lead.gameOver || lead.tutorial.active) return;
    const d = this.progress.daily;
    const hoursLeft = 24 - hourOf(lead.time);
    if (!d) {
      this.progress.daily = makeDailyTarget(this.states, lead.day, hoursLeft, 0, 0);
      return;
    }
    if (lead.day <= d.day) return;
    const p = dailyProgress(this.states, d.day);
    const met = dailyMet(d, p);
    const ctx = makeContext(lead, this.active.effects, TICK);
    const onTime = p.shipments ? Math.round(((p.shipments - p.late) / p.shipments) * 100) : 0;
    const profit = kindOf(d) === 'profit';
    let streak = 0;
    // whole days are left of a day that has just begun (a target from a game left for days is not caught up)
    const next = (s: number) => makeDailyTarget(this.states, lead.day, hoursLeft, s, Math.max(d.best, s));
    if (met) {
      streak = d.streak + 1;
      lead.economy.cash += d.reward;
      addLedger(ctx, 'revenue', d.reward, `Day ${d.day} target`);
      this.progress.xp += DAILY.xp;
      const how = profit ? `${fmtMoney(p.net, { sign: true })} net against ${fmtMoney(d.net ?? 0)}` : `${p.shipments} of ${d.shipments} shipments, ${onTime}% on time`;
      notify(
        ctx,
        'success',
        `Day ${d.day} target met`,
        `${how}: ${fmtMoney(d.reward, { sign: true })} and +${DAILY.xp} XP.${streak > 1 ? ` ${streak} days in a row.` : ''} Today: ${DAILY_KIND_NAME[kindOf(next(streak))].toLowerCase()}.`,
        null,
        true,
      );
      ctx.fx.push({ type: 'sound', id: 'cash' });
    } else {
      const why = profit
        ? `${fmtMoney(p.net, { sign: true })} net of the ${fmtMoney(d.net ?? 0)} needed`
        : p.shipments < d.shipments
          ? `${p.shipments} of ${d.shipments} shipments`
          : `${onTime}% on time, ${Math.round(d.onTime * 100)}% needed`;
      notify(ctx, 'info', `Day ${d.day} target missed`, `${why}.${d.streak > 0 ? ` The ${d.streak}-day streak starts again.` : ''} Today: ${DAILY_KIND_NAME[kindOf(next(0))].toLowerCase()}.`, null, false);
    }
    this.progress.daily = next(streak);
    // into the company total now, so switching site before the next tick cannot drop the reward
    this.settle();
  }

  /** A new network level (raised by whichever site's progression ran first) is told at the site on screen. */
  private announceLevel(): void {
    const next = LEVELS.find((l) => l.level === this.progress.level);
    if (!next) return;
    const ctx = makeContext(this.active.state, this.active.effects, TICK);
    notify(ctx, 'success', `Network level ${next.level}: ${next.name}`, next.unlockText);
    ctx.fx.push({ type: 'sound', id: 'success' });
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
    const credit = cash < 0 ? ` ${fmtMoney(creditLeft(lead))} of the ${fmtMoney(-CREDIT_LIMIT)} credit line is left.` : '';
    notify(
      ctx,
      'warning',
      'Cash is running low',
      `${fmtMoney(cash)} in the account against ${fmtMoney(need)} for the next shift's wages. Deliver the orders you have and hold off on purchases until it recovers.${credit}`,
      null,
      true,
      'performance',
    );
  }

  /**
   * The credit line, told as it is used up: a critical notice the first time cash drops below zero and again
   * once little of the line is left. Once per crossing, apart from the daily warning above, and quiet in the
   * same cases.
   */
  checkCredit(): void {
    const lead = this.active.state;
    if (lead.gameOver || lead.tutorial.active) return;
    const band = creditBand(lead.economy.cash);
    if (band <= this.creditAlerted) {
      // back over a threshold only counts once clear of it, so cash hovering at one is told once
      this.creditAlerted = Math.min(this.creditAlerted, creditBand(lead.economy.cash, CREDIT_ALERT_MARGIN));
      return;
    }
    this.creditAlerted = band;
    const ctx = makeContext(lead, this.active.effects, TICK);
    const left = fmtMoney(creditLeft(lead));
    const line = fmtMoney(-CREDIT_LIMIT);
    if (band === 1) {
      notify(ctx, 'critical', 'Cash is below zero', `The bank allows ${line} of credit and freezes the account at ${fmtMoney(CREDIT_LIMIT)}, which ends the career. ${left} of credit is left.`, null, true, 'performance');
    } else {
      notify(ctx, 'critical', 'Credit line nearly used up', `${left} of the ${line} credit line is left; below ${fmtMoney(CREDIT_LIMIT)} the bank freezes the account. Deliver what you have and cut shifts or crews.`, null, true, 'performance');
    }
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
      const short = siteDef(id).short;
      const fx = sim.drainEffects();
      for (const e of fx) {
        if (e.type !== 'toast') continue;
        // contract news (an offer, a renewal, an unhappy client) is never held back: clients do not wait
        if (e.link === 'contracts') {
          out.push({ ...e, title: `${short}: ${e.title}`, siteId: id });
          out.push({ type: 'sound', id: e.severity === 'warning' || e.severity === 'critical' ? 'warning' : 'chime' });
          continue;
        }
        if (e.severity !== 'critical' && e.severity !== 'warning') continue;
        const t = sim.state.time;
        if (e.severity === 'warning' && t - (this.lastAlert.get(id) ?? -Infinity) < ALERT_GAP) continue;
        this.lastAlert.set(id, t);
        out.push({ ...e, title: `${short}: ${e.title}`, siteId: id });
        out.push({ type: 'sound', id: 'warning' });
      }
      // a new decision there: one notice, with the way to it (the card shows once the site is on screen)
      const seen = this.seenDecisions.get(id);
      const open = sim.state.events.filter((e) => !e.resolved);
      for (const ev of open) {
        if (seen?.has(ev.id)) continue;
        const def = ev.options.find((o) => o.id === ev.defaultOption)?.label ?? ev.defaultOption;
        out.push({
          type: 'toast',
          severity: 'warning',
          title: `${short}: Decision needed: ${ev.title}`,
          // in real seconds at this speed, as the card will count them
          body: `Its ${realSecondsLeft(Math.round(ev.expiresAt - sim.state.time), this.speed)} s timer waits until you are there; ${def} if it runs out.`,
          entity: null,
          siteId: id,
        });
        out.push({ type: 'sound', id: 'warning' });
      }
      this.seenDecisions.set(id, new Set(open.map((e) => e.id)));
    }
    return out;
  }

  /** Can this site be opened now? Returns the reason it cannot (worded as everywhere else, see ui-model/blockers), or null. */
  openBlocker(id: SiteId): string | null {
    const def = siteDef(id);
    if (this.sites.has(id)) return `${def.name} is already open.`;
    const lead = this.active.state;
    return levelBlocker(this.progress.level, def.unlockLevel) ?? reputationBlocker(lead.reputation, def.minReputation) ?? cashBlocker(lead.economy.cash, def.openCost, def.name);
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
      settings: { taskPolicy: lead.settings.taskPolicy, chargeThreshold: lead.settings.chargeThreshold, forkliftsPerDoor: lead.settings.forkliftsPerDoor },
    });
    this.sites.set(id, new Simulation(state));
    this.spread(state);
    return { ok: true, message: `${siteDef(id).name} is open.` };
  }

  switchTo(id: SiteId): boolean {
    if (!this.sites.has(id) || id === this.activeId) return false;
    // leave the old site's pending effects behind (its sounds should not play here); a card the player was
    // looking at there is not news once the site is in the background
    this.active.drainEffects();
    this.seenDecisions.set(this.activeId, new Set(this.active.state.events.filter((e) => !e.resolved).map((e) => e.id)));
    this.activeId = id;
    this.active.drainEffects();
    return true;
  }
}
