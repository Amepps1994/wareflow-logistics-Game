import { useSim, deepEqual } from '../../../hooks/useSim';
import { delayView, lostText } from '../../../game/ui-model/delays';
import { useUiStore } from '../../../stores/uiStore';
import { Section, cx } from '../../ui/primitives';
import { IconTriangleAlert } from '../../ui/icons';
import { panelStyles as s } from './common';
import d from './DelaySection.module.css';

/** Where today's truck time went: waiting for docks, forklifts, picks, stock… and what to fix first. */
export function DelaySection() {
  const v = useSim(delayView, deepEqual);
  const total = v.totalMinutes;
  const anyLate = v.rows.some((r) => r.late > 0);
  return (
    <Section title="Where time went" aside={total >= 1 ? `${lostText(total)} lost today` : 'today'} className={s.block}>
      {v.rows.length === 0 ? (
        <span className={d.empty}>No truck has waited for anything yet today.</span>
      ) : (
        <>
          <div className={d.bar} role="img" aria-label={v.rows.map((r) => `${r.label} ${lostText(r.minutes)}`).join(', ')}>
            {v.rows
              .filter((r) => r.minutes >= 1)
              .map((r) => (
                <span key={r.cause} className={cx(d.seg, d[`c-${r.cause}`])} style={{ flexGrow: r.minutes }} title={`${r.label}: ${lostText(r.minutes)}`} />
              ))}
          </div>
          <div className={d.rows}>
            {v.rows.map((r) => (
              <div key={r.cause} className={cx(d.row, !anyLate && d.rowNoLate)}>
                <span className={cx(d.dot, d[`c-${r.cause}`])} />
                <span>{r.label}</span>
                <span className={d.mins}>{lostText(r.minutes)}</span>
                {anyLate ? (
                  <span className={cx(d.late, !r.late && d.lateNone)} title="Late shipments today with this as the main cause">
                    {r.late ? `${r.late} late` : '—'}
                  </span>
                ) : null}
              </div>
            ))}
          </div>
        </>
      )}
      {v.advice ? (
        <div className={cx(s.alert, s['alert-warn'], d.advice)}>
          <div className={s.alertMain} style={{ cursor: 'default' }}>
            <IconTriangleAlert size={16} />
            <span className={s.alertText}>
              <strong>{v.advice.title}</strong>
              <span>{v.advice.detail}</span>
            </span>
          </div>
          {v.advice.upgrade || v.advice.staff ? (
            <button
              type="button"
              className={s.alertFix}
              title={v.advice.staff ? 'Open the Staff tab' : 'Open upgrades'}
              onClick={() => useUiStore.getState().setRightTab(v.advice?.staff ? 'staff' : 'upgrades')}
            >
              Fix
            </button>
          ) : null}
        </div>
      ) : null}
    </Section>
  );
}
