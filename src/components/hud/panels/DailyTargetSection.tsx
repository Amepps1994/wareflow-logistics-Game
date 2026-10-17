import { useSim, useNetwork, deepEqual } from '../../../hooks/useSim';
import { DAILY_KIND_NAME, dailyMet, dailyProgress, kindOf, streakMultiplier } from '../../../game/config/daily';
import { fmtMoney } from '../../../utils/format';
import { Progress, cx } from '../../ui/primitives';
import { IconCalendarClock, IconFlame } from '../../ui/icons';
import { panelStyles as p } from './common';
import s from './DailyTargetSection.module.css';

/**
 * The day's target on the Overview page, a different challenge each day: shipments so far against it and the on-time
 * share (a shipments or punctual day), or the net result so far (a profit day); the reward at midnight and the streak.
 * Not during the guided shift, which has no targets.
 */
export function DailyTargetSection() {
  const tutorial = useSim((st) => st.tutorial.active);
  const v = useNetwork((n) => {
    const d = n.progress.daily;
    if (!d) return null;
    const p = dailyProgress(n.states, d.day);
    return {
      day: d.day,
      kind: kindOf(d),
      target: d.shipments,
      done: p.shipments,
      onTime: p.shipments ? (p.shipments - p.late) / p.shipments : 1,
      need: d.onTime,
      net: p.net,
      netTarget: d.net ?? 0,
      reward: d.reward,
      streak: d.streak,
      met: dailyMet(d, p),
      bonus: Math.round((streakMultiplier(d.streak) - 1) * 100),
    };
  }, deepEqual);
  if (tutorial || !v) return null;
  const onTimeOk = v.onTime >= v.need - 1e-9;
  const reward = <span className={s.reward}>{v.met ? `${fmtMoney(v.reward)} at midnight` : fmtMoney(v.reward)}</span>;
  return (
    <section className={cx(p.section, s.daily, v.met && s.met)} aria-label={`Day ${v.day} target: ${DAILY_KIND_NAME[v.kind]}`}>
      <header className={s.head}>
        <span className={s.badge}>
          <IconCalendarClock size={14} />
        </span>
        <h3>
          Day {v.day} target <span className={s.kind}>· {DAILY_KIND_NAME[v.kind]}</span>
        </h3>
        {v.streak > 0 ? (
          <span className={s.streak} title={`${v.streak} days in a row: the reward is ${v.bonus}% higher`}>
            <IconFlame size={13} /> {v.streak}
          </span>
        ) : null}
      </header>
      {v.kind === 'profit' ? (
        <>
          <div className={s.row}>
            <span>
              Net today <b>{fmtMoney(v.net)}</b> / {fmtMoney(v.netTarget)}
            </span>
            <Progress value={Math.max(0, Math.min(1, v.net / Math.max(1, v.netTarget)))} tone={v.net >= v.netTarget ? 'good' : 'info'} size="sm" label="Net result towards the day's target" />
          </div>
          <div className={s.foot}>
            <span className={s.need}>Revenue less wages, costs and penalties</span>
            {reward}
          </div>
        </>
      ) : (
        <>
          <div className={s.row}>
            <span>
              Shipments <b>{v.done}</b> / {v.target}
            </span>
            <Progress value={Math.min(1, v.done / Math.max(1, v.target))} tone={v.done >= v.target ? 'good' : 'info'} size="sm" label="Shipments towards the day's target" />
          </div>
          <div className={s.foot}>
            <span className={cx(onTimeOk ? s.pos : s.neg)}>
              {Math.round(v.onTime * 100)}% on time <span className={s.need}>(need {Math.round(v.need * 100)}%)</span>
            </span>
            {reward}
          </div>
        </>
      )}
    </section>
  );
}
