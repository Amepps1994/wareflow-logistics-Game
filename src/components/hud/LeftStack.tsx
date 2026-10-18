import { useEffect, useState, type MouseEvent } from 'react';
import { useSim, useNetwork, deepEqual } from '../../hooks/useSim';
import { shownPage, useUiStore } from '../../stores/uiStore';
import { useProfileStore } from '../../stores/profileStore';
import { firstName } from '../../game/save/profile';
import { runCommand, useGameStore } from '../../stores/gameStore';
import { TUTORIAL_OUTBOUND_TRUCK, TUTORIAL_REWARD, TUTORIAL_STEP, TUTORIAL_STEPS, TUTORIAL_TRUCK } from '../../game/config/tutorial';
import { realSecondsLeft } from '../../game/simulation/Network';
import { creditLeft } from '../../game/simulation/helpers';
import { creditBlocker } from '../../game/ui-model/blockers';
import { dayReport, lastRecordedDay } from '../../game/ui-model/dayReport';
import { fmtInt, fmtMoney } from '../../utils/format';
import { LEVELS, levelDef } from '../../game/config/levels';
import { Button, Progress, cx } from '../ui/primitives';
import { IconGraduationCap, IconCircleAlert, IconTriangleAlert, IconInfo, IconX, IconCrosshair, IconCalendarClock, IconChartColumn, IconMinus, IconChevronDown } from '../ui/icons';
import { pointOf, selectAndFocus } from './actions';
import { MilestoneCard } from './Milestones';
import s from './LeftStack.module.css';

/**
 * Left column under the top bar, for what needs the player now: open decision events first (never pushed below the
 * fold by the rest), then a new level or a grown warehouse, the tutorial coach and the end-of-day report. The day's
 * target and the goals are on the Overview page.
 */
export function LeftStack() {
  return (
    <div className={s.stack} data-hud="left">
      <EventCards />
      <MilestoneCard />
      <TutorialCard />
      <DayReportCard />
    </div>
  );
}

// ---------------------------------------------------------------------------
// Tutorial: the guided first shift, a mission in steps
// ---------------------------------------------------------------------------

type CoachTab = 'stock' | 'staff' | 'upgrades' | 'contracts';

interface StepCopy {
  /** What this part of the game is, for the eyebrow ("Unloading", "Stock"…). */
  topic: string;
  title: string;
  body: string;
  /** A tab to open: until it is open the card asks for it (`body`), then explains what is on it (`points`). */
  tab?: CoachTab;
  /** How it works, a line each (shown with the body, or once the step's tab is open). */
  points?: string[];
}

const TAB_NAME: Record<CoachTab, string> = { stock: 'Stock', staff: 'Staff', upgrades: 'Upgrades', contracts: 'Contracts' };

