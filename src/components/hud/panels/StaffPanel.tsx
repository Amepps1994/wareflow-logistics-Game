import { useState, type MouseEvent } from 'react';
import { useSim, deepEqual } from '../../../hooks/useSim';
import { runCommand } from '../../../stores/gameStore';
import { useUiStore } from '../../../stores/uiStore';
import { staffView, type StaffRow, type TrainRow, type TrainingCrew } from '../../../game/ui-model/staff';
import type { OfficeView } from '../../../game/ui-model/office';
import { OFFICE } from '../../../game/config/office';
import { ROLE_LABEL, ROLE_SHORT, SKILL, STAFF, vestColor } from '../../../game/config/staff';
import type { ShiftId, StaffRole } from '../../../types/game';
import { fmtMoney } from '../../../utils/format';
import { Button, Chip, IconTile, Progress, Section, Segmented, Toggle, cx } from '../../ui/primitives';
import { IconBuilding2, IconClipboardCheck, IconForklift, IconGraduationCap, IconIdCard, IconMinus, IconMoon, IconPlus, IconScanLine, IconSun, IconSunset, type IconComponent } from '../../ui/icons';
import { audio } from '../../../game/audio/audioService';
import { selectAndFocus } from '../actions';
import { Note, panelStyles as ps } from './common';
import st from './StaffPanel.module.css';

const SHIFT_ICON = { day: IconSun, evening: IconSunset, night: IconMoon } as const;

/** A role's icon beside the name, so the roles are told apart without the vest colour. */
const ROLE_ICON: Record<StaffRole, IconComponent> = {
  operator: IconForklift,
  checker: IconClipboardCheck,
  clerk: IconIdCard,
  sorter: IconScanLine,
  manager: IconBuilding2,
  logistics: IconBuilding2,
  accountant: IconBuilding2,
  it: IconBuilding2,
  sales: IconBuilding2,
};

function RoleIcon({ role }: { role: StaffRole }) {
  const Icon = ROLE_ICON[role];
  return <Icon size={13} className={st.roleIcon} aria-label={ROLE_LABEL[role]} />;
}

