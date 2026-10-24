import { useSim, rowsEqual } from '../../../hooks/useSim';
import { runCommand } from '../../../stores/gameStore';
import { useUiStore } from '../../../stores/uiStore';
import { dockName, getLayout } from '../../../game/layout/siteLayout';
import { carrier } from '../../../data/carriers';
import { product } from '../../../data/products';
import { DOCK_STATUS_LABEL, TRUCK_STATUS_LABEL, dockActivity } from '../../../game/ui-model/describe';
import { clockString, fmtDuration, fmtMoney, gameMinutes } from '../../../utils/format';
import type { DockMode } from '../../../types/game';
import { KV, Progress, Section, Segmented, Chip, IconButton, cx } from '../../ui/primitives';
import { IconWarehouse, IconFocus } from '../../ui/icons';
import { dockActions, focusAction, perform, pointOf, selectAndFocus } from '../actions';
import { ActionButtons, EntityLink, Note, PanelHead, ProductSwatch, panelStyles as s } from './common';
import { Gone } from './TruckPanel';
import { siteDef } from '../../../game/config/sites';
import { DOCK_REPAIR } from '../../../game/config/balance';
import { dockRepairing } from '../../../game/simulation/helpers';
import { checkerAt } from '../../../game/systems/staffSystem';
import { crewPace, onConveyors } from '../../../game/systems/conveyorSystem';
import { effectiveFixtures } from '../../../game/config/sites';
import { CONVEYOR } from '../../../game/layout/conveyors';
import { dockWait } from '../../../game/ui-model/waiting';

/** A waiting reason flattened for the panel's selector (compared field by field). */
function waitFields(w: ReturnType<typeof dockWait>) {
  return { waitTitle: w?.title ?? '', waitDetail: w?.detail ?? '', waitAction: w?.action ?? '', waitTone: w?.tone ?? 'info', waitCause: w?.cause?.kind === 'forklift' ? w.cause.id : null };
}