/** The mission's steps, in TUTORIAL_STEP order. */
function stepCopy(step: number, v: { outDock: string; outTo: string; vans: boolean; conveyor: boolean }): StepCopy {
  switch (step) {
    case TUTORIAL_STEP.welcome:
      return {
        topic: 'Mission: your first shift',
        title: 'Welcome to WareFlow',
        body: v.conveyor
          ? `You run ${v.vans ? 'a small van unit' : 'a distribution centre'} at Southfield. Trucks bring mail, parcels and goods in, a conveyor carries them to the sorting area, forklifts put them away, and orders go back out before their deadline.`
          : `You run ${v.vans ? 'a small van unit' : 'a distribution centre'} at Southfield. Trucks bring goods in, forklifts put them away, and orders go back out before their deadline.`,
        points: [
          'This mission walks you through one shift: unloading, stock, loading, staff, upgrades and contracts.',
          `Finish it for $${TUTORIAL_REWARD.cash.toLocaleString('en-US')} and ${TUTORIAL_REWARD.xp} XP.`,
        ],
      };
    case TUTORIAL_STEP.arrival:
      return {
        topic: 'Deliveries',
        title: 'A delivery is arriving',
        body: v.conveyor
          ? `${TUTORIAL_TRUCK} is pulling up to the gate with the post: cages of parcels and mail. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.`
          : `${TUTORIAL_TRUCK} is pulling up to the gate with pallets for your racks. Click it in the yard (blue marker) to see what it carries, or find it in the Trucks list on the Overview tab.`,
      };
    case TUTORIAL_STEP.dock:
      return {
        topic: 'Unloading',
        title: 'Give it a dock',
        body: 'A truck can only unload at a dock door. Press the highlighted Assign Dock button in the truck panel, or right-click a free dock in the yard.',
        points: ['Once the tutorial is over, the yard autopilot gives trucks a dock for you. Your own orders always win.'],
      };
    case TUTORIAL_STEP.unload:
      return v.conveyor
        ? {
            topic: 'Receiving',
            title: 'Watch it ride the conveyor',
            body: 'Dock 2 is your inbound door: the dock checker lifts each cage onto the conveyor, it climbs over the aisle to the sorting area and drops down a chute into a sort lane. A sorter scans, checks and labels it, then a forklift puts it away.',
            points: [
              'Stock only counts once a cage or pallet lands in the racks.',
              'Dock 1 is your outbound door: forklifts pick orders to its staging lane and load them there.',
              'More sorters keep the lanes clear; if they fill up, the conveyor backs up to the door.',
            ],
          }
        : {
            topic: 'Unloading',
            title: 'Watch the forklifts unload',
            body: 'A forklift lifts each pallet off the truck, a dock checker signs for it at the door, and it is carried to a free rack slot.',
            points: ['Stock only counts once a pallet lands in the racks.', 'More forklifts, and a checker at every door, make this faster.'],
          };
    case TUTORIAL_STEP.stock:
      return {
        topic: 'Stock management',
        title: 'Check your stock',
        tab: 'stock',
        body: 'Open the Stock tab at the top of the screen to see what is in your racks.',
        points: [
          'Each product shows units on hand and what is on its way.',
          'Red means below its reorder point: orders for it may leave short. Book a reorder, or wait for the client’s next delivery.',
          'Storage strategy decides which rack each pallet goes to.',
        ],
      };
    case TUTORIAL_STEP.load:
      return {
        topic: 'Loading',
        title: 'Send an order out',
        body: `${TUTORIAL_OUTBOUND_TRUCK}’s express order is picked and waiting at Dock ${v.outDock}. Assign the truck to Dock ${v.outDock}: a forklift loads each pallet and it leaves for ${v.outTo}.`,
        points: ['An order must be out of the gate by its leave-by time. Late ones pay less and cost reputation.'],
      };
    case TUTORIAL_STEP.staff:
      return {
        topic: 'Staff',
        title: 'Meet your crew',
        tab: 'staff',
        body: 'Open the Staff tab to see who works each shift.',
        points: [
          'Operators drive the forklifts, one each. A forklift without one stays parked.',
          'Dock checkers sign pallets in and out at the doors; a gate clerk checks trucks in.',
          'Three shifts cover the day and wages are your biggest cost. Staff get faster with experience, and training speeds that up.',
        ],
      };
    case TUTORIAL_STEP.upgrades:
      return {
        topic: 'Upgrades',
        title: 'Buy your first upgrade',
        tab: 'upgrades',
        body: 'Open the Upgrades tab to spend some of your cash on the site.',
        points: [
          'Upgrades work straight away: forklifts, faster chargers, more racks, better software.',
          'Buy one now. A forklift speed kit is a cheap start; Warehouse size at the top is how the site grows.',
        ],
      };
    case TUTORIAL_STEP.contracts:
      return {
        topic: 'Contracts',
        title: 'Where the work comes from',
        tab: 'contracts',
        body: 'Open the Contracts tab to see your clients.',
        points: [
          'Each client books deliveries and orders every day. New offers arrive every few hours.',
          'Check the workload bar before signing: clients expect most shipments on time and leave if service stays poor.',
          'On-time work earns XP and reputation, and both open the way to bigger things.',
        ],
      };
    default:
      return {
        topic: 'Growing',
        title: 'Grow your business',
        body: v.vans
          ? 'Your unit only takes vans. Grow it, and bigger trucks bring bigger contracts.'
          : 'More work needs more room: grow your sites and open new ones.',
        points: [
          'Level 2 and 65 reputation: grow into a warehouse for lorries and medium contracts.',
          'Level 3 and 75 reputation: a distribution centre for artics and large contracts.',
          'New sites open as you level up and build reputation. The Goals tab shows what to aim for next, with a reward for each.',
        ],
      };
  }
}

/** Step 3 while TRK-2206 is still loading at Dock 1 (it leaves a few seconds into the shift, so most players see the line above). */
const dock1BusyBody = (truckId: string, conveyor: boolean) =>
  conveyor
    ? `Dock 2 is your inbound door, with a conveyor to the sorting area (Dock 1 loads orders: ${truckId} is there now). Press Assign Dock 2 in the truck panel, or right-click Dock 2 in the yard.`
    : `Dock 1 is busy loading ${truckId}, so press Assign Dock 2 in the truck panel, or right-click Dock 2 in the yard.`;

