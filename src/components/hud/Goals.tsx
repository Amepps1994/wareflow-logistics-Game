import { useRef, type RefObject } from 'react';
import { deepEqual, useNetwork, useSim } from '../../hooks/useSim';
import { useFocusTrap } from '../../hooks/useFocusTrap';
import { useUiStore } from '../../stores/uiStore';
import { goalsView, type GoalRow, type GoalState } from '../../game/ui-model/goals';
import { achievementsView } from '../../game/ui-model/achievements';
import { GOAL_CHAPTERS } from '../../game/config/goals';
import { fmtMoney } from '../../utils/format';
import { Progress, Section, cx } from '../ui/primitives';
import { IconAward, IconCircleCheck, IconLock, IconTarget, IconX } from '../ui/icons';
import { panelStyles as p } from './panels/common';
import o from './Overlays.module.css';
import s from './Goals.module.css';

const openGoals = () => useUiStore.getState().setOverlay('goals');

/** The state word at the end of a row's title line (nothing for a goal that is simply there to be worked on). */
const STATE_WORD: Record<GoalState, string> = { done: 'Done', active: 'Active', available: '', locked: 'Locked' };
const STATE_NAME: Record<GoalState, string> = { done: 'Done', active: 'Active', available: 'Available', locked: 'Locked' };

/** The Overview page's last section: the next few career goals and how close each is. Hidden during the tutorial and once every goal is done. */
export function GoalsSection() {
  const tutorial = useSim((st) => st.tutorial.active);
  const v = useNetwork((n) => goalsView(n.states, n.progress), deepEqual);
  if (tutorial || !v.next.length) return null;
  return (
    <Section
      title={
        <span className={s.sectionTitle}>
          <IconTarget size={14} /> Goals
        </span>
      }
      aside={
        <button type="button" className={s.sectionAside} onClick={openGoals} title="See every goal (G)">
          {v.done} of {v.total} · {v.chapter}
        </button>
      }
    >
      <ul className={s.list}>
        {v.next.map((g, i) => (
          <GoalItem key={g.id} g={g} detail={i === 0} />
        ))}
      </ul>
      <button type="button" className={cx(p.link, s.allGoals)} onClick={openGoals}>
        All goals
      </button>
    </Section>
  );
}

/** One card row: title and reward, the detail on the first row, and for a locked goal the reason in its place (or what the reward waits for). */
function GoalItem({ g, detail }: { g: GoalRow; detail: boolean }) {
  const locked = g.state === 'locked';
  return (
    <li className={cx(s.item, locked && s.itemLocked)}>
      <span className={s.itemHead}>
        <strong>{g.title}</strong>
        <span className={s.reward}>{fmtMoney(g.reward, { sign: true })}</span>
      </span>
      {locked ? (
        <span className={s.reason}>
          <IconLock size={13} aria-label="Locked" />
          {g.reason}
        </span>
      ) : g.note ? (
        <span className={s.reason}>{g.note}</span>
      ) : detail ? (
        <span className={s.detail}>{g.detail}</span>
      ) : null}
      {g.progress ? (
        <span className={s.meter}>
          <Progress value={g.share} tone="info" size="sm" label={`${g.title}: progress`} />
          <span>{g.progress}</span>
        </span>
      ) : null}
    </li>
  );
}

/** Every goal by chapter, done or not (the G key, the Goals tab, the Overview page's goals, the account menu). */
export function GoalsOverlay() {
  const open = useUiStore((u) => u.overlay === 'goals');
  const ref = useRef<HTMLDivElement>(null);
  useFocusTrap(ref, open);
  if (!open) return null;
  return <GoalsDialog dialogRef={ref} />;
}

