import { useEffect } from 'react';
import { useSim, rowsEqual, deepEqual } from '../../../hooks/useSim';
import { useUiStore } from '../../../stores/uiStore';
import { nextTracked, trackingView, shipmentList, type TimelineStep } from '../../../game/ui-model/views';
import { Chip, IconButton, Section, cx } from '../../ui/primitives';
import {
  IconArrowDownToLine,
  IconBoxes,
  IconChevronLeft,
  IconChevronRight,
  IconCircleCheck,
  IconClipboardCheck,
  IconClipboardList,
  IconForklift,
  IconMapPin,
  IconNavigation,
  IconPackage,
  IconPackageCheck,
  IconTruck,
  type IconComponent,
} from '../../ui/icons';
import { selectAndFocus } from '../actions';
import s from './TrackingSection.module.css';

/** An icon for each step of the inbound and outbound flows (views.trackingView). */
const STEP_ICON: Record<string, IconComponent> = {
  order: IconClipboardList,
  recorded: IconClipboardCheck,
  notice: IconNavigation,
  arrived: IconMapPin,
  received: IconPackageCheck,
  processed: IconClipboardCheck,
  replenished: IconBoxes,
  picked: IconForklift,
  loaded: IconPackage,
  shipped: IconTruck,
  delivered: IconCircleCheck,
};

/**
 * The Overview page's shipment timeline, step by step as the logistics flow runs it (inbound: purchase order to
 * receiving; outbound: customer order to delivery), with the arrows to step through the shipments.
 */
export function TrackingSection() {
  const tracked = useUiStore((u) => u.trackedShipment);
  const picked = useUiStore((u) => u.trackPicked);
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
  // an order's seven steps: every other label goes above the line, so each has two steps' width to itself
  const dense = !!view && view.steps.length > 5;
  const step = (d: 1 | -1) => {
    if (!list.length) return;
    // from nothing tracked, Next starts at the first entry and Previous at the last
    const next = list[idx < 0 ? (d > 0 ? 0 : list.length - 1) : (idx + d + list.length) % list.length]!;
    useUiStore.getState().trackShipment(next.id);
  };

  const aside = view ? (
    <span className={s.meta}>
      {view.truckId ? (
        <button type="button" className={s.metaLink} onClick={() => selectAndFocus({ kind: 'truck', id: view.truckId! })}>
          {view.truckId}
        </button>
      ) : null}
      {view.truckId ? ' · ' : ''}
      {view.carrier}
    </span>
  ) : null;

  return (
    <Section title="Shipment tracking" aside={aside}>
      {view ? (
        <>
          <ol className={cx(s.timeline, dense && s.dense)}>
            {view.steps.map((st, i) => (
              <Step
                key={st.key}
                step={st}
                icon={st.key === 'received' && st.state !== 'done' ? IconArrowDownToLine : (STEP_ICON[st.key] ?? IconCircleCheck)}
                last={i === view.steps.length - 1}
                next={view.steps[i + 1]}
                above={dense && i % 2 === 1}
              />
            ))}
          </ol>
          <div className={s.card}>
            <button type="button" className={s.cardMain} onClick={() => selectAndFocus({ kind: 'shipment', id: view.id })} title="Show shipment details">
              <span className={cx(s.truckThumb, view.type === 'inbound' ? s.thumbIn : s.thumbOut)} aria-hidden>
                <IconTruck size={20} />
              </span>
              <span className={s.cardText}>
                <span className={s.cardId}>
                  #{view.id}
                  {view.priority !== 'standard' ? <span className={s.prio}>{view.priority}</span> : null}
                  <Chip tone={view.tone}>{view.status}</Chip>
                </span>
                <span className={s.cardRoute} title={view.route}>
                  {view.route}
                </span>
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
        </>
      ) : (
        <div className={s.empty}>No shipments yet.</div>
      )}
    </Section>
  );
}

function Step({ step, icon: Icon, last, next, above }: { step: TimelineStep; icon: IconComponent; last: boolean; next?: TimelineStep; above: boolean }) {
  const reached = step.state === 'done';
  const nextReached = next ? next.state !== 'pending' : false;
  const text = (
    <span className={s.text}>
      <span className={s.label}>{step.label}</span>
      <span className={s.time}>{step.time || (step.state === 'pending' ? '—' : '')}</span>
    </span>
  );
  return (
    <li className={cx(s.step, s[step.state])} aria-current={step.state === 'current' ? 'step' : undefined} title={step.hint || undefined}>
      {above ? text : <span className={s.text} aria-hidden />}
      <span className={s.node}>
        <span className={s.circle}>
          <Icon size={13} strokeWidth={2.3} />
        </span>
        {!last ? <span className={cx(s.line, reached && nextReached && s.lineDone, reached && !nextReached && s.lineHalf)} /> : null}
      </span>
      {above ? <span className={s.text} aria-hidden /> : text}
    </li>
  );
}
