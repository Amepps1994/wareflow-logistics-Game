import type { ReactNode } from 'react';
import { useSim, rowsEqual, deepEqual } from '../../../hooks/useSim';
import { perfView, ledgerRows, reputationToday } from '../../../game/ui-model/views';
import { officeView } from '../../../game/ui-model/office';
import { roleWords } from '../../../game/config/office';
import { fmtMoney, fmtInt } from '../../../utils/format';
import type { Tone } from '../../../game/ui-model/describe';
import { AnimatedNumber, Progress, Section, Sparkline, cx } from '../../ui/primitives';
import { panelStyles as s } from './common';
import { DelaySection } from './DelaySection';
import { TrafficSection } from './TrafficSection';
import { DaysChart } from './DaysChart';

function Metric({ label, value, unit, sub, series, tone = 'info', title }: { label: string; value: ReactNode; unit?: string; sub?: ReactNode; series?: number[]; tone?: Tone; title?: string }) {
  return (
    <div className={s.metric} title={title}>
      <span className={s.metricLabel}>{label}</span>
      <span className={s.metricValue}>
        {value}
        {unit ? <small>{unit}</small> : null}
      </span>
      {series && series.length > 1 ? <Sparkline values={series} tone={tone} width={128} height={22} /> : null}
      {sub ? <span className={s.metricSub}>{sub}</span> : null}
    </div>
  );
}

const repLabel = (r: number) => (r >= 85 ? 'Excellent' : r >= 70 ? 'Good' : r >= 50 ? 'Fair' : r >= 30 ? 'Poor' : 'Critical');