/** The roster grid's columns: the role, then one per shift (the shift headers and the steppers under them). */
const gridColumns = (shifts: number) => ({ gridTemplateColumns: `minmax(0, 1.15fr) repeat(${shifts}, minmax(0, 1fr))` });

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
          <span className={ps.subtitle} title="Everyone drives in: a bay each while they are on site, and two crews' cars at a shift change. More bays in Upgrades → Site.">
            Car park {v.carPark.used}/{v.carPark.bays} bays
            {v.carPark.onRoad ? ` · ${v.carPark.onRoad} on the road` : v.carPark.overflowToday ? ` · ${v.carPark.overflowToday} parked on the road today` : ''}
          </span>
          <span
            className={ps.subtitle}
            title={`Staff welfare sets the pace of everyone's own work: ${v.welfare.reasons.map((r) => `${r.label} ${r.delta > 0 ? '+' : ''}${r.delta}`).join(', ')}. Neutral at 60; the breakroom (Upgrades → Site) and the car park move it.`}
          >
            Welfare {v.welfare.score}/100 · pace {v.welfare.pacePct > 0 ? '+' : ''}
            {v.welfare.pacePct}% · {v.welfare.seats} seats in the break area
          </span>
          <span
            className={cx(ps.subtitle, v.safety.score < 60 && st.safetyLow)}
            title={`Site safety: ${v.safety.reasons.map((r) => `${r.label} ${r.delta > 0 ? '+' : ''}${r.delta}`).join(', ')}. A near miss is a forklift passing fast and close by someone on foot; a few end in an accident, with a claim, lost reputation and someone off work for a day. Pedestrian barriers and safety training (Upgrades → Site) make the site safer.`}
          >
            Safety {v.safety.score}/100 · {v.safety.nearMissesToday} near miss{v.safety.nearMissesToday === 1 ? '' : 'es'} today
            {v.safety.accidents ? ` · ${v.safety.accidents} accident${v.safety.accidents === 1 ? '' : 's'} so far` : ''}
            {v.safety.barriers ? ' · barriers' : ''}
            {v.safety.training ? ' · trained' : ''}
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
        <div className={st.grid} role="table" aria-label="People per role and shift">
          <div className={cx(st.gridRow, st.gridHead)} role="row" style={gridColumns(v.roster.length)}>
            <span role="columnheader">Role</span>
            {v.roster.map((row) => (
              <span key={row.shift} role="columnheader" className={cx(st.shiftHead, row.current && st.current)} title={row.current ? 'On duty now' : undefined}>
                <b>{row.label}</b>
                <small>{row.hours.replace(/:00/g, '')}</small>
                {row.premium > 1 ? <small className={st.premium}>+{Math.round((row.premium - 1) * 100)}% pay</small> : null}
              </span>
            ))}
          </div>
          {v.floorRoles.map((role) => (
            <div key={role} className={st.gridRow} role="row" style={gridColumns(v.roster.length)}>
              <span role="rowheader" className={st.roleCell}>
                <i style={{ background: vestColor(role) }} aria-hidden />
                {ROLE_SHORT[role]}
              </span>
              {v.roster.map((row) => (
                <Stepper
                  key={row.shift}
                  label={`${ROLE_SHORT[role]} on the ${row.shift} shift`}
                  value={row.counts[role]}
                  max={v.max[role]}
                  locked={role === 'operator' && v.autoCrew ? 'One per forklift (Crew every forklift is on)' : null}
                  current={row.current}
                  onSet={(n) => runCommand('setStaffCount', row.shift, role, n)}
                />
              ))}
            </div>
          ))}
          <div className={cx(st.gridRow, st.payRow)} role="row" style={gridColumns(v.roster.length)}>
            <span role="rowheader" className={st.roleCell}>
              Pay/h
            </span>
            {v.roster.map((row) => (
              <span key={row.shift} role="cell" className={cx(st.payCell, row.current && st.current)}>
                {fmtMoney(row.wagePerHour)}
              </span>
            ))}
          </div>
        </div>
        <p className={ps.hint}>
          Hourly pay for a rookie: operator ${STAFF.wagePerHour.operator}, dock checker ${STAFF.wagePerHour.checker}, gate clerk ${STAFF.wagePerHour.clerk}
          {v.floorRoles.includes('sorter') ? `, sorter $${STAFF.wagePerHour.sorter}` : ''} (skilled staff ${SKILL.payRise[1]} more, experts ${SKILL.payRise[2]}). No clerk: a slow
          self-service kiosk; two: a fast lane.{v.floorRoles.includes('sorter')
            ? v.hub
              ? ' Sorters scan the cages in the sort hall and push them to the holding rows; with none on a shift, the cages wait at the chutes and the line backs up to the inbound doors.'
              : ' Sorters scan and label deliveries in the sort lanes; with none on a shift, pallets go into the racks unscanned.'
            : ''}
        </p>
      </Section>

      <OfficeSection v={v.office} team={v.officeTeam} cash={v.cash} />

      <TrainingSection key={v.shift} crews={v.training} current={v.shift} cash={v.cash} centre={v.trainingCentre} />
    </div>
  );
}

/**
 * The site office: who fills its desks and what each role does for the business right now. Nobody until the
 * office is rented (Upgrades → Site); the desks cap the roles together, each role has its own ceiling.
 */
