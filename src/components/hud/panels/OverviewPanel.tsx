import { useSim, rowsEqual, deepEqual } from '../../../hooks/useSim';
import { useUiStore } from '../../../stores/uiStore';
import { warehouseSummary, kpis, bottlenecks, bottleneckTab } from '../../../game/ui-model/views';
import { levelDef } from '../../../game/config/levels';
import { siteDef } from '../../../game/config/sites';
import { sizeDef, sizeNames, siteSize, siteTrucks } from '../../../game/config/warehouse';
import { fmtInt, fmtSigned } from '../../../utils/format';
import { AnimatedNumber, Chip, IconTile, Progress, Section, cx } from '../../ui/primitives';
import { IconWarehouse, IconCircleAlert, IconTriangleAlert, IconInfo } from '../../ui/icons';
import { panelStyles as s } from './common';
import { selectAndFocus } from '../actions';
import { DailyTargetSection } from './DailyTargetSection';
import { PeakSection } from './PeakSection';
import { FleetSection } from './FleetSection';
import { TrackingSection } from './TrackingSection';
import { GoalsSection } from '../Goals';

/**
 * The Overview page, the dashboard (and the warehouse's own details): the site and its headline numbers, what
 * needs attention, today's target, the docks, forklifts and trucks, shipment tracking and the next goals.
 */
export function OverviewPanel() {
  const w = useSim(warehouseSummary);
  const k = useSim(kpis);
  const level = useSim((st) => st.progress.level);
  const site = siteDef(useSim((st) => st.siteId));
  const lvl = levelDef(level);
  const building = useSim((st) => ({ size: sizeDef(siteSize(st)).name, trucks: sizeNames(siteTrucks(st)), legacy: !st.building }), deepEqual);
  const ui = useUiStore.getState;
  const onTimeDelta = Math.abs(k.onTimeDelta) >= 0.05 ? k.onTimeDelta : 0;
  return (
    <div className={s.view}>
      <header className={s.head} style={{ gridTemplateColumns: 'auto 1fr' }}>
        <IconTile icon={IconWarehouse} tone="info" size="lg" />
        <div className={s.headText}>
          <span className={s.eyebrow}>
            {building.legacy ? 'Distribution center' : building.size} · {site.code}
          </span>
          <h2 className={s.title}>{site.name}</h2>
          <span className={s.subtitle}>
            {site.address} · Network level {level} {lvl.name}
          </span>
          {building.legacy ? null : <span className={s.subtitle}>Takes {building.trucks}</span>}
        </div>
      </header>
      <div className={s.statusRow}>
        <Chip tone={w.statusTone}>{w.status}</Chip>
        <span>
          <b>{w.docked}</b> docked <span className={s.dotSep}>·</span> <b>{w.arriving}</b> arriving <span className={s.dotSep}>·</span> <b>{w.staged}</b> staged
          {k.trucksWaiting ? (
            <>
              {' '}
              <span className={s.dotSep}>·</span>{' '}
              <b className={k.trucksWaiting >= 3 ? s.warnText : undefined} title="Trucks at the gate or in staging without a dock">
                {k.trucksWaiting} waiting
              </b>
            </>
          ) : null}
        </span>
      </div>
      <div className={s.tiles}>
        <button type="button" className={s.tile} title="Units in rack storage, and how full the racks are. Opens the Stock tab." onClick={() => useUiStore.getState().openTab('stock')}>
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
        </button>
        <div className={s.tile} title="Docks with a truck docked or on its way.">
          <span className={s.tileLabel}>Truck bays</span>
          <span className={s.tileValue}>
            {w.docksBusy} / {w.docksTotal}
            <small>busy</small>
          </span>
          <Progress value={w.docksTotal ? w.docksBusy / w.docksTotal : 0} tone="good" size="sm" label="Dock occupancy" />
          <span className={s.tileSub}>{w.docksOffline ? `${w.docksOffline} offline` : `${w.stallsUsed}/${w.stallsTotal} staging bays used`}</span>
        </div>
        <button
          type="button"
          className={cx(s.tile, k.onTime < 85 ? s.tileBad : k.onTime < 92 ? s.tileWarn : undefined)}
          title="Share of recent shipments completed before their deadline. Opens the Performance tab."
          onClick={() => ui().openTab('performance')}
        >
          <span className={s.tileLabel}>On-time delivery</span>
          <span className={s.tileValue}>
            <AnimatedNumber value={k.onTime} format={(n) => `${n.toFixed(1)}%`} />
            {onTimeDelta ? <small className={onTimeDelta > 0 ? s.deltaUp : s.deltaDown}>{fmtSigned(onTimeDelta, 1)}%</small> : null}
          </span>
          <span className={s.tileSub}>last 56 shipments</span>
        </button>
        <button type="button" className={cx(s.tile, k.late ? s.tileBad : undefined)} title="Orders and deliveries not yet completed. Shows the trucks below." onClick={() => ui().setFleetTab('trucks')}>
          <span className={s.tileLabel}>Active shipments</span>
          <span className={s.tileValue}>
            <AnimatedNumber value={k.activeShipments} format={fmtInt} flash={false} />
            <small>{k.late ? <span className={s.badText}>{k.late} late</span> : null}</small>
          </span>
          <span className={s.tileSub}>
            {k.inboundShipments} in · {k.outboundShipments} out
          </span>
        </button>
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
      <PeakSection />
      <DailyTargetSection />
      <FleetSection />
      <TrackingSection />
      <GoalsSection />
    </div>
  );
}

const ALERT_ICON = { bad: IconCircleAlert, warn: IconTriangleAlert } as const;

const FIX_TITLE = { staff: 'Open the Staff tab', contracts: 'Open the Contracts tab', upgrades: 'Open upgrades', schedule: 'Open the Dock schedule (B)' } as const;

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
