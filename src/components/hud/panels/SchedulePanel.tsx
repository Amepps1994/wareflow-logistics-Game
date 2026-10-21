import type { MouseEvent } from 'react';
import { useSim, deepEqual } from '../../../hooks/useSim';
import { getState, runCommand } from '../../../stores/gameStore';
import { useUiStore } from '../../../stores/uiStore';
import { scheduleView, type ScheduleSlot, type ScheduleTruck, type SpreadView } from '../../../game/ui-model/schedule';
import { planSpread } from '../../../game/systems/doorTimeline';
import { APPOINTMENTS } from '../../../game/config/appointments';
import { Button, Chip, IconTile, Section, cx } from '../../ui/primitives';
import { IconArrowDownToLine, IconArrowUpFromLine, IconCalendarClock, IconRotateCcw, IconShuffle } from '../../ui/icons';
import { EntityLink, Note, panelStyles as ps } from './common';
import cs from './SchedulePanel.module.css';

/** Run a command and show its result by the pointer (or the panel, from the keyboard). */
function act(e: MouseEvent<HTMLElement>, run: () => { ok: boolean; message: string }) {
  if (e.detail > 1) return;
  const r = run();
  const box = e.currentTarget.getBoundingClientRect();
  const x = e.clientX || box.left + box.width / 2;
  const y = e.clientY || box.top;
  useUiStore.getState().showPing(x, y, r.message, r.ok);
}

/**
 * The Dock schedule: the next hour's trucks by quarter-hour slot, what each booked one can move by and why not,
 * "Spread arrivals", and the rest of the day by the hour from the contracts. Opened from the Contracts page's door
 * waits, a dock's panel, the trucks list or the B key.
 */