function OfficeSection({ v, team, cash }: { v: OfficeView; team: TrainRow[]; cash: number }) {
  const openUpgrades = () => useUiStore.getState().openTab('upgrades');
  return (
    <Section title="Site office" aside={v.level ? `${v.used} of ${v.desks} desks` : 'not rented'}>
      {v.level === 0 ? (
        <div className={st.officeEmpty}>
          <IconBuilding2 size={18} />
          <p className={ps.hint}>
            The office block by the car park stands empty. Rent it from{' '}
            <button type="button" className={ps.link} onClick={openUpgrades}>
              Upgrades → Site
            </button>
            : its desks take an operations manager, logistics coordinators, accountants, IT technicians and account managers, each with an effect on the whole business.
          </p>
        </div>
      ) : (
        <>
          <div className={st.officeList}>
            {v.rows.map((r) => (
              <div key={r.role} className={st.officeRow}>
                <div className={st.officeHead}>
                  <b>{r.count === 1 ? r.label : r.plural}</b>
                  <Stepper label={`${r.plural} in the office`} value={r.count} max={r.max} locked={null} onSet={(n) => runCommand('setOfficeCount', r.role, n)} />
                </div>
                <span className={st.officeText}>{r.text}</span>
                {team.some((m) => m.role === r.role) ? (
                  <div className={cx(ps.list, st.trainList)}>
                    {team
                      .filter((m) => m.role === r.role)
                      .map((m) => (
                        <TrainRowView key={m.id} r={m} cash={cash} />
                      ))}
                  </div>
                ) : null}
              </div>
            ))}
          </div>
          <p className={ps.hint}>
            Office staff work the day shift at their desks in the office block by the car park and are paid by the hour on site ($
            {STAFF.wagePerHour.accountant} to ${STAFF.wagePerHour.manager} for a rookie); their effect holds all day while they are on the roster. Training one up a
            level makes their work go further: a skilled office worker counts for {OFFICE.skill[1]}, an expert for {OFFICE.skill[2]}.
            {v.used >= v.desks && v.next ? ` Every desk is taken: ${v.next.name} (${fmtMoney(v.next.cost)}, Upgrades) adds more.` : ''}
          </p>
        </>
      )}
    </Section>
  );
}

/** Skill level as three pips: one for a rookie, two skilled, three expert. */
export function SkillPips({ level, label }: { level: number; label: string }) {
  return (
    <span className={st.pips} title={label} role="img" aria-label={label}>
      {[1, 2, 3].map((i) => (
        <span key={i} className={cx(st.pip, i <= level && st[`pip${level}`])} />
      ))}
    </span>
  );
}

function PersonRow({ r }: { r: StaffRow }) {
  return (
    <button
      type="button"
      className={ps.row}
      style={{ gridTemplateColumns: 'auto minmax(0, 1fr) auto' }}
      title={`${r.levelLabel} · ${r.trait}: ${r.traitText}`}
      onClick={() => selectAndFocus({ kind: 'staff', id: r.id })}
    >
      <i className={st.vestDot} style={{ background: r.vest }} aria-hidden />
      <span className={ps.rowName}>
        <span className={st.nameLine}>
          <RoleIcon role={r.role} />
          <span className={st.name}>{r.name}</span>
          <SkillPips level={r.level} label={r.levelLabel} />
          <span className={st.trait}>{r.trait}</span>
          {r.agency ? (
            <span className={st.agency} title="Taken on from an agency for the peak season, at a premium; released when it is over">
              Agency
            </span>
          ) : null}
        </span>
        <span className={ps.rowSub}>{r.activity}</span>
      </span>
      <Chip tone={r.tone}>{r.status}</Chip>
    </button>
  );
}

/** Run a training command and show its result by the pointer. */
function train(e: MouseEvent, run: () => { ok: boolean; message: string }) {
  // the second click of a double-click would train the next level too
  if (e.detail > 1) return;
  const r = run();
  useUiStore.getState().showPing(e.clientX, e.clientY, r.message, r.ok);
  if (!r.ok) audio.play('warning');
}

