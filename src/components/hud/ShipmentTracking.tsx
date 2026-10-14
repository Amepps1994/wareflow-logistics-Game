import { useEffect } from 'react';
import { useSim, rowsEqual, deepEqual } from '../../hooks/useSim';
import { useUiStore } from '../../stores/uiStore';
import { nextTracked, trackingView, shipmentList, type TimelineStep } from '../../game/ui-model/views';
import { Chip, IconButton, cx } from '../ui/primitives';
import {
  IconRoute,
  IconClipboardCheck,
  IconPackageCheck,
  IconPackage,
  IconTruck,
  IconCircleCheck,
  IconChevronDown,
  IconChevronLeft,
  IconChevronRight,
  IconArrowDownToLine,
  type IconComponent,
} from '../ui/icons';
import { selectAndFocus } from './actions';
import s from './ShipmentTracking.module.css';

const STEP_ICON: Record<string, IconComponent> = {
  confirmed: IconClipboardCheck,
  picked: IconPackageCheck,
  loaded: IconPackage,
  transit: IconTruck,
  delivered: IconCircleCheck,
};

/** Bottom-left shipment timeline: Order confirmed → Picked → Loaded → In transit → Delivered. */
export function ShipmentTracking() {
  const tracked = useUiStore((u) => u.trackedShipment);
  const picked = useUiStore((u) => u.trackPicked);
  const collapsed = useUiStore((u) => u.trackCollapsed);
  // the tracked shipment stays in the list after it finishes, so the counter and arrows always have it to work from
  const list = useSim((st) => shipmentList(st, tracked), rowsEqual);
  const view = useSim((st) => {
    const sh = tracked ? st.shipments[tracked] : undefined;
    return sh ? trackingView(st, sh) : null;
  }, deepEqual);

  // one the player did not pick moves on to the next shipment under way a little after it is done
  const next = useSim((st) => (picked ? null : nextTracked(st, tracked)));

  // fall back to the most relevant shipment if the tracked one disappeared
  useEffect(() => {
    if (next) useUiStore.getState().trackShipment(next, false);
    else if (!view && list.length) useUiStore.getState().trackShipment(list[0]!.id, false);
  }, [view, list, next]);

  const idx = view ? list.findIndex((x) => x.id === view.id) : -1;
  const step = (d: 1 | -1) => {
    if (!list.length) return;
    // from nothing tracked, Next starts at the first entry and Previous at the last
    const next = list[idx < 0 ? (d > 0 ? 0 : list.length - 1) : (idx + d + list.length) % list.length]!;
    useUiStore.getState().trackShipment(next.id);
  };

  return (
    <section className={cx(s.panel, collapsed && s.collapsed)} aria-label="Shipment tracking" data-hud="track">
      <header className={s.head}>
        <span className={s.title}>
          <span className={s.titleIcon}>
            <IconRoute size={15} />
          </span>
          Shipment Tracking
        </span>
        <span className={s.headEnd}>
          {view ? (
            <span className={s.meta}>
              {view.truckId ? (
                <button type="button" className={s.metaLink} onClick={() => selectAndFocus({ kind: 'truck', id: view.truckId! })}>
                  {view.truckId}
                </button>
              ) : null}
              {view.truckId ? ' · ' : ''}
              {view.carrier}
            </span>
          ) : null}
          <IconButton
            icon={IconChevronDown}
            label={collapsed ? 'Expand shipment tracking' : 'Collapse shipment tracking'}
            size="sm"
            aria-expanded={!collapsed}
            className={s.collapseBtn}
            onClick={() => useUiStore.getState().setTrackCollapsed(!collapsed)}
          />
        </span>
      </header>
      {collapsed ? null : view ? (
        <div className={s.content}>
          <ol className={s.timeline}>
            {view.steps.map((st, i) => (
              <Step key={st.key} step={st} icon={view.type === 'inbound' && st.key === 'delivered' && st.state !== 'done' ? IconArrowDownToLine : STEP_ICON[st.key]!} last={i === view.steps.length - 1} next={view.steps[i + 1]} />
            ))}
          </ol>
          <div className={s.card}>
            <button type="button" className={s.cardMain} onClick={() => selectAndFocus({ kind: 'shipment', id: view.id })} title="Show shipment details">
              <span className={cx(s.truckThumb, view.type === 'inbound' ? s.thumbIn : s.thumbOut)} aria-hidden>
                <IconTruck size={22} />
              </span>
              <span className={s.cardText}>
                <span className={s.cardId}>
                  #{view.id}
                  {view.priority !== 'standard' ? <span className={s.prio}>{view.priority}</span> : null}
                </span>
                <span className={s.cardRoute} title={view.route}>
                  {view.route}
                </span>
                <Chip tone={view.tone}>{view.status}</Chip>
                <span className={cx(s.cardDetail, view.late && s.late)} title={view.lost ? `Time lost: ${view.lost}` : undefined}>
                  {view.siteCode} · {view.detail} · {view.pallets}
                  {view.lostTotal ? ` · lost ${view.lostTotal}` : ''}
                </span>
              </span>
            </button>
            <div className={s.nav}>
              <IconButton icon={IconChevronLeft} label="Previous shipment" size="sm" onClick={() => step(-1)} />
              <span className={s.count}>
                {idx + 1}/{list.length}
              </span>
              <IconButton icon={IconChevronRight} label="Next shipment" size="sm" onClick={() => step(1)} />
            </div>
          </div>
        </div>
      ) : (
        <div className={s.empty}>No shipments yet.</div>
      )}
    </section>
  );
}

function Step({ step, icon: Icon, last, next }: { step: TimelineStep; icon: IconComponent; last: boolean; next?: TimelineStep }) {
  const reached = step.state === 'done';
  const nextReached = next ? next.state !== 'pending' : false;
  return (
    <li className={cx(s.step, s[step.state])} aria-current={step.state === 'current' ? 'step' : undefined}>
      <span className={s.node}>
        <span className={s.circle}>
          <Icon size={14} strokeWidth={2.3} />
        </span>
        {!last ? <span className={cx(s.line, reached && nextReached && s.lineDone, reached && !nextReached && s.lineHalf)} /> : null}
      </span>
      <span className={s.label}>{step.label}</span>
      <span className={s.time}>{step.time || (step.state === 'pending' ? '—' : '')}</span>
    </li>
  );
}
