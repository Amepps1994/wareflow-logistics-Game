import { useNetwork, deepEqual } from '../../../hooks/useSim';
import { runCommand } from '../../../stores/gameStore';
import { peakView } from '../../../game/ui-model/peak';
import { fmtInt, fmtMoney } from '../../../utils/format';
import { Progress, cx } from '../../ui/primitives';
import { IconGift, IconMinus, IconPlus } from '../../ui/icons';
import { panelStyles as p } from './common';
import s from './PeakSection.module.css';

/**
 * The peak season on the Overview page (config/peak.ts): in the days before it, what is coming and the agency crews
 * to take on; during it, the day it is on, the company's shipments, on-time share and revenue so far, and the crews.
 * Nothing the rest of the year.
 */
export function PeakSection() {
  const v = useNetwork((n) => peakView(n.states, n.active.state), deepEqual);
  if (!v) return null;
  const set = (n: number) => runCommand('setAgencyCrews', n);
  const coming = v.phase === 'coming';
  const title = coming ? `Peak season in ${v.daysToStart} day${v.daysToStart === 1 ? '' : 's'}` : `Peak season · day ${v.dayIndex} of ${v.days}`;
  return (
    <section className={cx(p.section, s.peak, !coming && s.live)} aria-label={title}>
      <header className={s.head}>
        <span className={s.badge}>
          <IconGift size={14} />
        </span>
        <h3>
          {title} <span className={s.kind}>· {v.span}</span>
        </h3>
      </header>
      <p className={s.text}>{v.volumeText}</p>
      {coming ? null : (
        <>
          <div className={s.row}>
            <span>
              Day {v.dayIndex} of {v.days} <b>{v.daysLeft}</b> {v.daysLeft === 1 ? 'day' : 'days'} left
            </span>
            <Progress value={Math.min(1, v.dayIndex / v.days)} tone="info" size="sm" label="How far through the peak season" />
          </div>
          <dl className={s.figures}>
            <div>
              <dt>Shipped</dt>
              <dd>{fmtInt(v.shipments)}</dd>
            </div>
            <div>
              <dt>On time</dt>
              <dd className={cx(v.onTime !== null && v.onTime < 0.9 && s.neg)}>{v.onTime === null ? '–' : `${Math.round(v.onTime * 100)}%`}</dd>
            </div>
            <div>
              <dt>Revenue</dt>
              <dd>{fmtMoney(v.revenue, { compact: true })}</dd>
            </div>
          </dl>
        </>
      )}
      <div className={s.crews}>
        <span className={s.crewLabel}>Agency crews</span>
        <span className={s.stepper} role="group" aria-label="Agency crews at this site">
          <button type="button" className={s.step} aria-label="One agency crew fewer" disabled={v.crews <= 0} onClick={() => set(v.crews - 1)}>
            <IconMinus size={13} />
          </button>
          <b>{v.crews}</b>
          <button type="button" className={s.step} aria-label="One agency crew more" disabled={v.crews >= v.maxCrews} onClick={() => set(v.crews + 1)}>
            <IconPlus size={13} />
          </button>
        </span>
        <span className={s.crewNote}>
          Each adds {v.crewAdds}
          {v.crewCostPerDay > 0 ? `, about ${fmtMoney(v.crewCostPerDay)} a day` : ''}. Rookies at a {Math.round((1.25 - 1) * 100)}% premium, released when the peak is over.
        </span>
      </div>
    </section>
  );
}
