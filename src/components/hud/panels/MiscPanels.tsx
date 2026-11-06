import { useSim, rowsEqual } from '../../../hooks/useSim';
import { useUiStore } from '../../../stores/uiStore';
import { dockName, getLayout } from '../../../game/layout/siteLayout';
import { product, STORAGE_LABEL } from '../../../data/products';
import { carrier } from '../../../data/carriers';
import { TRUCK_STATUS_LABEL, shipmentClock, shipmentStatusText, shipmentTone } from '../../../game/ui-model/describe';
import { clockString, fmtDuration, fmtMoney, fmtWeight, gameMinutes, plural } from '../../../utils/format';
import { KV, Section, Chip, IconButton } from '../../ui/primitives';
import { IconPackage, IconGrid2X2, IconSquareParking, IconBatteryCharging, IconDoorOpen, IconRoute, IconFocus, IconTriangleAlert } from '../../ui/icons';
import { focusAction, palletFixActions, palletPickActions, palletPickBlocked, perform, pointOf } from '../actions';
import { ActionButtons, BatteryMeter, EntityLink, Note, PanelHead, ProductSwatch, panelStyles as s } from './common';
import { Gone } from './TruckPanel';
import { siteDef } from '../../../game/config/sites';
import { crewed } from '../../../game/systems/staffSystem';
import { runCommand } from '../../../stores/gameStore';

// ---------------------------------------------------------------------------
// Pallet
// ---------------------------------------------------------------------------

