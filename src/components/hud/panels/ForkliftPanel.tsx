import { useSim } from '../../../hooks/useSim';
import { getLayout } from '../../../game/layout/siteLayout';
import { product } from '../../../data/products';
import { FORKLIFT_STATUS_TONE, forkliftActivity, forkliftStatusLabel } from '../../../game/ui-model/describe';
import { serviceLine } from '../../../game/systems/maintenance';
import { servicePriority } from '../../../game/ui-model/serviceAdvice';
import { SERVICE } from '../../../game/config/maintenance';
import { fmtSpeedKmh } from '../../../utils/format';
import { KV, Progress, Section, IconButton } from '../../ui/primitives';
import { IconForklift, IconFocus, IconLocateFixed } from '../../ui/icons';
import { focusAction, followAction, forkliftActions, perform, pointOf } from '../actions';
import { ActionButtons, EntityLink, Note, PanelHead, ProductSwatch, panelStyles as s } from './common';
import { Gone } from './TruckPanel';
import { crewed, driverOf, traitOf } from '../../../game/systems/staffSystem';
import { skillLabel, skillLevel } from '../../../game/config/staff';
import { forkliftWait } from '../../../game/ui-model/waiting';

const TASK_LABEL = { unload: 'Unload truck', putaway: 'Put away', pick: 'Pick order', load: 'Load truck', move: 'Move pallet', recount: 'Cycle count' } as const;