/** Operations KPIs, the day's money and recent ledger lines. */
export function PerformancePanel() {
  const p = useSim(perfView);
  const onTime = useSim((st) => st.metrics.series.slice(-30).map((x) => Math.round(x.onTime * 1000) / 10));
  const dock = useSim((st) => st.metrics.series.slice(-30).map((x) => Math.round(x.dockUtil * 100)));
  const thr = useSim((st) => st.metrics.series.slice(-30).map((x) => x.throughput));
  const queue = useSim((st) => st.metrics.series.slice(-30).map((x) => x.queue));
  const cashSeries = useSim((st) => st.metrics.series.slice(-30).map((x) => Math.round(x.cash)));
  const cash = useSim((st) => Math.round(st.economy.cash));
  const ledger = useSim((st) => ledgerRows(st, 7), rowsEqual);
  const days = useSim((st) => st.economy.days.slice(-7).reverse(), rowsEqual);
  const rep = useSim(reputationToday, rowsEqual);
  const office = useSim(officeView, deepEqual);
  const net = p.revenueToday - p.costsToday - p.penaltiesToday;
  return (
    <div className={s.view}>
      <Section title="Operations" aside="live" className={s.block}>
        <div className={s.metricGrid}>
          <Metric label="On-time delivery" value={`${p.onTime.toFixed(1)}%`} series={onTime} tone={p.onTime < 90 ? 'warn' : 'good'} sub="rolling 56 shipments" title="Share of recent shipments finished before their deadline" />
          <Metric label="Throughput" value={fmtInt(p.throughput)} unit="pallets/h" series={thr} tone="accent" sub="pallet moves, last hour" />
          <Metric label="Dock utilization" value={`${p.dockUtil}%`} series={dock} tone="info" sub="share of time docks are busy" />
          <Metric label="Trucks waiting" value={queue.length ? fmtInt(queue[queue.length - 1]!) : '0'} series={queue} tone={queue.length && queue[queue.length - 1]! >= 3 ? 'warn' : 'neutral'} sub={`avg wait ${p.avgWait} min`} />
          <Metric label="Avg turnaround" value={fmtInt(p.turnaround)} unit="min" sub="gate in to gate out" />
          <Metric label="Forklift utilization" value={`${p.forkliftUtil}%`} sub={p.forkliftUtil > 85 ? 'fleet is stretched' : 'share of time working'} />
          <Metric label="Warehouse utilization" value={`${p.warehouseUtil}%`} sub="rack positions in use" />
          <Metric label="Inventory accuracy" value={`${p.accuracy.toFixed(1)}%`} sub="records vs. physical count" />
          <Metric label="Orders completed" value={fmtInt(p.completed)} sub="today" />
          <Metric label="Late shipments" value={fmtInt(p.late)} sub="today" tone={p.late ? 'bad' : 'neutral'} />
          <Metric
            label="Perfect orders"
            value={p.perfectRate === null ? '—' : `${p.perfectRate}%`}
            sub="on time, in full, undamaged today"
            tone={p.perfectRate !== null && p.perfectRate < 90 ? 'warn' : 'good'}
            title="The share of today's finished shipments that were on time, in full and undamaged: what a client judges a hub by"
          />
          <Metric label="Dock to stock" value={p.dockToStock === null ? '—' : fmtInt(p.dockToStock)} unit={p.dockToStock === null ? undefined : 'min'} sub="gate to the last pallet stocked" title="How long a delivery takes from the gate until its last pallet is in the racks or on its way to an order (recent average)" />
          <Metric label="Moves per labour hour" value={p.movesPerLabourHour === null ? '—' : p.movesPerLabourHour.toFixed(1)} sub="pallet moves per staff hour today" title="Forklift moves, cages conveyed and pallets sorted today, divided by the hours everyone has worked on site" />
          <Metric label="Cross-docked" value={fmtInt(p.crossDocked)} sub="sort lane straight to an order" title="Sorted cages and pallets an open order was short of, picked straight from the sort lanes to its door instead of being stowed first" />
        </div>
      </Section>

      <DelaySection />

      <TrafficSection />

      <Section title="Finances" aside="today" className={s.block}>
        <div className={s.money}>
          <div className={s.moneyTop}>
            <span>
              <span className={s.tileLabel}>Cash</span>
              <span className={s.moneyValue} style={{ display: 'block' }}>
                <AnimatedNumber value={cash} format={(n) => fmtMoney(n)} />
              </span>
            </span>
            <Sparkline values={cashSeries} tone={cash < 0 ? 'bad' : 'info'} width={120} height={34} />
          </div>
        </div>
        <div className={s.kvs}>
          <Row label="Revenue" value={<span className={s.pos}>{fmtMoney(p.revenueToday, { sign: true })}</span>} />
          <Row label="Staff wages" value={<span className={s.neg}>{fmtMoney(-p.wagesToday)}</span>} />
          <Row label="Facility, equipment & energy" value={<span className={s.neg}>{fmtMoney(-Math.max(0, p.costsToday - p.wagesToday - p.feesToday))}</span>} />
          <Row label="Fees, repairs & training" value={<span className={p.feesToday ? s.neg : undefined}>{fmtMoney(-p.feesToday)}</span>} />
          <Row label="Penalties, claims & detention" value={<span className={p.penaltiesToday ? s.neg : undefined}>{fmtMoney(-p.penaltiesToday)}</span>} />
          <Row label={<b>Net today</b>} value={<b className={net >= 0 ? s.pos : s.neg}>{fmtMoney(net, { sign: true })}</b>} />
        </div>
        <div className={s.progressBlock} style={{ marginTop: 10 }}>
          <div className={s.progressHead}>
            <span>Reputation</span>
            <b>
              {p.reputation}/100 · {repLabel(p.reputation)}
            </b>
          </div>
          <Progress value={p.reputation / 100} tone={p.reputation >= 60 ? 'good' : p.reputation >= 40 ? 'warn' : 'bad'} label="Reputation" />
          <span className={s.tileSub}>
            It settles a little above your on-time share: each shipment on time adds less the higher it is, while late or short loads, trucks
            queued on the road and damaged goods cost it. Better reputation brings bigger, better-paid contracts and opens new sites.
          </span>
          {rep.length ? (
            <div className={s.kvs} aria-label="What moved reputation today">
              <span className={s.tileLabel}>What moved it today</span>
              {rep.slice(0, 4).map((r) => (
                <Row key={r.cause} label={r.label} value={<span className={r.change > 0 ? s.pos : s.neg}>{`${r.change > 0 ? '+' : '−'}${Math.abs(r.change).toFixed(1)}`}</span>} />
              ))}
            </div>
          ) : null}
        </div>
      </Section>

      {office.staffed ? (
        <Section title="Site office" aside="today" className={s.block}>
          <div className={s.kvs}>
            <Row label="Penalties, claims & detention disputed" value={<span className={office.disputedToday ? s.pos : undefined}>{fmtMoney(office.disputedToday, { sign: true })}</span>} />
            <Row label="Running costs negotiated down" value={<span className={office.costSavedToday ? s.pos : undefined}>{fmtMoney(office.costSavedToday, { sign: true })}</span>} />
            <Row label="Stock records fixed from the system" value={<b>{office.recordsFixedToday}</b>} />
            {office.rows.some((r) => r.role === 'logistics' && r.count > 0) ? (
              <>
                <Row label="Deliveries booked in from shipping notices" value={<b>{office.advisedToday}</b>} />
                <Row label="Paid for tracking on orders" value={<span className={office.trackingToday ? s.pos : undefined}>{fmtMoney(office.trackingToday, { sign: true })}</span>} />
              </>
            ) : null}
          </div>
          <div className={s.kvs} style={{ marginTop: 8 }} aria-label="What the office does">
            {office.rows
              .filter((r) => r.count > 0)
              .map((r) => (
                <span key={r.role} className={s.tileSub} style={{ whiteSpace: 'normal' }}>
                  <b>{r.count === 1 ? r.label : `${r.count} ${roleWords(r.plural)}`}:</b> {r.text}
                </span>
              ))}
          </div>
        </Section>
      ) : null}

      <Section title="Recent transactions" className={s.block}>
        <div className={s.ledger}>
          {ledger.length === 0 ? <span className={s.tileSub}>No transactions yet.</span> : null}
          {ledger.map((l, i) => (
            <div key={`${l.t}-${i}`} className={s.ledgerRow}>
              <span className={s.ledgerTime}>{l.t}</span>
              <span className={s.ledgerLabel}>{l.label}</span>
              <span className={l.amount >= 0 ? s.pos : s.neg}>{fmtMoney(l.amount, { sign: true })}</span>
            </div>
          ))}
        </div>
      </Section>

      {days.length ? (
        <Section title="Previous days" aside="net result per day" className={s.block}>
          <DaysChart />
          <table className={s.days}>
            <thead>
              <tr>
                <th>Day</th>
                <th>Revenue</th>
                {/* not the day report's Costs: penalties are in here too, so the row adds up to its net */}
                <th title="Costs plus penalties, claims and detention">All costs</th>
                <th>Net</th>
                <th>Shipped</th>
                <th>Late</th>
              </tr>
            </thead>
            <tbody>
              {days.map((d) => {
                const dayNet = d.revenue - d.costs - d.penalties;
                return (
                  <tr key={d.day}>
                    <td>Day {d.day}</td>
                    <td>{fmtMoney(d.revenue)}</td>
                    <td>{fmtMoney(d.costs + d.penalties)}</td>
                    <td className={dayNet >= 0 ? s.pos : s.neg}>{fmtMoney(dayNet, { sign: true })}</td>
                    <td>{d.shipments}</td>
                    <td className={cx(d.late > 0 && s.neg)}>{d.late}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </Section>
      ) : null}
    </div>
  );
}

function Row({ label, value }: { label: ReactNode; value: ReactNode }) {
  return (
    <div className={s.ledgerRow} style={{ gridTemplateColumns: '1fr auto' }}>
      <span className={s.ledgerLabel}>{label}</span>
      {value}
    </div>
  );
}