/** Dock panel (a loading dock, or a hub's inbound door): occupancy, queue, staging lane and dock mode. */
export function DockPanel({ id }: { id: string }) {
  const v = useSim((st) => {
    const d = st.docks[id];
    if (!d) return null;
    const a = dockActivity(st, id);
    const t = a.truck;
    const sh = t ? st.shipments[t.shipmentId] : undefined;
    return {
      id: d.id,
      number: d.number,
      side: d.side ?? null,
      name: dockName(d),
      status: d.status,
      label: a.label,
      tone: a.tone,
      progress: a.progress === null ? null : Math.round(a.progress * 100) / 100,
      truckId: t?.id ?? null,
      truckStatus: t ? TRUCK_STATUS_LABEL[t.status] : '',
      carrier: t ? carrier(t.carrierId).name : '',
      direction: t?.direction ?? null,
      cargo: t && sh ? (t.direction === 'inbound' ? `${sh.totalPallets - t.cargo.length}/${sh.totalPallets}` : `${t.cargo.length}/${sh.totalPallets}`) : '',
      mode: d.mode,
      trucksToday: d.trucksToday,
      offlineUntil: d.status === 'offline' ? clockString(d.offlineUntil) : '',
      repairing: dockRepairing(st, d),
      queueLen: d.queue.length,
      siteCode: siteDef(st.siteId).code,
      conveyor: d.conveyor ?? null,
      sortingArea: !!effectiveFixtures(st).sortingArea,
      /** Cages and pallets from this door on the line now. */
      onBelt: d.conveyor ? onConveyors(st).filter((p) => p.loc.kind === 'conveyor' && p.loc.dockId === d.id).length : 0,
      /** Seconds the crew takes per cage or pallet: a dock checker there, or the driver alone. */
      crew: d.conveyor ? (checkerAt(st, d.id) ? 'checker' : 'driver') : null,
      perItem: d.conveyor ? Math.round((CONVEYOR.unloadSeconds / crewPace(st, d.id)) * 10) : 0,
      ...waitFields(dockWait(st, d.id)),
    };
  });
  const queue = useSim(
    (st) =>
      (st.docks[id]?.queue ?? []).map((tid) => {
        const t = st.trucks[tid];
        return { id: tid, status: t ? TRUCK_STATUS_LABEL[t.status] : '', dir: t?.direction ?? '' };
      }),
    rowsEqual,
  );
  const lane = useSim(
    (st) => {
      const L = getLayout(st);
      const def = L.docks.find((x) => x.id === id);
      if (!def) return [];
      return def.stageSlots.map((sid) => {
        const pid = st.slots[sid]?.palletId ?? null;
        const p = pid ? st.pallets[pid] : undefined;
        return { sid, pid, sku: p?.sku ?? null, ship: p?.shipmentId ?? null, reserved: !!st.slots[sid]?.reservedBy };
      });
    },
    rowsEqual,
  );
  if (!v) return <Gone what="Unknown dock." />;
  const used = lane.filter((x) => x.pid).length;
  const ref = { kind: 'dock' as const, id };
  return (
    <div className={s.view}>
      <PanelHead
        icon={IconWarehouse}
        tone={v.status === 'offline' ? 'bad' : 'info'}
        eyebrow={`${v.side === 'north' ? 'Inbound door' : 'Loading dock'} · ${v.siteCode}`}
        title={v.name}
        subtitle={`${DOCK_STATUS_LABEL[v.status]} · ${v.trucksToday} truck${v.trucksToday === 1 ? '' : 's'} today`}
        chip={v.label}
        chipTone={v.tone}
        actions={<IconButton icon={IconFocus} label="Focus camera (F)" size="sm" onClick={(e) => perform(focusAction(ref), pointOf(e))} />}
      />

      {v.offlineUntil ? (
        <Note tone="bad">
          {v.repairing
            ? `Door fault: the dock is back at ${v.offlineUntil}. Trucks can’t use it until then.`
            : `Door fault: the dock is offline until ${v.offlineUntil}, or about ${fmtDuration(gameMinutes(DOCK_REPAIR.seconds))} after you pay ${fmtMoney(DOCK_REPAIR.cost)} for a repair crew. Trucks can’t use it until then.`}
        </Note>
      ) : null}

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

      {v.truckId ? (
        <div className={s.progressBlock}>
          <div className={s.progressHead}>
            <span>
              <EntityLink entity={{ kind: 'truck', id: v.truckId }}>{v.truckId}</EntityLink> · {v.carrier}
            </span>
            <b>{v.cargo ? `${v.cargo} pallets` : v.truckStatus}</b>
          </div>
          {v.progress !== null ? <Progress value={v.progress} tone="good" label="Dock progress" /> : <span className={s.tileSub}>{v.truckStatus}</span>}
        </div>
      ) : null}

      {v.conveyor ? (
        <Section title="Inbound conveyor" aside={v.conveyor === 'fitting' ? 'being fitted' : `${v.onBelt} on the line`}>
          {v.conveyor === 'fitting' ? (
            <p className={s.hint}>
              The fitters start once the door is clear: the truck at it gone, nothing left in its staging lane. No new trucks or orders are sent here meanwhile.
            </p>
          ) : (
            <p className={s.hint}>
              Deliveries only. The dock crew lifts each cage or pallet off the truck onto the conveyor, which carries it{' '}
              {v.side === 'north' ? 'up behind the north wall and down into the sort hall' : 'up over the aisle to the sorting area'}: no forklift works this door.{' '}
              {v.crew === 'checker' ? `The dock checker here unloads one every ${v.perItem} game seconds.` : `With no dock checker here the driver unloads alone, one every ${v.perItem} game seconds: a checker on the shift is about twice as quick.`}
            </p>
          )}
        </Section>
      ) : v.side === 'south' ? (
        <Section title="Use this dock for">
          <p className={s.hint}>Orders only: a parcel hub's doors on the yard load the vans and lorries, and its deliveries come in at the inbound doors in the north wall.</p>
        </Section>
      ) : (
        <Section title="Use this dock for">
          <Segmented<DockMode>
            label="Dock mode"
            size="sm"
            value={v.mode}
            onChange={(m) => runCommand('setDockMode', id, m)}
            options={[
              { value: 'any', label: 'Both', title: 'Inbound and outbound trucks' },
              { value: 'inbound', label: 'Inbound', title: 'Only receiving' },
              { value: 'outbound', label: 'Outbound', title: 'Only shipping' },
            ]}
          />
          <p className={s.hint}>
            The yard autopilot respects this. Your own assignments can still use any dock.
            {v.sortingArea ? ' A conveyor (Actions below) carries this door’s deliveries straight to the sorting area.' : ''}
          </p>
        </Section>
      )}

      <Section title="Queue" aside={queue.length ? `${queue.length} waiting` : 'empty'}>
        {queue.length === 0 ? (
          <span className={s.tileSub}>No trucks queued for this dock.</span>
        ) : (
          <div className={s.list}>
            {queue.map((q, i) => (
              <div key={q.id} className={s.row} style={{ gridTemplateColumns: 'auto 1fr auto' }}>
                <span className={s.mono}>{i + 1}.</span>
                <EntityLink entity={{ kind: 'truck', id: q.id }}>{q.id}</EntityLink>
                <Chip tone="warn">{q.status}</Chip>
              </div>
            ))}
          </div>
        )}
        <button type="button" className={s.link} title="Booked arrivals you can move to quieter quarter-hours (B)" onClick={() => useUiStore.getState().openTab('schedule')}>
          Dock schedule: what is coming
        </button>
      </Section>

      {v.conveyor ? null : (
        <Section title="Staging lane" aside={`${used}/${lane.length} pallets`}>
          <div className={s.laneGrid}>
            {lane.map((x, i) =>
              x.pid && x.sku ? (
                <button
                  key={x.sid}
                  type="button"
                  className={cx(s.laneCell, s.laneFull)}
                  title={`${product(x.sku).name}${x.ship ? ` · ${x.ship}` : ''}`}
                  onClick={() => selectAndFocus({ kind: 'pallet', id: x.pid! })}
                >
                  <ProductSwatch sku={x.sku} size={20} />
                </button>
              ) : (
                <span key={x.sid} className={cx(s.laneCell, x.reserved && s.laneReserved)} title={x.reserved ? 'Reserved for an incoming pallet' : `Position ${i + 1}: empty`}>
                  {i + 1}
                </span>
              ),
            )}
          </div>
          {used ? (
            <div className={s.lines}>
              {Object.entries(
                lane.reduce<Record<string, number>>((acc, x) => {
                  if (x.sku) acc[x.sku] = (acc[x.sku] ?? 0) + 1;
                  return acc;
                }, {}),
              ).map(([sku, n]) => (
                <div key={sku} className={s.lineRow}>
                  <ProductSwatch sku={sku} size={16} />
                  <span>{product(sku).name}</span>
                  <span className={s.rowQty}>
                    {n} pallet{n === 1 ? '' : 's'}
                  </span>
                </div>
              ))}
            </div>
          ) : (
            <span className={s.tileSub}>Nothing staged. Outbound orders are picked to this lane before their truck docks.</span>
          )}
        </Section>
      )}

      <Section title="Actions">
        <ActionButtons build={(st) => (st.docks[id] ? dockActions(st, st.docks[id]) : [])} columns={1} />
      </Section>

      <Section title="Stats">
        <div className={s.kvs}>
          <KV label="Trucks today">{v.trucksToday}</KV>
          <KV label="Mode">{v.conveyor === 'fitted' ? 'Inbound · conveyor' : v.mode === 'any' ? 'Inbound & outbound' : `${v.mode} only`}</KV>
          {v.side ? <KV label="Wall">{v.side === 'north' ? 'North (the inbound yard)' : 'South (the yard)'}</KV> : null}
        </div>
      </Section>
    </div>
  );
}
