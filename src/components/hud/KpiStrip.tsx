import type { ReactNode } from 'react';
import { useSim } from '../../hooks/useSim';
import { useUiStore } from '../../stores/uiStore';
import { kpis } from '../../game/ui-model/views';
import { fmtInt, fmtSigned } from '../../utils/format';
import { AnimatedNumber, cx } from '../ui/primitives';
import { IconBoxes, IconTruck, IconClock3, IconRoute, IconArrowUp, IconArrowDown, type IconComponent } from '../ui/icons';
import s from './KpiStrip.module.css';

/** The four headline numbers, all derived from the live simulation. */
export function KpiStrip() {
  const k = useSim(kpis);
  const ui = useUiStore.getState;
  return (
    <div className={s.strip} data-hud="kpi" role="group" aria-label="Key performance indicators">
      <Kpi
        icon={IconBoxes}
        label="Stock on hand"
        value={<AnimatedNumber value={k.stock} format={fmtInt} />}
        delta={k.stockDelta}
        deltaText={fmtSigned(k.stockDelta)}
        sub={`${fmtInt(k.stockPallets)} pallets in racks`}
        title="Units in rack storage. Rises when a pallet is put away, falls when one is picked."
        onClick={() => ui().openTab('overview')}
      />
      <Kpi
        icon={IconTruck}
        label="Trucks on site"
        value={<AnimatedNumber value={k.trucksOnSite} format={fmtInt} flash={false} />}
        sub={
          <>
            {k.trucksActive} active · <span className={k.trucksWaiting >= 3 ? s.warnText : undefined}>{k.trucksWaiting} waiting</span>
          </>
        }
        tone={k.trucksWaiting >= 4 ? 'warn' : undefined}
        title="Trucks inside the gate. Waiting = at the gate or in staging without a dock."
        onClick={() => showTrucks()}
      />
      <Kpi
        icon={IconClock3}
        label="On-time delivery"
        value={<AnimatedNumber value={k.onTime} format={(n) => `${n.toFixed(1)}%`} />}
        delta={k.onTimeDelta}
        deltaText={`${fmtSigned(k.onTimeDelta, 1)}%`}
        sub="last 56 shipments"
        tone={k.onTime < 85 ? 'bad' : k.onTime < 92 ? 'warn' : undefined}
        title="Share of recent shipments completed before their deadline."
        onClick={() => ui().openTab('performance')}
      />
      <Kpi
        icon={IconRoute}
        label="Active shipments"
        value={<AnimatedNumber value={k.activeShipments} format={fmtInt} flash={false} />}
        sub={
          <>
            {k.inboundShipments} in · {k.outboundShipments} out
            {k.late ? <span className={s.badText}> · {k.late} late</span> : null}
          </>
        }
        tone={k.late ? 'bad' : undefined}
        title="Orders and deliveries not yet completed."
        onClick={() => showTrucks()}
      />
    </div>
  );
}

/** The fleet table's Trucks tab, expanded if it was collapsed (openTab does the same for the operations panel). */
function showTrucks(): void {
  const u = useUiStore.getState();
  u.setFleetTab('trucks');
  u.setBottomCollapsed(false);
}

function Kpi({
  icon: Icon,
  label,
  value,
  delta,
  deltaText,
  sub,
  tone,
  title,
  onClick,
}: {
  icon: IconComponent;
  label: string;
  value: ReactNode;
  delta?: number;
  deltaText?: string;
  sub: ReactNode;
  tone?: 'warn' | 'bad';
  title: string;
  onClick: () => void;
}) {
  const showDelta = delta !== undefined && Math.abs(delta) >= 0.05;
  return (
    <button type="button" className={cx(s.card, tone && s[tone])} title={title} onClick={onClick}>
      <span className={s.tile} aria-hidden>
        <Icon size={19} />
      </span>
      <span className={s.body}>
        <span className={s.label}>{label}</span>
        <span className={s.valueRow}>
          <span className={s.value}>{value}</span>
          {showDelta ? (
            <span className={cx(s.delta, delta > 0 ? s.up : s.down)}>
              {delta > 0 ? <IconArrowUp size={11} strokeWidth={3} /> : <IconArrowDown size={11} strokeWidth={3} />}
              {deltaText!.replace(/^[+−-]/, '')}
            </span>
          ) : null}
        </span>
        <span className={s.sub}>{sub}</span>
      </span>
    </button>
  );
}
