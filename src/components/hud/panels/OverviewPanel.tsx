import { useSim, rowsEqual } from '../../../hooks/useSim';
import { useUiStore } from '../../../stores/uiStore';
import { runCommand } from '../../../stores/gameStore';
import { warehouseSummary, inventoryRows, forkliftRows, bottlenecks, bottleneckTab } from '../../../game/ui-model/views';
import { levelDef } from '../../../game/config/levels';
import { siteDef } from '../../../game/config/sites';
import { ECONOMY } from '../../../game/config/balance';
import { fmtInt } from '../../../utils/format';
import { AnimatedNumber, Chip, IconTile, Progress, Section, cx } from '../../ui/primitives';
import { IconWarehouse, IconCircleAlert, IconTriangleAlert, IconInfo, IconForklift } from '../../ui/icons';
import { BatteryMeter, ProductSwatch, panelStyles as s } from './common';
import { selectAndFocus } from '../actions';
import { StorageSection } from './StorageSection';

/** Warehouse summary shown when nothing is selected (and for the warehouse itself). */
export function OverviewPanel() {
  const w = useSim(warehouseSummary);
  const level = useSim((st) => st.progress.level);
  const site = siteDef(useSim((st) => st.siteId));
  const lvl = levelDef(level);
  return (
    <div className={s.view}>
      <header className={s.head} style={{ gridTemplateColumns: 'auto 1fr' }}>
        <IconTile icon={IconWarehouse} tone="info" size="lg" />
        <div className={s.headText}>
          <span className={s.eyebrow}>Distribution center · {site.code}</span>
          <h2 className={s.title}>{site.name}</h2>
          <span className={s.subtitle}>
            {site.address} · Network level {level} {lvl.name}
          </span>
        </div>
      </header>
      <div className={s.statusRow}>
        <Chip tone={w.statusTone}>{w.status}</Chip>
        <span>
          <b>{w.docked}</b> docked <span className={s.dotSep}>·</span> <b>{w.arriving}</b> arriving <span className={s.dotSep}>·</span> <b>{w.staged}</b> staged
        </span>
      </div>
      <div className={s.tiles}>
        <div className={s.tile} title="Units in rack storage, and how full the racks are.">
          <span className={s.tileLabel}>Stock on hand</span>
          <span className={s.tileValue}>
            <AnimatedNumber value={w.stockUnits} format={fmtInt} />
            <small>units</small>
          </span>
          <Progress value={w.utilization} tone={w.utilization > 0.9 ? 'warn' : 'info'} size="sm" label="Rack utilization" />
          <span className={s.tileSub}>
            {w.used}/{w.capacity} positions · {Math.round(w.utilization * 100)}%
            {/* the cold room is a site's defining fixture; every site has a small hazard cage, worth a mention once it holds something */}
            {w.coldCapacity ? ` · cold ${w.coldUsed}/${w.coldCapacity}` : ''}
            {w.hazardUsed ? ` · hazard ${w.hazardUsed}/${w.hazardCapacity}` : ''}
          </span>
        </div>
        <div className={s.tile} title="Docks with a truck docked or on its way.">
          <span className={s.tileLabel}>Truck bays</span>
          <span className={s.tileValue}>
            {w.docksBusy} / {w.docksTotal}
            <small>busy</small>
          </span>
          <Progress value={w.docksTotal ? w.docksBusy / w.docksTotal : 0} tone="good" size="sm" label="Dock occupancy" />
          <span className={s.tileSub}>{w.docksOffline ? `${w.docksOffline} offline` : `${w.stallsUsed}/${w.stallsTotal} staging bays used`}</span>
        </div>
        <div className={s.tile}>
          <span className={s.tileLabel}>Outbound today</span>
          <span className={s.tileValue}>
            <AnimatedNumber value={w.outboundToday} format={fmtInt} flash={false} />
            <small>trucks</small>
          </span>
          <span className={s.tileSub}>{w.inboundToday} inbound received</span>
        </div>
        <div className={s.tile}>
          <span className={s.tileLabel}>Put-aways today</span>
          <span className={s.tileValue}>
            <AnimatedNumber value={w.putawayToday} format={fmtInt} flash={false} />
            <small>pallets</small>
          </span>
          <span className={s.tileSub}>stored in racks</span>
        </div>
      </div>
      <Attention />
      <Inventory />
      <StorageSection />
      <Fleet />
    </div>
  );
}

