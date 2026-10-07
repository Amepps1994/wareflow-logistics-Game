import type { MouseEvent } from 'react';
import { useSim, deepEqual } from '../../hooks/useSim';
import { useUiStore } from '../../stores/uiStore';
import { runCommand } from '../../stores/gameStore';
import { TUTORIAL_TRUCK, TUTORIAL_OUTBOUND_TRUCK } from '../../game/systems/progressionSystem';
import { Button, Progress, cx } from '../ui/primitives';
import { IconGraduationCap, IconCircleAlert, IconTriangleAlert, IconInfo, IconX, IconCrosshair } from '../ui/icons';
import { selectAndFocus } from './actions';
import s from './LeftStack.module.css';

/** Left column under the KPI cards: the tutorial coach and open decision events. */
export function LeftStack() {
  return (
    <div className={s.stack}>
      <TutorialCard />
      <EventCards />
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
  { title: 'Assign it to a dock', body: 'Dock 1 is busy loading TRK-2206, so press “Assign Dock 2” in the truck panel, or right-click Dock 2 in the yard.' },
  { title: 'Watch your forklifts unload', body: 'FL-01 lifts each pallet off the truck and carries it to the racks. Stock on hand only rises when a pallet lands in storage.' },
  { title: 'Complete your first outbound delivery', body: `${TUTORIAL_OUTBOUND_TRUCK} is waiting in staging. Its express order is already staged at Dock 3: assign it there and watch it load and leave.` },
];

function TutorialCard() {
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
    };
  });
  if (!t) return null;
  const copy = STEPS[t.step]!;
  const ui = useUiStore.getState;
  const focus = (e: MouseEvent) => {
    e.preventDefault();
    if (t.step === 1) ui().requestCamera({ kind: 'focus', entity: { kind: 'truck', id: TUTORIAL_TRUCK } });
    else if (t.step === 2) selectAndFocus({ kind: 'truck', id: TUTORIAL_TRUCK });
    else if (t.step === 3) ui().requestCamera({ kind: 'focus', entity: { kind: 'dock', id: 'D2' } });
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
        <button type="button" className={s.close} aria-label="Skip tutorial" title="Skip tutorial" onClick={() => runCommand('skipTutorial')}>
          <IconX size={14} />
        </button>
      </header>
      <h3 className={s.title}>{copy.title}</h3>
      <p className={s.body}>{copy.body}</p>
      {t.step === 3 ? (
        <div className={s.meter}>
          <span>
            Unloaded {t.unloaded}/{t.total} · stored {t.stored}/{t.total}
          </span>
          <Progress value={t.stored / Math.max(1, t.total)} tone="info" size="sm" label="Unload progress" />
        </div>
      ) : null}
      {t.step === 4 && t.outDock ? (
        <div className={s.meter}>
          <span>
            Loaded {t.outLoaded}/{t.outTotal} at Dock {t.outDock.slice(1)}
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
            <Button size="sm" variant="ghost" onClick={() => runCommand('skipTutorial')}>
              Skip tutorial
            </Button>
          </>
        ) : (
          <>
            <Button size="sm" variant="secondary" icon={IconCrosshair} onClick={focus}>
              Show me
            </Button>
            <Button size="sm" variant="ghost" onClick={() => runCommand('skipTutorial')}>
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
          options: e.options.map((o) => ({ id: o.id, label: o.label, tone: o.tone, hint: o.hint })),
          def: e.defaultOption,
          entityKind: e.entity?.kind ?? '',
          entityId: e.entity?.id ?? '',
        })),
    deepEqual,
  );
  return (
    <>
      {events.map((e) => {
        const Icon = SEV_ICON[e.severity];
        const options = e.options;
        const defLabel = options.find((o) => o.id === e.def)?.label ?? '';
        return (
          <section key={e.id} className={cx(s.card, s.event, s[`ev-${e.severity}`])} aria-label={`Decision: ${e.title}`} role="alertdialog">
            <header className={s.cardHead}>
              <span className={s.badge}>
                <Icon size={15} />
              </span>
              <span className={s.eyebrow}>Decision needed</span>
              <span className={s.timerText}>{e.leftSec}s</span>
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
                  title={o.hint}
                  onClick={(ev: MouseEvent) => {
                    const r = runCommand('resolveEvent', e.id, o.id);
                    useUiStore.getState().showPing(ev.clientX, ev.clientY, r.ok ? o.label : r.message, r.ok);
                  }}
                >
                  {o.label}
                </Button>
              ))}
            </div>
            <div className={s.optionHints}>
              {options.map((o) => (
                <span key={o.id}>
                  <b>{o.label}:</b> {o.hint}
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