/** Each shift's crew with their level, trait and experience, and training to the next level. */
function TrainingSection({ crews, current, cash, centre }: { crews: TrainingCrew[]; current: ShiftId; cash: number; centre: number }) {
  const [shift, setShift] = useState<ShiftId>(current);
  const crew = crews.find((c) => c.shift === shift) ?? crews[0]!;
  const affordable = cash >= crew.total;
  const discount = centre >= 1 ? ' (a quarter off with the training centre)' : '';
  return (
    <Section title="Skills and training" aside={`${crew.skilled} skilled · ${crew.experts} expert`}>
      <Segmented value={shift} options={crews.map((c) => ({ value: c.shift, label: c.label }))} onChange={setShift} label="Crew to show" size="sm" />
      <div className={cx(ps.list, st.trainList)}>
        {crew.rows.map((r) => (
          <TrainRowView key={r.id} r={r} cash={cash} />
        ))}
      </div>
      {crew.trainable ? (
        <Button
          block
          size="sm"
          icon={IconGraduationCap}
          variant={affordable ? 'secondary' : 'ghost'}
          disabled={!affordable}
          title={affordable ? undefined : `Need ${fmtMoney(crew.total - cash)} more`}
          onClick={(e) => train(e, () => runCommand('trainShift', shift))}
          className={st.trainAll}
        >
          {`Train the ${crew.label.toLowerCase()} shift up a level · ${fmtMoney(crew.total)}`}
        </Button>
      ) : null}
      <p className={ps.hint}>
        Everyone has a trait of their own and learns on the job: Skilled after {SKILL.xpFor[1]} hours at their post, Expert after {SKILL.xpFor[2]}. Each level works{' '}
        {Math.round((SKILL.pace[1]! - 1) * 100)}% faster than a rookie and is paid ${SKILL.payRise[1]}/h more. Training moves someone up a level at once: {fmtMoney(SKILL.trainCost[1]!)}{' '}
        to Skilled, {fmtMoney(SKILL.trainCost[2]!)} to Expert{discount}.{centre < 1 ? ' The training centre (Upgrades) speeds up learning.' : ''} Cutting a shift keeps its most skilled people.
      </p>
    </Section>
  );
}

function TrainRowView({ r, cash }: { r: TrainRow; cash: number }) {
  const affordable = r.cost !== null && cash >= r.cost;
  return (
    <div className={cx(ps.row, st.trainRow)} title={`${r.trait}: ${r.traitText}`}>
      <i className={st.vestDot} style={{ background: r.vest }} aria-hidden />
      <span className={ps.rowName}>
        <button type="button" className={st.nameButton} onClick={() => selectAndFocus({ kind: 'staff', id: r.id })} aria-label={`${r.name}, ${ROLE_LABEL[r.role].toLowerCase()}`}>
          <span className={st.nameLine}>
            <span className={st.name}>{r.name}</span>
            <SkillPips level={r.level} label={r.levelLabel} />
            <span className={st.trait}>{r.trait}</span>
            {r.agency ? <span className={st.agency}>Agency</span> : null}
          </span>
        </button>
        <span className={st.xpLine}>
          <Progress value={r.progress} size="sm" tone={r.level === 3 ? 'good' : 'info'} label={r.progressText} />
          <span>{r.progressText}</span>
        </span>
      </span>
      {r.cost !== null ? (
        <Button
          size="sm"
          variant={affordable ? 'secondary' : 'ghost'}
          disabled={!affordable}
          title={affordable ? `Train ${r.name.split(' ')[0]} up a level` : `Need ${fmtMoney(r.cost - cash)} more`}
          onClick={(e) => train(e, () => runCommand('trainStaff', r.id))}
        >
          {fmtMoney(r.cost)}
        </Button>
      ) : (
        <Chip tone="good">Expert</Chip>
      )}
    </div>
  );
}

/** A count with − and + buttons; `locked` (a reason) shows the count alone. `current`: the shift on duty now. */
function Stepper({
  label,
  value,
  max,
  locked,
  current,
  onSet,
}: {
  label: string;
  value: number;
  max: number;
  locked: string | null;
  current?: boolean;
  onSet: (n: number) => void;
}) {
  if (locked) {
    return (
      <span role="cell" className={cx(st.stepper, st.locked, current && st.current)} title={locked}>
        <b>{value}</b>
      </span>
    );
  }
  return (
    <span role="cell" className={cx(st.stepper, current && st.current)}>
      <button type="button" aria-label={`Fewer ${label}`} disabled={value <= 0} onClick={() => onSet(value - 1)}>
        <IconMinus size={12} />
      </button>
      <b aria-label={label}>{value}</b>
      <button type="button" aria-label={`More ${label}`} disabled={value >= max} onClick={() => onSet(value + 1)}>
        <IconPlus size={12} />
      </button>
    </span>
  );
}
