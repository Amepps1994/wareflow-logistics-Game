import { useRef, type RefObject } from 'react';
import { deepEqual, useNetwork, useSim } from '../../hooks/useSim';
import { useFocusTrap } from '../../hooks/useFocusTrap';
import { useUiStore } from '../../stores/uiStore';
import { goalsView, type GoalRow } from '../../game/ui-model/goals';
import { GOAL_CHAPTERS } from '../../game/config/goals';
import { fmtMoney } from '../../utils/format';
import { Progress, cx } from '../ui/primitives';
import { IconChevronDown, IconCircleCheck, IconTarget, IconX } from '../ui/icons';
import l from './LeftStack.module.css';
import o from './Overlays.module.css';
import s from './Goals.module.css';

const openGoals = () => useUiStore.getState().setOverlay('goals');

/** Left column: the next few career goals and how close each is. Hidden during the tutorial and once every goal is done. */
export function GoalsCard() {
  const tutorial = useSim((st) => st.tutorial.active);
  const collapsed = useUiStore((u) => u.settings.goalsCollapsed);
  const v = useNetwork((n) => goalsView(n.states, n.progress), deepEqual);
  if (tutorial || !v.next.length) return null;
  const toggle = () => useUiStore.getState().updateSettings({ goalsCollapsed: !collapsed });
  return (
    <section className={cx(l.card, s.card)} data-hud="goals" aria-label="Goals">
      <header className={l.cardHead}>
        <span className={cx(l.badge, s.badge)}>
          <IconTarget size={15} />
        </span>
        <button type="button" className={s.headText} onClick={openGoals} title="See every goal (G)">
          Goals · {v.done} of {v.total}
          <span>{v.chapter}</span>
        </button>
        <button type="button" className={cx(l.close, s.chevron, collapsed && s.chevronUp)} aria-expanded={!collapsed} aria-label={collapsed ? 'Show goals' : 'Hide goals'} title={collapsed ? 'Show goals' : 'Hide goals'} onClick={toggle}>
          <IconChevronDown size={14} />
        </button>
      </header>
      {collapsed ? (
        <p className={s.nextLine}>Next: {v.next[0]!.title}</p>
      ) : (
        <>
          <ul className={s.list}>
            {v.next.map((g, i) => (
              <GoalItem key={g.id} g={g} detail={i === 0} />
            ))}
          </ul>
          <button type="button" className={l.link} onClick={openGoals}>
            All goals
          </button>
        </>
      )}
    </section>
  );
}

function GoalItem({ g, detail }: { g: GoalRow; detail: boolean }) {
  return (
    <li className={s.item}>
      <span className={s.itemHead}>
        <strong>{g.title}</strong>
        <span className={s.reward}>{fmtMoney(g.reward, { sign: true })}</span>
      </span>
      {detail ? <span className={s.detail}>{g.detail}</span> : null}
      {g.progress ? (
        <span className={s.meter}>
          <Progress value={g.share} tone="info" size="sm" label={`${g.title}: progress`} />
          <span>{g.progress}</span>
        </span>
      ) : null}
    </li>
  );
}

/** Every goal by chapter, done or not (the G key, the Goals card, the account menu). */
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
                  <li key={g.id} className={cx(s.row, g.done && s.rowDone)}>
                    <span className={s.mark} role="img" aria-label={g.done ? 'Done' : 'Not done yet'}>
                      {g.done ? <IconCircleCheck size={17} /> : <span className={s.ring} />}
                    </span>
                    <span className={s.rowText}>
                      <strong>{g.title}</strong>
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
      </div>
    </div>
  );
}