/** The loading step once the truck leaves (loaded, or sent off early by the player). */
const leavingBody = (to: string, loaded: boolean) => `${TUTORIAL_OUTBOUND_TRUCK} is ${loaded ? 'loaded and ' : ''}leaving for ${to}. The step is done once it is through the gate.`;

function TutorialCard() {
  const profile = useProfileStore((p) => p.profile);
  const t = useSim((st) => {
    const tut = st.tutorial;
    if (!tut.active) return null;
    const truck = st.trucks[TUTORIAL_TRUCK];
    const sh = truck ? st.shipments[truck.shipmentId] : undefined;
    const out = st.trucks[TUTORIAL_OUTBOUND_TRUCK];
    const osh = out ? st.shipments[out.shipmentId] : undefined;
    return {
      step: Math.min(tut.step, TUTORIAL_STEP.grow),
      unloaded: sh ? sh.picked : 0,
      stored: sh ? sh.loaded : 0,
      total: sh ? sh.totalPallets : 0,
      outLoaded: osh ? osh.loaded : 0,
      outTotal: osh ? osh.totalPallets : 0,
      outDockNow: out?.assignedDock ?? null,
      outDock: (osh?.plannedDock ?? 'D1').slice(1),
      // a turned-away order is not going to its customer
      outLeaving: out?.status === 'leaving' && osh?.status !== 'cancelled',
      outTo: out?.destination ?? osh?.destination ?? '',
      dock1Truck: st.docks.D1?.truckId ?? null,
      dock: truck?.assignedDock ?? null,
      vans: !!st.building && st.building.size === 1,
      // the delivery's door has a conveyor to the sorting area (a new career's Dock 2)
      conveyor: st.docks.D2?.conveyor === 'fitted',
    };
  }, deepEqual);
  const copy = t ? stepCopy(t.step, { outDock: t.outDock, outTo: t.outTo, vans: t.vans, conveyor: t.conveyor }) : null;
  // a tab step explains the tab once it is the open view
  const tabOpen = useUiStore((u) => !!copy?.tab && shownPage(u) === copy.tab);
  if (!t || !copy) return null;
  // once the truck has a dock the step moves on within a second: Dock 1 may be its own by then
  const body =
    t.step === TUTORIAL_STEP.dock && t.dock1Truck && !t.dock
      ? dock1BusyBody(t.dock1Truck, t.conveyor)
      : t.step === TUTORIAL_STEP.load && t.outLeaving
        ? leavingBody(t.outTo, t.outLoaded >= t.outTotal)
        : copy.body;
  const showPoints = !!copy.points && (!copy.tab || tabOpen);
  const ui = useUiStore.getState;
  const advance = (to: number) => runCommand('tutorialAdvance', to);
  // the mission ends where it last pointed (often an empty staging bay): show the whole site, where the work now comes in
  const finish = () => {
    if (!advance(TUTORIAL_STEP.done).ok) return;
    ui().setFollowing(false);
    ui().requestCamera({ kind: 'overview' });
  };
  // the card is gone once the tutorial ends, so the command's answer is shown as a toast
  const skip = () => {
    const r = runCommand('skipTutorial');
    if (r.message) ui().pushToast({ severity: r.ok ? 'info' : 'warning', title: r.message });
  };
  const focus = (e: MouseEvent) => {
    e.preventDefault();
    if (t.step === TUTORIAL_STEP.arrival) ui().requestCamera({ kind: 'focus', entity: { kind: 'truck', id: TUTORIAL_TRUCK } });
    else if (t.step === TUTORIAL_STEP.dock) selectAndFocus({ kind: 'truck', id: TUTORIAL_TRUCK });
    else if (t.step === TUTORIAL_STEP.unload) ui().requestCamera({ kind: 'focus', entity: { kind: 'dock', id: t.dock ?? 'D2' } });
    else if (t.step === TUTORIAL_STEP.load) selectAndFocus({ kind: 'truck', id: TUTORIAL_OUTBOUND_TRUCK });
  };
  const yard = t.step >= TUTORIAL_STEP.arrival && t.step <= TUTORIAL_STEP.load && t.step !== TUTORIAL_STEP.stock;
  return (
    <section className={cx(s.card, s.tutorial)} aria-label="Tutorial" aria-live="polite">
      <header className={s.cardHead}>
        <span className={s.badge}>
          <IconGraduationCap size={15} />
        </span>
        <span className={s.eyebrow}>
          {copy.topic} · step {t.step + 1} of {TUTORIAL_STEPS}
        </span>
        <button type="button" className={s.close} aria-label="Skip tutorial" title="Skip tutorial" onClick={skip}>
          <IconX size={14} />
        </button>
      </header>
      <h3 className={s.title}>{t.step === TUTORIAL_STEP.welcome && profile ? `${copy.title}, ${firstName(profile)}` : copy.title}</h3>
      <p className={s.body}>{copy.tab && tabOpen ? `This is the ${TAB_NAME[copy.tab]} tab.` : body}</p>
      {showPoints ? (
        <ul className={s.points}>
          {copy.points!.map((p) => (
            <li key={p}>{p}</li>
          ))}
        </ul>
      ) : null}
      {t.step === TUTORIAL_STEP.unload ? (
        <div className={s.meter}>
          <span>
            Unloaded {t.unloaded}/{t.total} · stored {t.stored}/{t.total}
          </span>
          <Progress value={t.stored / Math.max(1, t.total)} tone="info" size="sm" label="Unload progress" />
        </div>
      ) : null}
      {t.step === TUTORIAL_STEP.load && (t.outDockNow || t.outLeaving) ? (
        <div className={s.meter}>
          <span>
            Loaded {t.outLoaded}/{t.outTotal} {t.outDockNow ? `at Dock ${t.outDockNow.slice(1)}` : `· leaving for ${t.outTo}`}
          </span>
          <Progress value={t.outLoaded / Math.max(1, t.outTotal)} tone="info" size="sm" label="Loading progress" />
        </div>
      ) : null}
      <div className={s.dots} aria-hidden>
        {Array.from({ length: TUTORIAL_STEPS }, (_, i) => (
          <span key={i} className={cx(s.dot, i < t.step && s.dotDone, i === t.step && s.dotOn)} />
        ))}
      </div>
      <footer className={s.actions}>
        {t.step === TUTORIAL_STEP.welcome ? (
          <>
            <Button size="sm" variant="primary" onClick={() => advance(TUTORIAL_STEP.arrival)}>
              Start the mission
            </Button>
            <Button size="sm" variant="ghost" onClick={skip}>
              Skip tutorial
            </Button>
          </>
        ) : copy.tab && !tabOpen ? (
          <>
            <Button size="sm" variant="primary" onClick={() => ui().openTab(copy.tab!)}>
              Open {TAB_NAME[copy.tab]}
            </Button>
            <Button size="sm" variant="ghost" onClick={skip}>
              Skip
            </Button>
          </>
        ) : copy.tab ? (
          <>
            {t.step === TUTORIAL_STEP.upgrades ? (
              <Button size="sm" variant="ghost" onClick={() => advance(TUTORIAL_STEP.contracts)}>
                Not now
              </Button>
            ) : (
              <Button size="sm" variant="primary" onClick={() => advance(t.step + 1)}>
                Next
              </Button>
            )}
          </>
        ) : t.step === TUTORIAL_STEP.grow ? (
          <Button size="sm" variant="primary" onClick={finish}>
            Finish the mission
          </Button>
        ) : yard ? (
          <>
            <Button size="sm" variant="secondary" icon={IconCrosshair} onClick={focus}>
              Show me
            </Button>
            <Button size="sm" variant="ghost" onClick={skip}>
              Skip
            </Button>
          </>
        ) : null}
      </footer>
    </section>
  );
}