export function SchedulePanel() {
  const v = useSim(scheduleView, deepEqual);
  const booked = v.slots.reduce((a, sl) => a + sl.trucks.filter((t) => t.stage === 'booked').length, 0);
  return (
    <div className={ps.view}>
      <header className={ps.head} style={{ gridTemplateColumns: 'auto 1fr' }}>
        <IconTile icon={IconCalendarClock} tone="info" size="lg" />
        <div className={ps.headText}>
          <span className={ps.eyebrow}>Arrivals · {v.siteCode}</span>
          <h2 className={ps.title}>Dock schedule</h2>
          <span className={ps.subtitle}>
            {v.freeLeft} of {v.allowance} free changes left today · then ${v.fee} a change
            {v.feesToday ? ` · $${v.feesToday} in fees today` : ''}
          </span>
        </div>
      </header>

      <Note tone={v.yardTone === 'bad' ? 'bad' : v.yardTone === 'warn' ? 'warn' : undefined}>
        <b>Next hour (estimate):</b> {v.yard}. {doorLine(v.doors)}
      </Note>

      <Spread spread={v.spread} paid={v.spreadPaid} freeLeft={v.freeLeft} />

      <Section title="Booked arrivals" aside={booked ? `${booked} booked` : 'none booked'}>
        <p className={ps.hint}>
          Clients book each truck 20 to 40 minutes ahead. Until the driver sets off you can ask for another slot, {APPOINTMENTS.step} minutes at a time: up to {APPOINTMENTS.maxLater} later or{' '}
          {APPOINTMENTS.maxEarlier} sooner. The deadline stays, so a truck moved later has less time once it is here.
        </p>
        <div className={cs.slots}>
          {v.slots.map((sl) => (
            <Slot key={sl.key} sl={sl} doors={v.doors} />
          ))}
        </div>
      </Section>

      <Section title="Later today" aside="forecast">
        <p className={ps.hint}>Trucks an hour your contracts are expected to bring, and the door wait the capacity forecast gives that hour. Rush hours are marked.</p>
        <table className={cs.bands}>
          <thead>
            <tr>
              <th scope="col">Hour</th>
              <th scope="col" title="Deliveries an hour">
                In
              </th>
              <th scope="col" title="Orders an hour">
                Out
              </th>
              <th scope="col">Door wait</th>
            </tr>
          </thead>
          <tbody>
            {v.bands.map((b) => (
              <tr key={b.hour} className={cx(b.rush && cs.rush)}>
                <th scope="row">
                  {b.hour}
                  {b.rush ? <span className={cs.rushTag}>rush</span> : null}
                </th>
                <td>{b.inbound.toFixed(1)}</td>
                <td>{b.outbound.toFixed(1)}</td>
                <td className={cs[`risk-${b.risk}`]}>{b.wait.replace('likely waits ', '')}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </Section>

      <ul className={cs.risks} aria-label="What the estimates leave out">
        {v.risks.map((r) => (
          <li key={r}>{r}</li>
        ))}
      </ul>
    </div>
  );
}

function doorLine(d: { inbound: number; outbound: number; conveyor: number }): string {
  const conv = d.conveyor ? ` (${d.conveyor} with a conveyor)` : '';
  return `${d.inbound} door${d.inbound === 1 ? ' takes' : 's take'} deliveries${conv}, ${d.outbound} ${d.outbound === 1 ? 'takes' : 'take'} orders.`;
}

function Spread({ spread, paid, freeLeft }: { spread: SpreadView | null; paid: SpreadView | null; freeLeft: number }) {
  const apply = (e: MouseEvent<HTMLElement>, withFees: boolean) =>
    act(e, () => {
      // the plan as it stands this moment (the game may have moved on since the panel drew it); every move is checked again
      const p = planSpread(getState(), { paid: withFees });
      return runCommand('applyArrivalPlan', p.moves, withFees);
    });
  if (!spread && !paid) {
    return (
      <div className={cs.spread}>
        <p className={cs.spreadText}>
          <IconShuffle size={15} /> Nothing to spread: no booked arrival can be moved to save a likely wait without making a truck reach its door later.
        </p>
      </div>
    );
  }
  return (
    <div className={cs.spread}>
      {spread ? (
        <>
          <p className={cs.spreadText}>
            <b>Spread arrivals:</b> could save {spread.saves}; uses {spread.free} of your {freeLeft} free change{freeLeft === 1 ? '' : 's'}. No truck should reach its door later for it. Most waits are short, so a
            long one the schedule expects comes true only now and then (about one in three in test games): it moves a truck only for a wait well beyond the move.
          </p>
          <PlanMoves moves={spread.moves} />
          <Button size="sm" variant="primary" icon={IconShuffle} onClick={(e: MouseEvent<HTMLButtonElement>) => apply(e, false)}>
            Spread arrivals
          </Button>
        </>
      ) : null}
      {paid && paid.charged > 0 ? (
        <>
          <p className={cs.spreadText}>
            {spread ? 'With carrier fees as well: ' : <b>No free changes left. With carrier fees: </b>}
            could save {paid.saves}, for ${paid.fees} (not refunded if you undo a move).
          </p>
          <PlanMoves moves={paid.moves} />
          <Button size="sm" variant="secondary" icon={IconShuffle} onClick={(e: MouseEvent<HTMLButtonElement>) => apply(e, true)}>
            Spread with fees · ${paid.fees}
          </Button>
        </>
      ) : null}
    </div>
  );
}

function Slot({ sl, doors }: { sl: ScheduleSlot; doors: { inbound: number; outbound: number } }) {
  const full = (n: number, d: number) => (d > 0 && n >= d ? cs.full : undefined);
  return (
    <div className={cx(cs.slot, sl.now && cs.nowSlot)}>
      <div className={cs.slotHead}>
        <span className={cs.slotTime}>{sl.now ? `Now · ${sl.at}` : sl.at}</span>
        <span className={cs.slotCount}>
          <span className={full(sl.inbound, doors.inbound)} title="Booked deliveries in this quarter-hour against the doors that take them">
            <IconArrowDownToLine size={13} /> {sl.inbound}/{doors.inbound}
          </span>
          <span className={full(sl.outbound, doors.outbound)} title="Booked orders in this quarter-hour against the doors that take them">
            <IconArrowUpFromLine size={13} /> {sl.outbound}/{doors.outbound}
          </span>
        </span>
      </div>
      {sl.trucks.length ? sl.trucks.map((t) => <TruckRow key={t.id} t={t} />) : <p className={cs.emptySlot}>Free</p>}
    </div>
  );
}

const STAGE_LABEL: Record<ScheduleTruck['stage'], string> = { booked: 'booked', road: 'on the road', yard: 'in the yard', door: 'to a door' };

function TruckRow({ t }: { t: ScheduleTruck }) {
  const Dir = t.direction === 'inbound' ? IconArrowDownToLine : IconArrowUpFromLine;
  return (
    <div className={cs.truck}>
      <div className={cs.truckTop}>
        <Dir size={14} aria-label={t.direction === 'inbound' ? 'Delivery' : 'Order'} />
        <EntityLink entity={{ kind: 'truck', id: t.id }}>{t.id}</EntityLink>
        <span className={cs.who} title={t.who}>
          {t.who} · {t.pallets} pal
        </span>
        <Chip tone={t.waitTone} iconless className={cs.waitChip}>
          {t.wait}
        </Chip>
      </div>
      <div className={cs.truckMeta}>
        {t.eta === 'here' ? STAGE_LABEL[t.stage] : `${STAGE_LABEL[t.stage]} for ${t.eta}`}
        {t.moved ? ` (moved ${t.moved} from ${t.firstEta})` : ''} · done by {t.due}
      </div>
      {t.moves.length || t.canUndo ? (
        <div className={cs.moves} role="group" aria-label={`Move ${t.id}`}>
          {t.moves.map((m) => (
            <button
              key={m.minutes}
              type="button"
              className={cs.move}
              disabled={!m.ok}
              title={m.tip}
              aria-label={`${t.id} ${Math.abs(m.minutes)} minutes ${m.minutes > 0 ? 'later' : 'earlier'}${m.ok ? '' : `: ${m.tip}`}`}
              onClick={(e) => act(e, () => runCommand('rebookArrival', t.id, m.minutes))}
            >
              {m.label}
            </button>
          ))}
          {t.canUndo ? (
            <button type="button" className={cx(cs.move, cs.undo)} title={`Back to its first slot, ${t.firstEta}`} onClick={(e) => act(e, () => runCommand('undoRebooking', t.id))}>
              <IconRotateCcw size={12} /> Undo
            </button>
          ) : null}
        </div>
      ) : null}
      {t.fixed ? <div className={cs.fixed}>{t.fixed}</div> : null}
      {t.note ? <div className={cs.fixed}>{t.note}</div> : null}
    </div>
  );
}

/** Each move of a plan: its arrival now and after, the deadline it keeps, and the time it leaves (tight ones flagged). */
function PlanMoves({ moves }: { moves: SpreadView['moves'] }) {
  return (
    <ul className={cs.planMoves} aria-label="The moves">
      {moves.map((m) => (
        <li key={m.id} className={m.tight ? cs.tight : undefined}>
          <b>{m.id}</b> {m.from} → {m.to} · deadline {m.due} (unchanged) · {m.spare} min to spare after its door time
          {m.tight ? ': tight, a slow door could still make it late' : ''}
        </li>
      ))}
    </ul>
  );
}
