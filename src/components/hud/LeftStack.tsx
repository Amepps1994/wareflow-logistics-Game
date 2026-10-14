import { useEffect, useState, type MouseEvent } from 'react';
import { useSim, useNetwork, deepEqual } from '../../hooks/useSim';
import { useUiStore } from '../../stores/uiStore';
import { useProfileStore } from '../../stores/profileStore';
import { firstName } from '../../game/save/profile';
import { runCommand, useGameStore } from '../../stores/gameStore';
import { TUTORIAL_TRUCK, TUTORIAL_OUTBOUND_TRUCK } from '../../game/systems/progressionSystem';
import { realSecondsLeft } from '../../game/simulation/Network';
import { creditLeft } from '../../game/simulation/helpers';
import { creditBlocker } from '../../game/ui-model/blockers';
import { dayReport, lastRecordedDay } from '../../game/ui-model/dayReport';
import { fmtMoney } from '../../utils/format';
import { Button, Progress, cx } from '../ui/primitives';
import { IconGraduationCap, IconCircleAlert, IconTriangleAlert, IconInfo, IconX, IconCrosshair, IconCalendarClock, IconChartColumn } from '../ui/icons';
import { pointOf, selectAndFocus } from './actions';
import { GoalsCard } from './Goals';
import s from './LeftStack.module.css';

/** Left column under the KPI cards: open decision events first (never pushed below the fold by the rest), then the tutorial coach, the end-of-day report and career goals. */
export function LeftStack() {
  return (
    <div className={s.stack} data-hud="left">
      <EventCards />
      <TutorialCard />
      <DayReportCard />
      <GoalsCard />
    </div>
  );
}

// ---------------------------------------------------------------------------
// Tutorial
// ---------------------------------------------------------------------------

interface StepCopy {
  title: string;
  body: string;
}

const STEPS: StepCopy[] = [
  { title: 'Welcome to WareFlow', body: 'Keep goods moving and shipments on time. You run Southfield Distribution Center: trucks, docks, forklifts and stock are all live.' },
  { title: 'Click the arriving truck', body: `${TUTORIAL_TRUCK} is pulling up to the gate with 8 pallets of supplies. Click it in the yard (blue marker) or in the Trucks table.` },
  { title: 'Assign it to a dock', body: 'Press the highlighted “Assign Dock” button in the truck panel (that dock is free), or right-click a free dock in the yard.' },
  { title: 'Watch your forklifts unload', body: 'FL-01 lifts each pallet off the truck and carries it to the racks. Stock on hand only rises when a pallet lands in storage.' },
  { title: 'Complete your first outbound delivery', body: `${TUTORIAL_OUTBOUND_TRUCK} is waiting in staging. Its express order is already staged at Dock 3: assign it there and watch it load and leave.` },
];

/** Step 3 while TRK-2206 is still loading at Dock 1 (it leaves a few seconds into the shift, so most players see the line above). */
const dock1BusyBody = (truckId: string) => `Dock 1 is busy loading ${truckId}, so press “Assign Dock 2” in the truck panel, or right-click Dock 2 in the yard.`;