const ALERT_ICON = { bad: IconCircleAlert, warn: IconTriangleAlert } as const;

const FIX_TITLE = { staff: 'Open the Staff tab', contracts: 'Open the Contracts tab', upgrades: 'Open upgrades' } as const;

function Attention() {
  const items = useSim(bottlenecks, rowsEqual);
  if (!items.length) return null;
  return (
    <Section title="Needs attention" aside={`${items.length} issue${items.length === 1 ? '' : 's'}`}>
      {items.map((b) => {
        const Icon = b.tone === 'bad' || b.tone === 'warn' ? ALERT_ICON[b.tone] : IconInfo;
        return (
          <div key={b.id} className={cx(s.alert, s[`alert-${b.tone}`])}>
            <button
              type="button"
              className={s.alertMain}
              onClick={() => {
                const fix = bottleneckTab(b);
                if (b.entity) selectAndFocus(b.entity);
                else if (fix) useUiStore.getState().openTab(fix);
              }}
            >
              <Icon size={16} />
              <span className={s.alertText}>
                <strong>{b.title}</strong>
                <span>{b.detail}</span>
              </span>
            </button>
            {bottleneckTab(b) ? (
              <button type="button" className={s.alertFix} title={FIX_TITLE[bottleneckTab(b)!]} onClick={() => useUiStore.getState().openTab(bottleneckTab(b)!)}>
                {b.contracts ? 'Open' : 'Fix'}
              </button>
            ) : null}
          </div>
        );
      })}
    </Section>
  );
}

function Inventory() {
  const rows = useSim(inventoryRows, rowsEqual);
  return (
    <Section title="Inventory" aside="units">
      <div className={s.list}>
        {rows.map((r) => (
          <div
            key={r.sku}
            className={s.row}
            title={`${r.sku} · ${r.pallets} pallets in racks${r.incoming ? ` · ${r.incoming} incoming` : ''}${r.reserved ? ` · ${r.reserved} pallets reserved for orders` : ''}${
              r.note ? ' · no client here orders it any more, so the client who left it takes it away' : ''
            }`}
          >
            <ProductSwatch sku={r.sku} />
            <span className={s.rowName}>
              {r.name}
              {r.incoming ? <span className={s.rowSub}>+{fmtInt(r.incoming)} arriving</span> : null}
              {r.note ? <span className={s.rowSub}>{r.note}</span> : null}
            </span>
            <span className={s.rowQty}>
              <AnimatedNumber value={r.qty} format={fmtInt} />
            </span>
            {!r.active || (r.tone !== 'bad' && r.tone !== 'warn') ? (
              // in stock, already on its way, or nobody's product any more: nothing to book
              <Chip tone={r.tone}>{r.status}</Chip>
            ) : (
              <button
                type="button"
                className={s.link}
                title={`Book an expedited delivery ($${ECONOMY.reorderFee} fee)`}
                onClick={() => {
                  const res = runCommand('reorderSku', r.sku);
                  useUiStore.getState().pushToast({ severity: res.ok ? 'info' : 'warning', title: res.message });
                }}
              >
                <Chip tone={r.tone}>{r.status} · reorder</Chip>
              </button>
            )}
          </div>
        ))}
      </div>
    </Section>
  );
}

function Fleet() {
  const rows = useSim(forkliftRows, rowsEqual);
  const working = rows.filter((r) => r.status !== 'Idle' && r.status !== 'Charging' && r.status !== 'Broken down').length;
  return (
    <Section title="Forklift fleet" aside={`${working}/${rows.length} working`}>
      <div className={s.list}>
        {rows.map((f) => (
          <button key={f.id} type="button" className={s.row} style={{ gridTemplateColumns: 'auto 1fr auto' }} onClick={() => selectAndFocus({ kind: 'forklift', id: f.id })}>
            <span className={s.mono} style={{ display: 'inline-flex', alignItems: 'center', gap: 5 }}>
              <IconForklift size={14} /> {f.id}
            </span>
            <span className={s.rowName} style={{ fontWeight: 500 }}>
              {f.activity}
            </span>
            <BatteryMeter value={f.battery} charging={f.status === 'Charging'} />
          </button>
        ))}
      </div>
    </Section>
  );
}