// ---------------------------------------------------------------------------
// Decision events
// ---------------------------------------------------------------------------

const SEV_ICON = { info: IconInfo, warning: IconTriangleAlert, critical: IconCircleAlert } as const;

/** A new decision mounts at the top of the column: if the player has scrolled the column down, bring it back up so the decision shows whole. Module level, so React calls it once per card, not on every render. */
const revealDecision = (el: HTMLElement | null) => {
  el?.parentElement?.scrollTo({ top: 0, behavior: 'smooth' });
};

function EventCards() {
  const events = useSim(
    (st) =>
      st.events
        .filter((e) => !e.resolved)
        .map((e) => ({
          id: e.id,
          title: e.title,
          message: e.message,
          severity: e.severity,
          left: Math.max(0, (e.expiresAt - st.time) / Math.max(1, e.expiresAt - e.createdAt)),
          leftSec: Math.max(0, Math.ceil(e.expiresAt - st.time)),
          // a paid option past the credit line is shown but cannot be taken (the command refuses it too)
          options: e.options.map((o) => ({ id: o.id, label: o.label, tone: o.tone, hint: o.hint, why: o.cost ? creditBlocker(creditLeft(st), o.cost) : null })),
          def: e.defaultOption,
          entityKind: e.entity?.kind ?? '',
          entityId: e.entity?.id ?? '',
        })),
    deepEqual,
  );
  // the timer counts sim seconds; the label shows the real ones at the speed the clock runs while it waits
  const speed = useGameStore((g) => g.speed);
  // folded to its title and timer by the player: still counting down, and its default still applies when time is up
  const folded = useUiStore((u) => u.foldedEvents);
  return (
    <>
      {events.map((e) => {
        const Icon = SEV_ICON[e.severity];
        const options = e.options;
        const defLabel = options.find((o) => o.id === e.def)?.label ?? '';
        const fold = folded.includes(e.id);
        const toggle = () => useUiStore.getState().setEventFolded(e.id, !fold);
        return (
          <section key={e.id} ref={fold ? undefined : revealDecision} className={cx(s.card, s.event, s[`ev-${e.severity}`], fold && s.folded)} aria-label={`Decision: ${e.title}`} role="region">
            <header className={s.cardHead}>
              <span className={s.badge}>
                <Icon size={15} />
              </span>
              <span className={s.eyebrow}>Decision needed</span>
              <span className={s.timerText} title="Real seconds left to decide">
                {realSecondsLeft(e.leftSec, speed)}s
              </span>
              <button type="button" className={s.close} aria-expanded={!fold} aria-label={fold ? `Show the decision: ${e.title}` : 'Fold this decision to its title (it keeps counting down)'} title={fold ? 'Show the decision' : 'Fold to its title'} onClick={toggle}>
                {fold ? <IconChevronDown size={15} /> : <IconMinus size={15} />}
              </button>
            </header>
            {fold ? (
              <>
                <button type="button" className={s.foldedTitle} onClick={toggle} title={`If you don't decide: ${defLabel}`}>
                  {e.title}
                  <span>If you don't decide: {defLabel}</span>
                </button>
                <div className={s.countdown} title={`If you don't decide: ${defLabel}`}>
                  <span style={{ transform: `scaleX(${e.left})` }} />
                </div>
              </>
            ) : (
              <>
                <h3 className={s.title}>{e.title}</h3>
                <p className={s.body}>{e.message}</p>
                {e.entityKind ? (
                  <button type="button" className={s.link} onClick={() => selectAndFocus({ kind: e.entityKind as 'truck', id: e.entityId })}>
                    Show {e.entityId}
                  </button>
                ) : null}
                <div className={s.options}>
                  {options.map((o) => (
                    <Button
                      key={o.id}
                      size="sm"
                      variant={o.tone === 'primary' ? 'primary' : o.tone === 'danger' ? 'danger' : 'secondary'}
                      title={o.why ?? o.hint}
                      disabled={!!o.why}
                      onClick={(ev: MouseEvent) => {
                        const at = pointOf(ev); // a keyboard "click" has no pointer position: ping over the button, before the card goes
                        const r = runCommand('resolveEvent', e.id, o.id);
                        useUiStore.getState().showPing(at.x, at.y, r.ok ? o.label : r.message, r.ok);
                      }}
                    >
                      {o.label}
                    </Button>
                  ))}
                </div>
                <div className={s.optionHints}>
                  {options.map((o) => (
                    <span key={o.id}>
                      <b>{o.label}:</b> {o.why ?? o.hint}
                    </span>
                  ))}
                </div>
                <div className={s.countdown} title={`If you don't decide: ${defLabel}`}>
                  <span style={{ transform: `scaleX(${e.left})` }} />
                </div>
              </>
            )}
          </section>
        );
      })}
    </>
  );
}

