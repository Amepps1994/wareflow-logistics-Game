import type { MouseEvent } from 'react';
import { useSim, rowsEqual, deepEqual } from '../../../hooks/useSim';
import { getState } from '../../../stores/gameStore';
import { carrier } from '../../../data/carriers';
import { freightWords } from '../../../data/products';
import { TRUCK_STATUS_LABEL, TRUCK_STATUS_TONE, shipmentClock, truckActivity } from '../../../game/ui-model/describe';
import { truckProgress } from '../../../game/systems/truckSystem';
import { isDockedStatus, isOnSite } from '../../../game/simulation/helpers';
import { TUTORIAL_STEP, TUTORIAL_TRUCK } from '../../../game/systems/progressionSystem';
import { NOT_SET, clockString, fmtDuration, fmtMoney, fmtSpeedKmh, gameMinutes, isSet } from '../../../utils/format';
import { KV, Progress, Section, cx } from '../../ui/primitives';
import { IconTruck, IconFocus, IconLocateFixed, IconStar } from '../../ui/icons';
import { IconButton } from '../../ui/primitives';
import { dockOptionsForTruck, focusAction, followAction, perform, pointOf, truckActions, canTakeDock } from '../actions';
import { shipmentDelayText } from '../../../game/ui-model/delays';
import { doorName, tripSummary } from '../../../game/ui-model/views';
import { ActionButtons, EntityLink, Note, PanelHead, panelStyles as s } from './common';

const KIND_LABEL = { van: 'Van', box: 'Lorry', semi: 'Artic (articulated lorry)' } as const;