/** Step 5 once the truck leaves (loaded, or sent off early by the player): the shift ends as it checks out. */
const leavingBody = (to: string, loaded: boolean) => `${TUTORIAL_OUTBOUND_TRUCK} is ${loaded ? 'loaded and ' : ''}leaving for ${to}. The tutorial is complete once it is through the gate.`;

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
      step: Math.min(tut.step, 4),
      unloaded: sh ? sh.picked : 0,
      stored: sh ? sh.loaded : 0,
      total: sh ? sh.totalPallets : 8,
      outLoaded: osh ? osh.loaded : 0,
      outTotal: osh ? osh.totalPallets : 5,
      outDock: out?.assignedDock ?? null,
      // a turned-away order is not going to its customer
      outLeaving: out?.status === 'leaving' && osh?.status !== 'cancelled',
      outTo: out?.destination ?? '',
      dock1Truck: st.docks.D1?.truckId ?? null,
      dock: truck?.assignedDock ?? null,
    };
  });
  if (!t) return null;
  const copy = STEPS[t.step]!;
  // once the truck has a dock the step moves on within a second: Dock 1 may be its own by then
  const body = t.step === 2 && t.dock1Truck && !t.dock ? dock1BusyBody(t.dock1Truck) : t.step === 4 && t.outLeaving ? leavingBody(t.outTo, t.outLoaded >= t.outTotal) : copy.body;
  const ui = useUiStore.getState;
  // the card is gone once the tutorial ends, so the command's answer is shown as a toast
  const skip = () => {
    const r = runCommand('skipTutorial');
    if (r.message) ui().pushToast({ severity: r.ok ? 'info' : 'warning', title: r.message });
  };
  const focus = (e: MouseEvent) => {
    e.preventDefault();
    if (t.step === 1) ui().requestCamera({ kind: 'focus', entity: { kind: 'truck', id: TUTORIAL_TRUCK } });
    else if (t.step === 2) selectAndFocus({ kind: 'truck', id: TUTORIAL_TRUCK });
    else if (t.step === 3) ui().requestCamera({ kind: 'focus', entity: { kind: 'dock', id: t.dock ?? 'D2' } });
    else if (t.step === 4) selectAndFocus({ kind: 'truck', id: TUTORIAL_OUTBOUND_TRUCK });
  };
  return (
    <section className={cx(s.card, s.tutorial)} aria-label="Tutorial" aria-live="polite">
      <header className={s.cardHead}>
        <span className={s.badge}>
          <IconGraduationCap size={15} />
        </span>
        <span className={s.eyebrow}>
          Tutorial · step {t.step + 1} of {STEPS.length}
        </span>
        <button type="button" className={s.close} aria-label="Skip tutorial" title="Skip tutorial" onClick={skip}>
          <IconX size={14} />
        </button>
      </header>
      <h3 className={s.title}>{t.step === 0 && profile ? `${copy.title}, ${firstName(profile)}` : copy.title}</h3>
      <p className={s.body}>{body}</p>
      {t.step === 3 ? (
        <div className={s.meter}>
          <span>
            Unloaded {t.unloaded}/{t.total} · stored {t.stored}/{t.total}
          </span>
          <Progress value={t.stored / Math.max(1, t.total)} tone="info" size="sm" label="Unload progress" />
        </div>
      ) : null}
      {t.step === 4 && (t.outDock || t.outLeaving) ? (
        <div className={s.meter}>
          <span>
            Loaded {t.outLoaded}/{t.outTotal} {t.outDock ? `at Dock ${t.outDock.slice(1)}` : `· leaving for ${t.outTo}`}
          </span>
          <Progress value={t.outLoaded / Math.max(1, t.outTotal)} tone="info" size="sm" label="Loading progress" />
        </div>
      ) : null}
      <div className={s.dots} aria-hidden>
        {STEPS.map((_, i) => (
          <span key={i} className={cx(s.dot, i < t.step && s.dotDone, i === t.step && s.dotOn)} />
        ))}
      </div>
      <footer className={s.actions}>
        {t.step === 0 ? (
          <>
            <Button size="sm" variant="primary" onClick={() => runCommand('tutorialAdvance', 1)}>
              Start
            </Button>
            <Button size="sm" variant="ghost" onClick={skip}>
              Skip tutorial
            </Button>
          </>
        ) : (
          <>
            <Button size="sm" variant="secondary" icon={IconCrosshair} onClick={focus}>
              Show me
            </Button>
            <Button size="sm" variant="ghost" onClick={skip}>
              Skip
            </Button>
          </>
        )}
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
  return (
    <>
      {events.map((e) => {
        const Icon = SEV_ICON[e.severity];
        const options = e.options;
        const defLabel = options.find((o) => o.id === e.def)?.label ?? '';
        return (
          <section key={e.id} ref={revealDecision} className={cx(s.card, s.event, s[`ev-${e.severity}`])} aria-label={`Decision: ${e.title}`} role="region">
            <header className={s.cardHead}>
              <span className={s.badge}>
                <Icon size={15} />
              </span>
              <span className={s.eyebrow}>Decision needed</span>
              <span className={s.timerText} title="Real seconds left to decide">
                {realSecondsLeft(e.leftSec, speed)}s
              </span>
            </header>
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