// ---------------------------------------------------------------------------
// End-of-day report
// ---------------------------------------------------------------------------

/** Shown when a day closes at midnight while playing (not for days already on record when the career was opened). */
/** The day's XP in the report, and how far the company now is from the next network level. */
function ReportXp({ xp }: { xp: number }) {
  const lvl = useNetwork((n) => ({ level: n.progress.level, xp: Math.floor(n.progress.xp) }), deepEqual);
  const next = LEVELS.find((l) => l.level === lvl.level + 1);
  const from = levelDef(lvl.level).xp;
  return (
    <div className={s.reportXp}>
      <span>
        <b>+{fmtInt(xp)} XP</b> {next ? `· level ${next.level} in ${fmtInt(Math.max(0, next.xp - lvl.xp))} XP` : '· top level'}
      </span>
      {next ? <Progress value={(lvl.xp - from) / (next.xp - from)} tone="info" size="sm" label={`Progress to network level ${next.level}`} /> : null}
    </div>
  );
}

function DayReportCard() {
  const [day, setDay] = useState<number | null>(null);
  useEffect(() => {
    let network = useGameStore.getState().network;
    let seen = lastRecordedDay(network.states);
    return useGameStore.subscribe((st) => {
      if (st.network !== network) {
        // another career: its old days are not news
        network = st.network;
        seen = lastRecordedDay(network.states);
        setDay(null);
        return;
      }
      const d = lastRecordedDay(network.states);
      if (d <= seen) return;
      seen = d;
      if (useUiStore.getState().settings.dayReport) setDay(d);
    });
  }, []);
  const r = useNetwork((n) => (day === null ? null : dayReport(n.states, day)), deepEqual);
  if (!r) return null;
  const ui = useUiStore.getState;
  const close = () => setDay(null);
  const open = (tab: 'performance' | 'upgrades' | 'staff') => {
    ui().openTab(tab);
    close();
  };
  return (
    <section className={cx(s.card, s.report, s[`report-${r.tone}`])} aria-label={`Day ${r.day} report`} aria-live="polite">
      <header className={s.cardHead}>
        <span className={s.badge}>
          <IconCalendarClock size={15} />
        </span>
        <span className={s.eyebrow}>Day {r.day} report</span>
        <button type="button" className={s.close} aria-label="Close the day report" title="Close" onClick={close}>
          <IconX size={14} />
        </button>
      </header>
      <h3 className={s.title}>{r.headline}</h3>
      <div className={s.reportNet}>
        <strong className={r.net >= 0 ? s.pos : s.neg}>{fmtMoney(r.net, { sign: true })}</strong>
        <span>
          net
          {r.vsPrevious !== null ? (
            <>
              {' · '}
              <span className={r.vsPrevious >= 0 ? s.pos : s.neg}>{fmtMoney(r.vsPrevious, { sign: true, compact: true })}</span> vs day {r.day - 1}
            </>
          ) : null}
        </span>
      </div>
      <dl className={s.reportFigures}>
        <div>
          <dt>Revenue</dt>
          <dd>{fmtMoney(r.revenue, { compact: true })}</dd>
        </div>
        <div>
          <dt>Costs</dt>
          <dd>{fmtMoney(r.costs, { compact: true })}</dd>
        </div>
        <div>
          <dt>Penalties</dt>
          <dd className={cx(r.penalties > 0 && s.neg)}>{fmtMoney(r.penalties, { compact: true })}</dd>
        </div>
        <div>
          <dt>Shipped</dt>
          <dd>{r.shipments}</dd>
        </div>
        <div>
          <dt>Late</dt>
          <dd className={cx(r.late > 0 && s.neg)}>{r.late}</dd>
        </div>
        <div>
          <dt>On time</dt>
          <dd>{r.onTime === null ? '–' : `${Math.round(r.onTime * 100)}%`}</dd>
        </div>
      </dl>
      {r.xp !== null ? <ReportXp xp={r.xp} /> : null}
      {r.sites.length ? (
        <ul className={s.reportSites} aria-label="By site">
          {r.sites.map((x) => (
            <li key={x.siteId}>
              <span>{x.name}</span>
              <span>
                {x.shipments} shipped{x.late ? `, ${x.late} late` : ''}
              </span>
              <span className={x.net >= 0 ? s.pos : s.neg}>{fmtMoney(x.net, { sign: true, compact: true })}</span>
            </li>
          ))}
        </ul>
      ) : null}
      {r.advice ? (
        <div className={s.reportAdvice}>
          <span className={s.reportAdviceLabel}>Fix first</span>
          <b>{r.advice.title}</b>
          <span>{r.advice.detail}</span>
        </div>
      ) : null}
      <footer className={s.actions}>
        <Button size="sm" variant="secondary" icon={IconChartColumn} onClick={() => open('performance')}>
          Performance
        </Button>
        {r.advice?.upgrade ? (
          <Button size="sm" variant="ghost" onClick={() => open('upgrades')}>
            Upgrades
          </Button>
        ) : r.advice?.staff ? (
          <Button size="sm" variant="ghost" onClick={() => open('staff')}>
            Staff
          </Button>
        ) : null}
        <Button size="sm" variant="ghost" onClick={close}>
          Close
        </Button>
      </footer>
    </section>
  );
}