function GoalsDialog({ dialogRef }: { dialogRef: RefObject<HTMLDivElement | null> }) {
  const v = useNetwork((n) => goalsView(n.states, n.progress), deepEqual);
  const close = () => useUiStore.getState().setOverlay('none');
  return (
    <div className={o.backdrop} onPointerDown={(e) => e.target === e.currentTarget && close()}>
      <div ref={dialogRef} className={cx(o.dialog, s.dialog)} role="dialog" aria-modal="true" aria-labelledby="wf-goals-title" tabIndex={-1}
        onKeyDown={(e) => {
          if (e.key === 'Escape') {
            e.preventDefault();
            close();
          }
        }}
      >
        <header className={o.head}>
          <h2 id="wf-goals-title">Goals</h2>
          <button type="button" className={o.close} aria-label="Close goals" onClick={close}>
            <IconX size={16} />
          </button>
        </header>
        <p className={s.summary}>
          {v.done} of {v.total} done{v.earned ? `, ${fmtMoney(v.earned)} earned` : ''}. Each pays its reward to the company the moment it is met, at any site.
          {v.carried ? ` ${v.carried === 1 ? 'One goal was' : `${v.carried}\u00a0goals were`} already met when this career first loaded with goals, so ${v.carried === 1 ? 'it counts' : 'they count'} as done without a reward.` : ''}
        </p>
        {GOAL_CHAPTERS.map((name, chapter) => (
          <section key={name} className={s.chapter}>
            <h3>{name}</h3>
            <ul>
              {v.rows
                .filter((g) => g.chapter === chapter)
                .map((g) => (
                  <li key={g.id} className={cx(s.row, g.done && s.rowDone, g.state === 'locked' && s.rowLocked)}>
                    <GoalMark state={g.state} />
                    <span className={s.rowText}>
                      <span className={s.rowTitle}>
                        <strong>{g.title}</strong>
                        {STATE_WORD[g.state] ? <span className={s.stateWord}>{STATE_WORD[g.state]}</span> : null}
                      </span>
                      {g.reason || g.note ? <span className={s.reason}>{g.reason ?? g.note}</span> : null}
                      <span>{g.detail}</span>
                      {g.progress ? (
                        <span className={s.meter}>
                          <Progress value={g.share} tone="info" size="sm" label={`${g.title}: progress`} />
                          <span>{g.progress}</span>
                        </span>
                      ) : null}
                    </span>
                    <span className={s.reward} title={g.carried ? 'Met before this career had goals, so no reward was paid' : undefined}>
                      {g.carried ? 'No reward' : fmtMoney(g.reward, { sign: true })}
                    </span>
                  </li>
                ))}
            </ul>
          </section>
        ))}
        <AchievementsList />
      </div>
    </div>
  );
}

/** The achievements under the goals: three groups, each earned one with its day, a hidden one unnamed until it is. */
function AchievementsList() {
  const v = useNetwork((n) => achievementsView(n.states, n.progress), deepEqual);
  return (
    <>
      <header className={cx(o.head, s.achHead)}>
        <h2 id="wf-achievements-title">
          <IconAward size={18} /> Achievements
        </h2>
      </header>
      <p className={s.summary}>
        {v.done} of {v.total} earned.{' '}
        {v.barred ? 'This career has used the developer tools, so it earns no more.' : 'Each is earned once, for the company, and a Steam copy will unlock the same ones there.'}
      </p>
      {v.groups.map((g) => (
        <section key={g.group} className={s.chapter} aria-labelledby={`wf-ach-${g.group}`}>
          <h3 id={`wf-ach-${g.group}`}>{g.label}</h3>
          <ul>
            {g.rows.map((a) => (
              <li key={a.id} className={cx(s.row, a.done && s.rowDone, a.hidden && s.rowLocked)}>
                <span className={s.mark} role="img" aria-label={a.done ? 'Earned' : 'Not yet'}>
                  {a.done ? <IconCircleCheck size={17} /> : <span className={s.ring} />}
                </span>
                <span className={s.rowText}>
                  <span className={s.rowTitle}>
                    <strong>{a.title}</strong>
                  </span>
                  <span>{a.detail}</span>
                </span>
                <span className={s.reward}>{a.day !== null ? `Day ${a.day}` : ''}</span>
              </li>
            ))}
          </ul>
        </section>
      ))}
    </>
  );
}

/** The mark at the start of a dialog row: a check when done, a lock when locked, a ring otherwise (filled centre while there is progress). */
function GoalMark({ state }: { state: GoalState }) {
  return (
    <span className={s.mark} role="img" aria-label={STATE_NAME[state]}>
      {state === 'done' ? <IconCircleCheck size={17} /> : state === 'locked' ? <IconLock size={15} /> : <span className={cx(s.ring, state === 'active' && s.ringActive)} />}
    </span>
  );
}