export function PalletPanel({ id }: { id: string }) {
  const v = useSim((st) => {
    const p = st.pallets[id];
    if (!p) return null;
    const L = getLayout(st);
    const pr = product(p.sku);
    let where: string;
    let whereTone: 'good' | 'info' | 'accent' | 'warn' = 'info';
    let locRef: { kind: 'truck' | 'forklift' | 'slot' | 'dock'; id: string };
    if (p.loc.kind === 'slot') {
      const def = L.slots[p.loc.slotId];
      locRef = { kind: 'slot', id: p.loc.slotId };
      if (def?.kind === 'rack') {
        where = def.label;
        whereTone = 'good';
      } else if (def?.kind === 'sort') {
        where = def.label;
        whereTone = p.sorted ? 'info' : 'warn';
      } else {
        where = def ? `Staging lane · Dock ${def.dockId?.slice(1) ?? '?'}` : p.loc.slotId;
        whereTone = 'warn';
      }
    } else if (p.loc.kind === 'truck') {
      where = `On ${p.loc.truckId}`;
      locRef = { kind: 'truck', id: p.loc.truckId };
    } else if (p.loc.kind === 'conveyor') {
      where = `On the conveyor from ${st.docks[p.loc.dockId] ? dockName(st.docks[p.loc.dockId]!) : `Dock ${p.loc.dockId.slice(1)}`}`;
      whereTone = 'accent';
      locRef = { kind: 'dock', id: p.loc.dockId };
    } else if (p.loc.kind === 'forklift') {
      where = `On ${p.loc.forkliftId}`;
      whereTone = 'accent';
      locRef = { kind: 'forklift', id: p.loc.forkliftId };
    } else {
      const m = st.staff?.[p.loc.memberId];
      where = `Pushed by ${m?.name ?? 'a sorter'} to a holding row`;
      whereTone = 'accent';
      locRef = { kind: 'slot', id: m?.pushTo ?? L.sortSlotIds[0] ?? '' };
    }
    const sh = p.shipmentId ? st.shipments[p.shipmentId] : undefined;
    const task = p.taskId ? st.tasks[p.taskId] : undefined;
    // (a hub stores in holding rows, and its sorters push a scanned cage there; a damaged one goes to the repack bench first)
    let destination = L.hub ? 'A holding row' : 'Rack storage';
    if (sh?.type === 'outbound') destination = `Order #${sh.id} → ${sh.destination}`;
    else if (p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack') destination = L.hub ? 'In a holding row (available for orders)' : 'Stored (available for orders)';
    else if (task?.destSlot) destination = `Put away → ${L.slots[task.destSlot]?.label ?? 'rack'}`;
    else if (p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'sort') {
      destination = !p.sorted ? 'Waiting for a sorter to scan it' : L.hub ? (p.damaged ? 'Scanned: a sorter takes it to the repack bench next' : 'Scanned: a sorter pushes it to a holding row next') : 'Sorted and labelled: put-away next';
    }
    else if (p.loc.kind === 'conveyor') destination = p.loc.lane ? `Sorting area → ${L.slots[p.loc.lane]?.label ?? 'a sort lane'}` : 'Sorting area (a sort lane is found as it gets there)';
    return {
      id: p.id,
      sku: p.sku,
      name: pr.name,
      category: pr.category,
      storage: STORAGE_LABEL[pr.storage],
      units: p.units,
      recorded: p.recordedUnits,
      weight: p.units * pr.unitWeight,
      value: p.units * pr.unitValue,
      lot: p.lot,
      received: p.receivedAt >= 0 ? clockString(p.receivedAt) : `${fmtDuration(gameMinutes(-p.receivedAt))} before shift`,
      where,
      whereTone,
      locRef,
      shipmentId: sh?.id ?? null,
      destination,
      mover: task?.forkliftId ?? null,
      damaged: p.damaged,
    };
  });
  // repack or recount: still on offer once the decision card has gone; a greyed one says why in words, not only on hover
  const fixes = useSim((st) => (st.pallets[id] ? palletFixActions(st, st.pallets[id]).map((a) => (a.disabled ? (a.hint ?? '') : '')) : []), rowsEqual);
  const why = [...new Set(fixes.filter(Boolean))];
  // with no pick-up button to offer, say why instead of offering the other way ("Or …") on its own
  const noPick = useSim((st) => (st.pallets[id] ? palletPickBlocked(st, st.pallets[id]) : ''));
  if (!v) return <Gone what="This pallet has left the site." />;
  const ref = { kind: 'pallet' as const, id };
  return (
    <div className={s.view}>
      <PanelHead
        icon={IconPackage}
        tone="warn"
        eyebrow={`Pallet · ${v.storage}`}
        title={v.id}
        subtitle={`${v.name} · ${v.sku}`}
        chip={v.where}
        chipTone={v.whereTone}
        actions={<IconButton icon={IconFocus} label="Focus camera (F)" size="sm" onClick={(e) => perform(focusAction(ref), pointOf(e))} />}
      />
      {v.damaged ? <Note tone="bad">Damaged in handling. Shipping it risks a claim from the customer.</Note> : null}
      <div className={s.progressBlock} style={{ gridTemplateColumns: 'auto 1fr', alignItems: 'center', columnGap: 10 }}>
        <ProductSwatch sku={v.sku} size={34} />
        <span>
          <b style={{ fontSize: 15 }}>{v.units} units</b>
          <span className={s.tileSub} style={{ display: 'block' }}>
            {v.category} · {fmtWeight(v.weight)} · {fmtMoney(v.value)}
          </span>
        </span>
      </div>
      {fixes.length ? (
        <Section title="Put it right">
          <ActionButtons build={(st) => (st.pallets[id] ? palletFixActions(st, st.pallets[id]) : [])} columns={1} />
          {why.map((w) => (
            <p key={w} className={s.hint}>
              {w}
            </p>
          ))}
        </Section>
      ) : null}
      <Section title="Details">
        <div className={s.kvs}>
          <KV label="SKU">{v.sku}</KV>
          <KV label="Quantity" tone={v.recorded !== v.units ? 'warn' : undefined}>
            {v.recorded !== v.units ? `${v.units} counted · ${v.recorded} on record` : `${v.units} units`}
          </KV>
          <KV label="Location">{v.locRef ? <EntityLink entity={v.locRef}>{v.where}</EntityLink> : v.where}</KV>
          <KV label="Destination">{v.destination}</KV>
          {v.shipmentId ? (
            <KV label="Shipment">
              <EntityLink entity={{ kind: 'shipment', id: v.shipmentId }}>#{v.shipmentId}</EntityLink>
            </KV>
          ) : null}
          {v.mover ? (
            <KV label="Being moved by">
              <EntityLink entity={{ kind: 'forklift', id: v.mover }}>{v.mover}</EntityLink>
            </KV>
          ) : null}
          <KV label="Lot">{v.lot}</KV>
          <KV label="Received">{v.received}</KV>
          <KV label="Storage type">{v.storage}</KV>
        </div>
      </Section>
      <Section title="Move it">
        <ActionButtons build={(st) => (st.pallets[id] ? palletPickActions(st, st.pallets[id]) : [])} columns={1} />
        <p className={s.hint}>{noPick || 'Or select a forklift and right-click this pallet.'}</p>
      </Section>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Rack / staging slot
// ---------------------------------------------------------------------------

export function SlotPanel({ id }: { id: string }) {
  const v = useSim((st) => {
    const L = getLayout(st);
    const def = L.slots[id];
    const state = st.slots[id];
    if (!def || !state) return null;
    const p = state.palletId ? st.pallets[state.palletId] : undefined;
    const task = state.reservedBy ? st.tasks[state.reservedBy] : undefined;
    return {
      label: def.label,
      kind: def.kind,
      zone: def.zone,
      level: def.level,
      dock: def.dockId,
      palletId: p?.id ?? null,
      sku: p?.sku ?? null,
      units: p?.units ?? 0,
      reservedBy: task?.forkliftId ?? (task ? 'a queued job' : null),
    };
  });
  if (!v) return <Gone what="Unknown location." />;
  const zone = v.zone === 'general' ? 'General storage' : v.zone === 'cold' ? 'Cold room' : 'Hazard cage';
  return (
    <div className={s.view}>
      <PanelHead
        icon={IconGrid2X2}
        tone="neutral"
        eyebrow={v.kind === 'rack' ? `Rack position · ${zone}` : v.kind === 'sort' ? 'Sorting area' : `Staging lane · Dock ${v.dock?.slice(1)}`}
        title={v.label}
        subtitle={v.kind === 'rack' ? `Level ${v.level + 1}` : v.kind === 'sort' ? 'Deliveries wait here to be scanned and labelled by a sorter' : 'Floor position by the dock door'}
        chip={v.palletId ? 'Occupied' : v.reservedBy ? 'Reserved' : 'Empty'}
        chipTone={v.palletId ? 'info' : v.reservedBy ? 'warn' : 'good'}
      />
      <Section title="Contents">
        {v.palletId && v.sku ? (
          <div className={s.row} style={{ gridTemplateColumns: 'auto 1fr auto' }}>
            <ProductSwatch sku={v.sku} />
            <EntityLink entity={{ kind: 'pallet', id: v.palletId }}>{product(v.sku).name}</EntityLink>
            <span className={s.rowQty}>{v.units} units</span>
          </div>
        ) : (
          <span className={s.tileSub}>{v.reservedBy ? `Reserved: ${v.reservedBy} is bringing a pallet.` : 'Free for a pallet.'}</span>
        )}
      </Section>
      <p className={s.hint}>Select a forklift that is carrying a pallet, then right-click this position to store it here.</p>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Staging bay (yard)
// ---------------------------------------------------------------------------

export function StallPanel({ id }: { id: string }) {
  const v = useSim((st) => {
    const idx = Number(id);
    const tid = st.stalls[idx] ?? null;
    const t = tid ? st.trucks[tid] : undefined;
    return { n: idx + 1, truckId: tid, status: t ? TRUCK_STATUS_LABEL[t.status] : '', note: t?.note ?? '', used: st.stalls.filter(Boolean).length, total: st.stalls.length };
  });
  return (
    <div className={s.view}>
      <PanelHead icon={IconSquareParking} tone="neutral" eyebrow="Truck staging" title={`Staging bay ${v.n}`} subtitle={`${v.used}/${v.total} bays in use`} chip={v.truckId ? 'Occupied' : 'Free'} chipTone={v.truckId ? 'warn' : 'good'} />
      <Section title="Parked here">
        {v.truckId ? (
          <div className={s.kvs}>
            <KV label="Truck">
              <EntityLink entity={{ kind: 'truck', id: v.truckId }}>{v.truckId}</EntityLink>
            </KV>
            <KV label="Status">{v.status}</KV>
            {v.note ? <KV label="Note">{v.note}</KV> : null}
          </div>
        ) : (
          <span className={s.tileSub}>Nobody. Trucks wait here when every dock is busy.</span>
        )}
      </Section>
      <p className={s.hint}>Select a truck at the gate or a dock and right-click a staging bay to park it.</p>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Charger
// ---------------------------------------------------------------------------

export function ChargerPanel({ id }: { id: string }) {
  const v = useSim((st) => {
    const c = st.chargers[id];
    if (!c) return null;
    const f = c.forkliftId ? st.forklifts[c.forkliftId] : undefined;
    return { id, forkliftId: f?.id ?? null, battery: f ? Math.round(f.battery) : 0, sessions: c.sessionsToday, energy: Math.round(c.energyToday), fast: st.upgrades.fastCharger ?? 0 };
  });
  if (!v) return <Gone what="Unknown charger." />;
  return (
    <div className={s.view}>
      <PanelHead icon={IconBatteryCharging} tone="good" eyebrow="Charging bay" title={`Charger ${v.id}`} subtitle={v.fast ? `High-output charger · level ${v.fast}` : 'Standard charger'} chip={v.forkliftId ? 'Charging' : 'Free'} chipTone={v.forkliftId ? 'warn' : 'good'} />
      {v.forkliftId ? (
        <div className={s.progressBlock}>
          <div className={s.progressHead}>
            <EntityLink entity={{ kind: 'forklift', id: v.forkliftId }}>{v.forkliftId}</EntityLink>
          </div>
          <BatteryMeter value={v.battery} charging />
        </div>
      ) : null}
      <Section title="Today">
        <div className={s.kvs}>
          <KV label="Charging sessions">{v.sessions}</KV>
          <KV label="Energy delivered">{v.energy} kWh</KV>
        </div>
      </Section>
      <Section title="Actions">
        <ActionButtons
          columns={1}
          build={(st) => {
            const c = st.chargers[id];
            if (!c || c.forkliftId) return [];
            const low = Object.values(st.forklifts)
              .filter((f) => !f.chargerId && !f.carried && f.brokenUntil <= st.time && crewed(st, f))
              .sort((a, b) => a.battery - b.battery)[0];
            return low ? [{ id: 'charge', label: `Send ${low.id} to charge`, hint: `${Math.round(low.battery)}% battery`, icon: 'charge', run: () => runCommand('forkliftCharge', low.id, id) }] : [];
          }}
        />
      </Section>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Gate
// ---------------------------------------------------------------------------

export function GatePanel() {
  const v = useSim((st) => ({
    entry: st.gate.entryTruck,
    inToday: st.metrics.inboundTrucksToday,
    outToday: st.metrics.outboundTrucksToday,
  }));
  const road = useSim(
    (st) =>
      Object.values(st.trucks)
        .filter((t) => t.spawned && (t.status === 'approaching' || t.status === 'waitingAtGate'))
        .map((t) => ({ id: t.id, status: TRUCK_STATUS_LABEL[t.status], carrier: carrier(t.carrierId).name })),
    rowsEqual,
  );
  return (
    <div className={s.view}>
      <PanelHead icon={IconDoorOpen} tone="neutral" eyebrow="Site entrance" title="Main gate" subtitle="Check-in barrier and exit lane" chip={v.entry ? `${v.entry} checking in` : 'Clear'} chipTone={v.entry ? 'warn' : 'good'} />
      <Section title="At the gate" aside={`${road.length} truck${road.length === 1 ? '' : 's'}`}>
        {road.length === 0 ? (
          <span className={s.tileSub}>No trucks approaching.</span>
        ) : (
          <div className={s.list}>
            {road.map((t) => (
              <div key={t.id} className={s.row} style={{ gridTemplateColumns: '1fr auto' }}>
                <span>
                  <EntityLink entity={{ kind: 'truck', id: t.id }}>{t.id}</EntityLink> <span className={s.tileSub}>{t.carrier}</span>
                </span>
                <Chip tone="info">{t.status}</Chip>
              </div>
            ))}
          </div>
        )}
      </Section>
      <Section title="Today">
        <div className={s.kvs}>
          <KV label="Inbound trucks received">{v.inToday}</KV>
          <KV label="Outbound trucks dispatched">{v.outToday}</KV>
        </div>
      </Section>
      <p className={s.hint}>Select a truck and right-click the gate to send it off site.</p>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Shipment
// ---------------------------------------------------------------------------

export function ShipmentPanel({ id }: { id: string }) {
  const v = useSim((st) => {
    const sh = st.shipments[id];
    if (!sh) return null;
    // an outbound load at the site counts down to its leave-by time; the delivery deadline is the second line
    const clock = shipmentClock(st, sh);
    return {
      here: siteDef(st.siteId).short,
      id: sh.id,
      type: sh.type,
      customer: sh.customer,
      origin: sh.origin,
      destination: sh.destination,
      carrier: carrier(sh.carrierId).name,
      status: shipmentStatusText(sh, st),
      tone: shipmentTone(sh, st),
      priority: sh.priority,
      truckId: sh.truckId && st.trucks[sh.truckId] ? sh.truckId : null,
      dock: sh.dockId ?? sh.plannedDock,
      dockName: (() => {
        const id = sh.dockId ?? sh.plannedDock;
        const d = id ? st.docks[id] : undefined;
        return id ? (d ? dockName(d) : `Dock ${id.slice(1)}`) : null;
      })(),
      eta: clockString(sh.eta),
      clockLabel: clock.label,
      clockText: clock.text,
      due: clock.due,
      overdue: clock.late,
      done: sh.status === 'delivered' || sh.status === 'cancelled',
      total: sh.totalPallets,
      picked: sh.picked,
      loaded: sh.loaded,
      short: sh.short,
      revenue: sh.revenue,
      earned: sh.revenueEarned,
      penalty: sh.penaltyCharged,
      collection: sh.collection,
    };
  });
  const lines = useSim((st) => st.shipments[id]?.lines ?? [], rowsEqual);
  if (!v) return <Gone what="Unknown shipment." />;
  return (
    <div className={s.view}>
      <PanelHead
        icon={IconRoute}
        tone={v.type === 'inbound' ? 'info' : 'accent'}
        eyebrow={v.collection ? 'Collection of stock left behind' : `${v.type === 'inbound' ? 'Inbound' : 'Outbound'} shipment · ${v.priority}`}
        title={`#${v.id}`}
        subtitle={v.customer}
        chip={v.status}
        chipTone={v.tone}
        actions={<IconButton icon={IconRoute} label="Show in shipment tracking (Overview)" size="sm" onClick={() => useUiStore.getState().showTracking(v.id)} />}
      />
      {v.short > 0 && !v.done ? (
        <Note tone="warn">
          <IconTriangleAlert size={13} style={{ verticalAlign: '-2px' }} /> {v.short} pallet{v.short === 1 ? '' : 's'} could not be allocated: not enough stock.
        </Note>
      ) : null}
      <Section title="Route">
        <div className={s.kvs}>
          <KV label="From">{v.type === 'inbound' ? v.origin : v.here}</KV>
          <KV label="To">{v.type === 'inbound' ? v.here : v.destination}</KV>
          <KV label="Carrier">{v.carrier}</KV>
          <KV label="Truck">{v.truckId ? <EntityLink entity={{ kind: 'truck', id: v.truckId }}>{v.truckId}</EntityLink> : '—'}</KV>
          <KV label="Dock">{v.dockName ?? 'Not assigned'}</KV>
          <KV label="ETA">{v.eta}</KV>
          <KV label={v.clockLabel} tone={v.overdue ? 'bad' : undefined}>
            {v.clockText}
          </KV>
          {v.due ? <KV label="Due at customer">{v.due}</KV> : null}
        </div>
      </Section>
      <Section title="Products" aside={plural(v.total, 'pallet')}>
        <div className={s.lines}>
          {lines.map((l) => (
            <div key={l.sku} className={s.lineRow}>
              <ProductSwatch sku={l.sku} size={18} />
              <span>{product(l.sku).name}</span>
              <span className={s.rowQty}>
                {l.pallets} pallet{l.pallets === 1 ? '' : 's'}
              </span>
            </div>
          ))}
        </div>
        <div className={s.kvs}>
          {v.type === 'outbound' ? (
            <>
              <KV label="Picked">
                {Math.min(v.picked, v.total)} / {v.total}
              </KV>
              <KV label="Loaded">
                {v.loaded} / {v.total}
              </KV>
            </>
          ) : (
            <>
              <KV label="Unloaded">
                {v.picked} / {v.total}
              </KV>
              <KV label="Put away">
                {v.loaded} / {v.total}
              </KV>
            </>
          )}
        </div>
      </Section>
      <Section title="Contract">
        <div className={s.kvs}>
          <KV label="Value">{fmtMoney(v.revenue)}</KV>
          {v.earned ? <KV label="Earned" tone="good">{fmtMoney(v.earned, { sign: true })}</KV> : null}
          {v.penalty ? <KV label="Penalties" tone="bad">{fmtMoney(-v.penalty)}</KV> : null}
        </div>
      </Section>
    </div>
  );
}