/** Forklift detail panel: assignment, battery, cargo and manual orders. */
export function ForkliftPanel({ id }: { id: string }) {
  const v = useSim((st) => {
    const f = st.forklifts[id];
    if (!f) return null;
    const L = getLayout(st);
    const task = f.taskId ? st.tasks[f.taskId] : undefined;
    const carried = f.carried ? st.pallets[f.carried] : undefined;
    const taskPallet = task?.palletId ? st.pallets[task.palletId] : undefined;
    const where = (ep: NonNullable<typeof task>['from'] | undefined): string => {
      if (!ep) return '';
      if (ep.kind === 'truck') return ep.truckId;
      if (ep.kind === 'slot') return L.slots[ep.slotId]?.label ?? ep.slotId;
      if (ep.kind === 'storage') return 'storage';
      return `order ${ep.shipmentId}`;
    };
    const charging = !!f.chargerId && f.steps.some((x) => x.op === 'charge');
    const driver = crewed(st, f) ? driverOf(st, f) : null;
    const wait = forkliftWait(st, f);
    return {
      id: f.id,
      operator: f.operator,
      model: f.model,
      status: f.status,
      statusLabel: forkliftStatusLabel(st, f),
      service: serviceLine(st, f),
      priority: servicePriority(st, f),
      activity: forkliftActivity(st, f, L),
      battery: Math.round(f.battery),
      charging,
      chargerId: f.chargerId,
      efficiency: Math.round(f.efficiency * 100),
      moves: f.movesToday,
      distance: Math.round(f.distanceToday),
      homeZone: f.homeZone,
      speed: Math.round(Math.abs(f.speed) * 10) / 10,
      manual: f.manual,
      taskType: task ? TASK_LABEL[task.type] : '',
      taskFrom: where(task?.from),
      taskTo: task?.destSlot ? L.slots[task.destSlot]?.label ?? '' : where(task?.to),
      truckId: task?.truckId ?? null,
      shipmentId: task?.shipmentId ?? null,
      carriedId: carried?.id ?? null,
      carriedSku: carried?.sku ?? taskPallet?.sku ?? null,
      carriedUnits: carried?.units ?? taskPallet?.units ?? 0,
      palletId: carried?.id ?? taskPallet?.id ?? null,
      holding: f.steps[f.stepIndex]?.op === 'hold',
      waitingFor: f.waitingFor,
      waitTitle: wait?.title ?? '',
      waitDetail: wait?.detail ?? '',
      waitAction: wait?.action ?? '',
      waitTone: wait?.tone ?? 'info',
      waitCause: wait?.cause?.kind === 'forklift' ? wait.cause.id : null,
      driverId: driver ? f.driverId : null,
      driverShift: driver?.shift ?? null,
      driverSkill: driver ? `${skillLabel(skillLevel(driver.xp))} · ${traitOf(driver).label}` : '',
    };
  });
  if (!v) return <Gone what="This forklift is no longer in the fleet." />;
  const ref = { kind: 'forklift' as const, id };
  return (
    <div className={s.view}>
      <PanelHead
        icon={IconForklift}
        tone="warn"
        eyebrow={`Forklift · ${v.homeZone}`}
        title={v.id}
        subtitle={`${v.operator} · ${v.model}`}
        chip={v.statusLabel}
        chipTone={FORKLIFT_STATUS_TONE[v.status]}
        actions={
          <>
            <IconButton icon={IconFocus} label="Focus camera (F)" size="sm" onClick={(e) => perform(focusAction(ref), pointOf(e))} />
            <IconButton icon={IconLocateFixed} label="Follow with camera" size="sm" onClick={(e) => perform(followAction(ref), pointOf(e))} />
          </>
        }
      />
      <p className={s.hint} style={{ marginTop: 6 }}>
        {v.activity}
      </p>

      <div className={s.progressBlock}>
        <div className={s.progressHead}>
          <span>{v.charging ? `Charging at ${v.chargerId}` : 'Battery'}</span>
          <b>{v.battery}%</b>
        </div>
        <Progress value={v.battery / 100} tone={v.battery < 20 ? 'bad' : v.battery < 40 ? 'warn' : 'good'} label="Battery" />
      </div>

      {v.waitTitle ? (
        <Note tone={v.waitTone === 'bad' ? 'bad' : v.waitTone === 'warn' ? 'warn' : undefined}>
          <b>{v.waitTitle}.</b> {v.waitDetail}
          {v.waitCause ? (
            <>
              {' '}
              <EntityLink entity={{ kind: 'forklift', id: v.waitCause }}>{`Show ${v.waitCause}`}</EntityLink>
            </>
          ) : null}
          {v.waitAction ? (
            <>
              <br />
              <span>What you can do: {v.waitAction}</span>
            </>
          ) : null}
        </Note>
      ) : null}
      {v.holding ? <Note>Holding a pallet for your orders: right-click an empty rack slot to store it, or a dock to deliver it.</Note> : null}

      {v.taskType ? (
        <Section title="Current job" aside={v.taskType}>
          <div className={s.kvs}>
            {v.palletId && v.carriedSku ? (
              <KV label="Pallet">
                <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                  <ProductSwatch sku={v.carriedSku} size={16} />
                  <EntityLink entity={{ kind: 'pallet', id: v.palletId }}>{v.palletId}</EntityLink>
                </span>
              </KV>
            ) : null}
            {v.carriedSku ? <KV label="Product">{`${product(v.carriedSku).name} · ${v.carriedUnits} units`}</KV> : null}
            {v.taskFrom ? <KV label="From">{v.taskFrom}</KV> : null}
            {v.taskTo ? <KV label="To">{v.taskTo}</KV> : null}
            {v.truckId ? (
              <KV label="Truck">
                <EntityLink entity={{ kind: 'truck', id: v.truckId }}>{v.truckId}</EntityLink>
              </KV>
            ) : null}
            {v.waitingFor ? <KV label="Waiting for" tone="warn">{v.waitingFor.replace(':', ' ')}</KV> : null}
          </div>
        </Section>
      ) : null}

      <Section title="Details">
        <div className={s.kvs}>
          <KV label="Cargo">{v.carriedId ? `1 / 1 pallet (${v.carriedId})` : '0 / 1 pallet'}</KV>
          <KV label="Efficiency">{v.efficiency}%</KV>
          <KV label="Moves today">{v.moves}</KV>
          <KV label="Distance today">{v.distance} m</KV>
          <KV label="Speed">{fmtSpeedKmh(v.speed)}</KV>
          <KV label="Operator">
            {v.driverId ? (
              <EntityLink entity={{ kind: 'staff', id: v.driverId }}>{`${v.operator} · ${v.driverShift} shift`}</EntityLink>
            ) : (
              'Nobody aboard'
            )}
          </KV>
          {v.driverSkill ? <KV label="Operator skill">{v.driverSkill}</KV> : null}
          <KV label="Control">{v.manual ? 'Your orders' : 'Automatic dispatch'}</KV>
        </div>
      </Section>

      <Section title="Orders">
        <ActionButtons build={(st) => (st.forklifts[id] ? forkliftActions(st, st.forklifts[id]) : [])} />
        <p className={s.hint}>
          Right-click a pallet to pick it up, a rack slot to store it, a dock to deliver it, or the floor to drive there.
        </p>
      </Section>

      <Section title="Service">
        <Note tone={v.priority.tone === 'warn' ? 'warn' : undefined}>
          <b>Advice:</b> {v.priority.text}
        </Note>
        <p className={s.hint}>
          {v.service} A service takes it off the floor for {SERVICE.minutes} minutes; for two days after, about half of the faults that would stop it are caught first.
          Tonight's rate is lower, and it starts once the forklift is free. Faults fall on forklifts at random, whoever works hardest, so the advice weighs when a forklift down would hurt rather than which one.
          The Fleet list (Overview, Forklifts) has the advice for the whole fleet.
        </p>
      </Section>
    </div>
  );
}