/** Vehicle detail panel: live status, cargo, progress and dock assignment. */
export function TruckPanel({ id }: { id: string }) {
  const v = useSim((st) => {
    const t = st.trucks[id];
    if (!t) return null;
    const sh = st.shipments[t.shipmentId];
    const docked = isDockedStatus(t);
    const since = isSet(t.waitStartAt) ? t.waitStartAt : NOT_SET;
    // an outbound truck counts down to when it must leave, not to delivery at the customer a road trip later
    const clock = sh ? shipmentClock(st, sh) : null;
    return {
      id: t.id,
      carrier: carrier(t.carrierId).name,
      driver: t.driver,
      plate: t.plate,
      kind: KIND_LABEL[t.kind],
      direction: t.direction,
      status: t.status,
      activity: truckActivity(st, t),
      shipmentId: sh?.id ?? null,
      origin: t.origin,
      destination: t.direction === 'inbound' ? `${st.siteName}${t.assignedDock ? ` · ${doorName(st, t.assignedDock)}` : ''}` : t.destination,
      assignedDockName: doorName(st, t.assignedDock),
      priorityClass: sh?.priority ?? 'standard',
      eta: clockString(t.eta),
      arrivedAt: isSet(t.gateInAt) ? clockString(t.gateInAt) : '',
      speed: Math.round(Math.abs(t.speed) * 10) / 10,
      onSite: isOnSite(t),
      spawned: t.spawned,
      onBoard: t.cargo.length,
      /** What the client ordered: cages of mail and parcels, pallets of goods. */
      carries: sh ? freightWords(sh.lines) : '',
      capacity: t.capacity,
      total: sh?.totalPallets ?? t.cargo.length,
      done: sh ? (t.direction === 'inbound' ? sh.totalPallets - t.cargo.length : t.cargo.length) : 0,
      progress: docked ? Math.round(truckProgress({ s: st }, t) * 100) / 100 : null,
      waitMin: isSet(since) ? Math.round(gameMinutes(st.time - since)) : 0,
      lost: sh ? shipmentDelayText(sh) : '',
      clockLabel: clock?.label ?? 'Deadline',
      clockText: clock?.text ?? '—',
      due: clock?.due ?? '',
      minsLeft: clock?.left ?? 0,
      overdue: clock?.late ?? false,
      finished: sh ? sh.status === 'delivered' || sh.status === 'cancelled' : false,
      hold: t.hold,
      priority: t.priority,
      note: t.note,
      condition: Math.round(t.condition),
      plannedDock: t.direction === 'outbound' && sh?.plannedDock && !t.assignedDock ? sh.plannedDock.slice(1) : '',
      stagedReady: t.direction === 'outbound' && sh ? sh.picked >= sh.totalPallets - sh.short : false,
      tutorialAssign: st.tutorial.active && st.tutorial.step === TUTORIAL_STEP.dock && t.id === TUTORIAL_TRUCK && !t.assignedDock,
      dock1Truck: st.docks.D1?.truckId ?? null,
      canDock: canTakeDock(t),
      assignedDock: t.assignedDock,
    };
  });
  const docks = useSim(
    (st) => {
      const t = st.trucks[id];
      if (!t || !canTakeDock(t)) return [];
      return dockOptionsForTruck(st, t).map((o) => ({ dockId: o.dockId, number: o.number, state: o.state, detail: o.detail, recommended: o.recommended, label: o.action.label }));
    },
    rowsEqual,
  );
  if (!v) return <TripDone id={id} />;
  const ref = { kind: 'truck' as const, id };
  const assign = (dockId: string, e: MouseEvent<HTMLButtonElement>) => {
    const st = getState();
    const t = st.trucks[id];
    if (!t) return;
    const opt = dockOptionsForTruck(st, t).find((o) => o.dockId === dockId);
    if (opt) perform(opt.action, pointOf(e));
  };
  return (
    <div className={s.view}>
      <PanelHead
        icon={IconTruck}
        tone={v.direction === 'inbound' ? 'info' : 'accent'}
        eyebrow={`${v.direction === 'inbound' ? 'Inbound' : 'Outbound'} · ${v.kind}`}
        title={
          <>
            {v.id} {v.priority ? <IconStar size={15} style={{ color: 'var(--amber-500)', verticalAlign: '-1px' }} aria-label="Prioritized" /> : null}
          </>
        }
        subtitle={`${v.carrier} · ${v.plate}`}
        chip={TRUCK_STATUS_LABEL[v.status]}
        chipTone={TRUCK_STATUS_TONE[v.status]}
        actions={
          <>
            <IconButton icon={IconFocus} label="Focus camera (F)" size="sm" onClick={(e) => perform(focusAction(ref), pointOf(e))} />
            <IconButton icon={IconLocateFixed} label="Follow with camera" size="sm" onClick={(e) => perform(followAction(ref), pointOf(e))} />
          </>
        }
      />
      <p className={s.hint} style={{ marginTop: 6 }}>
        {v.activity}
        {v.hold ? ' · on hold' : ''}
      </p>

      {v.progress !== null ? (
        <div className={s.progressBlock}>
          <div className={s.progressHead}>
            <span>{v.direction === 'inbound' ? 'Unloading' : 'Loading'}</span>
            <b>
              {v.done}/{v.total} pallets · {Math.round(v.progress * 100)}%
            </b>
          </div>
          <Progress value={v.progress} tone="good" label="Dock progress" />
        </div>
      ) : null}

      {v.tutorialAssign ? (
        <Note>
          {v.dock1Truck
            ? `Dock 1 is busy loading ${v.dock1Truck}. Click “Assign Dock 2” below, or right-click Dock 2 in the yard.`
            : 'Click the highlighted “Assign Dock” button below (that dock is free), or right-click a free dock in the yard.'}
        </Note>
      ) : null}
      {v.plannedDock && v.canDock ? (
        <Note>
          This order is staged at Dock {v.plannedDock}
          {v.stagedReady ? ' and ready to load' : ''}. Docking there saves the forklifts a trip.
        </Note>
      ) : null}
      {v.status === 'waiting' && v.note ? <Note tone="warn">{v.note}</Note> : null}

      {v.canDock && docks.length ? (
        <Section title="Assign dock" aside={v.assignedDock ? `${v.assignedDockName} booked` : 'pick a dock'}>
          <div className={s.dockGrid}>
            {docks.map((d) => (
              <button
                key={d.dockId}
                type="button"
                className={cx(
                  s.dockBtn,
                  d.state === 'free' && s.dockFree,
                  d.state === 'busy' && s.dockBusy,
                  d.state === 'offline' && s.dockOffline,
                  d.state === 'assigned' && s.dockAssigned,
                  d.recommended && d.state === 'free' && s.dockRecommended,
                )}
                disabled={d.state === 'offline' || d.state === 'assigned'}
                title={`${d.label}: ${d.detail}`}
                aria-label={`${d.label} (${d.detail})`}
                onClick={(e) => assign(d.dockId, e)}
              >
                <span className={s.dockBtnName}>{d.label}</span>
                <span className={s.dockBtnDetail}>{d.detail}</span>
              </button>
            ))}
          </div>
        </Section>
      ) : null}

      <Section title="Details">
        <div className={s.kvs}>
          <KV label="Carrier">{v.carrier}</KV>
          <KV label="Driver">{v.driver}</KV>
          <KV label="Shipment">{v.shipmentId ? <EntityLink entity={{ kind: 'shipment', id: v.shipmentId }}>#{v.shipmentId}</EntityLink> : '—'}</KV>
          <KV label={v.direction === 'inbound' ? 'From' : 'Destination'}>{v.direction === 'inbound' ? v.origin : v.destination}</KV>
          {v.direction === 'inbound' ? <KV label="Deliver to">{v.destination}</KV> : null}
          <KV label={v.arrivedAt ? 'Arrived' : 'ETA'}>{v.arrivedAt || v.eta}</KV>
          <KV label={v.clockLabel} tone={v.overdue ? 'bad' : !v.finished && v.minsLeft < 15 ? 'warn' : undefined}>
            {v.clockText}
          </KV>
          {v.due ? <KV label="Due at customer">{v.due}</KV> : null}
          <KV label="Speed">{v.spawned ? `${fmtSpeedKmh(v.speed)}${v.onSite ? ' inside facility' : ''}` : 'Not on site yet'}</KV>
          {v.carries ? (
            <KV label={v.direction === 'inbound' ? 'Delivering' : 'Order'} wrap>
              {v.carries}
            </KV>
          ) : null}
          <KV label="Cargo">
            {v.onBoard} / {v.capacity} pallets
          </KV>
          {v.waitMin > 0 ? (
            <KV label="Waiting" tone={v.waitMin > 25 ? 'warn' : undefined}>
              {fmtDuration(v.waitMin)}
            </KV>
          ) : null}
          {v.lost ? (
            <KV label="Time lost" tone={v.overdue ? 'bad' : undefined} wrap>
              {v.lost}
            </KV>
          ) : null}
          <KV label="Priority">{v.priority ? 'Prioritized by you' : v.priorityClass === 'standard' ? 'Standard' : v.priorityClass === 'rush' ? 'Rush order' : 'Express'}</KV>
          <KV label="Vehicle condition" tone={v.condition < 60 ? 'warn' : undefined}>
            {v.condition}%
          </KV>
        </div>
      </Section>

      <Section title="Actions">
        <ActionButtons build={(st) => (st.trucks[id] ? truckActions(st, st.trucks[id]) : [])} />
      </Section>
    </div>
  );
}

/** A truck selected as it left: how its trip ended, from its shipment, with the way to follow that shipment on. */
function TripDone({ id }: { id: string }) {
  const v = useSim((st) => tripSummary(st, id), deepEqual);
  if (!v) return <Gone what="This truck has left the site." />;
  return (
    <div className={s.view}>
      <PanelHead icon={IconTruck} tone={v.tone} eyebrow={v.inbound ? 'Inbound · left the site' : 'Outbound · left the site'} title={id} chip={v.outcome} chipTone={v.tone} />
      <Section title="Trip">
        <div className={s.kvs}>
          <KV label="Shipment">
            <EntityLink entity={{ kind: 'shipment', id: v.shipmentId }}>#{v.shipmentId}</EntityLink>
          </KV>
          <KV label="From">{v.from}</KV>
          <KV label="To">{v.to}</KV>
          <KV label={v.inbound ? 'Unloaded' : 'Loaded'} tone={v.moved < v.total ? 'warn' : undefined}>
            {v.moved} / {v.total} pallets
          </KV>
          {v.earned ? (
            <KV label="Earned" tone="good">
              {fmtMoney(v.earned, { sign: true })}
            </KV>
          ) : null}
          {v.charged ? (
            <KV label="Penalties and claims" tone="bad">
              {fmtMoney(-v.charged)}
            </KV>
          ) : null}
          {v.lost ? (
            <KV label="Time lost" wrap>
              {v.lost}
            </KV>
          ) : null}
        </div>
      </Section>
    </div>
  );
}

export function Gone({ what }: { what: string }) {
  return (
    <div className={s.view}>
      <Note>{what}</Note>
    </div>
  );
}
