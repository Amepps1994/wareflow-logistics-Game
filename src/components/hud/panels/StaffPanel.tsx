import { useSim, deepEqual } from '../../../hooks/useSim';
import { runCommand } from '../../../stores/gameStore';
import { staffView, type StaffRow } from '../../../game/ui-model/staff';
import { ROLE_SHORT, STAFF, VEST_COLOR } from '../../../game/config/staff';
import type { ShiftId, StaffRole } from '../../../types/game';
import { fmtMoney } from '../../../utils/format';
import { Chip, IconTile, Section, Toggle, cx } from '../../ui/primitives';
import { IconMinus, IconMoon, IconPlus, IconSun, IconSunset } from '../../ui/icons';
import { selectAndFocus } from '../actions';
import { Note, panelStyles as ps } from './common';
import st from './StaffPanel.module.css';

const SHIFT_ICON = { day: IconSun, evening: IconSunset, night: IconMoon } as const;
const ROLES: StaffRole[] = ['operator', 'checker', 'clerk'];

/** Staff tab: who is on duty and what they are doing, the shift roster and wages. */
export function StaffPanel() {
  const v = useSim(staffView, deepEqual);
  const ShiftIcon = SHIFT_ICON[v.shift];
  return (
    <div className={ps.view}>
      <header className={ps.head}>
        <IconTile icon={ShiftIcon} tone={v.shift === 'night' ? 'info' : 'warn'} size="lg" />
        <div className={ps.headText}>
          <span className={ps.eyebrow}>On duty now · {v.hours}</span>
          <h2 className={ps.title}>{v.shiftLabel}</h2>
          <span className={ps.subtitle}>
            {v.onSite} on site · {fmtMoney(v.rateNow)}/h · {v.nextLabel} crew takes over in {v.nextIn}
          </span>
        </div>
      </header>

      {v.issues.length ? (
        <div className={st.issues}>
          {v.issues.map((i) => (
            <Note key={i.key} tone={i.tone}>
              {i.text}
            </Note>
          ))}
        </div>
      ) : null}

      {v.groups.map((g) => (
        <Section key={g.role} title={g.label} aside={`${g.rows.filter((r) => r.status !== 'Going home').length} here`}>
          {g.rows.length ? (
            <div className={ps.list}>
              {g.rows.map((r) => (
                <PersonRow key={r.id} r={r} />
              ))}
            </div>
          ) : (
            <p className={ps.hint}>Nobody on site.</p>
          )}
        </Section>
      ))}

      <Section title="Roster" aside={`wages today ${fmtMoney(v.wagesToday)}`}>
        <div className={st.autoRow}>
          <div>
            <b>Crew every forklift</b>
            <span>
              {v.autoCrew
                ? `One operator per forklift on every shift (${v.forklifts}).`
                : 'Set operators per shift. A forklift without one stays parked.'}
            </span>
          </div>
          <Toggle checked={v.autoCrew} label="Crew every forklift on every shift" onChange={(on) => runCommand('setAutoCrew', on)} />
        </div>
        <div className={st.grid} role="table" aria-label="People per shift and role">
          <div className={cx(st.gridRow, st.gridHead)} role="row">
            <span role="columnheader">Shift</span>
            {ROLES.map((r) => (
              <span key={r} role="columnheader" className={st.roleHead} style={{ boxShadow: `inset 0 -3px 0 ${VEST_COLOR[r]}` }}>
                {ROLE_SHORT[r]}
              </span>
            ))}
            <span role="columnheader" className={st.num}>
              Pay/h
            </span>
          </div>
          {v.roster.map((row) => (
            <div key={row.shift} className={cx(st.gridRow, row.current && st.current)} role="row">
              <span role="cell" className={st.shiftCell}>
                <b>{row.label}</b>
                <small>
                  {row.hours.replace(/:00/g, '')}
                  {row.premium > 1 ? ` · +${Math.round((row.premium - 1) * 100)}%` : ''}
                </small>
              </span>
              {ROLES.map((role) => (
                <Stepper
                  key={role}
                  shift={row.shift}
                  role={role}
                  value={row.counts[role]}
                  max={v.max[role]}
                  locked={role === 'operator' && v.autoCrew}
                />
              ))}
              <span role="cell" className={st.num}>
                {fmtMoney(row.wagePerHour)}
              </span>
            </div>
          ))}
        </div>
        <p className={ps.hint}>
          Hourly pay: operator ${STAFF.wagePerHour.operator}, dock checker ${STAFF.wagePerHour.checker}, gate clerk ${STAFF.wagePerHour.clerk}. No clerk: a slow
          self-service kiosk; two: a fast lane.
        </p>
      </Section>
    </div>
  );
}

function PersonRow({ r }: { r: StaffRow }) {
  return (
    <button type="button" className={ps.row} style={{ gridTemplateColumns: 'auto minmax(0, 1fr) auto' }} onClick={() => selectAndFocus({ kind: 'staff', id: r.id })}>
      <i className={st.vestDot} style={{ background: r.vest }} aria-hidden />
      <span className={ps.rowName}>
        {r.name}
        <span className={ps.rowSub}>{r.activity}</span>
      </span>
      <Chip tone={r.tone}>{r.status}</Chip>
    </button>
  );
}

function Stepper({ shift, role, value, max, locked }: { shift: ShiftId; role: StaffRole; value: number; max: number; locked: boolean }) {
  const set = (n: number) => runCommand('setStaffCount', shift, role, n);
  const label = `${ROLE_SHORT[role]} on the ${shift} shift`;
  if (locked) {
    return (
      <span role="cell" className={cx(st.stepper, st.locked)} title="One per forklift (Crew every forklift is on)">
        <b>{value}</b>
      </span>
    );
  }
  return (
    <span role="cell" className={st.stepper}>
      <button type="button" aria-label={`Fewer ${label}`} disabled={value <= 0} onClick={() => set(value - 1)}>
        <IconMinus size={12} />
      </button>
      <b aria-label={label}>{value}</b>
      <button type="button" aria-label={`More ${label}`} disabled={value >= max} onClick={() => set(value + 1)}>
        <IconPlus size={12} />
      </button>
    </span>
  );
}
