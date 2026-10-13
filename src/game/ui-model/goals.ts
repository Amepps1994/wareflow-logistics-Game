/** View model for career goals: the Goals card (the next few to aim for) and the full list. */
import type { GameState, Progress } from '../../types/game';
import { GOAL_CHAPTERS, GOALS, goalFacts, goalStatus, type GoalDef } from '../config/goals';
import { fmtMoney } from '../../utils/format';

export interface GoalRow {
  id: string;
  chapter: GoalDef['chapter'];
  title: string;
  detail: string;
  reward: number;
  done: boolean;
  /** 0..1 towards the target. */
  share: number;
  /** "4 / 10", "$12.4k / $30k", "92% / 95%"; empty for a yes-or-no goal. */
  progress: string;
  /** Already met when a career from before goals first loaded: done, but its reward was never paid. */
  carried: boolean;
}

export interface GoalsView {
  done: number;
  total: number;
  /** Every goal, in order. */
  rows: GoalRow[];
  /** The first few not yet done (what the card shows). */
  next: GoalRow[];
  /** Name of the chapter the first open goal is in (null once all are done). */
  chapter: string | null;
  /** Rewards paid so far (goals carried over from a career before goals paid nothing). */
  earned: number;
  /** How many goals were carried over that way. */
  carried: number;
}

function progressText(g: GoalDef, value: number, target: number): string {
  if (g.format === 'flag') return '';
  if (g.format === 'money') return `${fmtMoney(value, { compact: true })} / ${fmtMoney(target, { compact: true })}`;
  if (g.format === 'percent') return `${Math.floor(value * 100)}% / ${Math.round(target * 100)}%`;
  return `${value.toLocaleString('en-US')} / ${target.toLocaleString('en-US')}`;
}

export function goalsView(states: GameState[], progress: Progress, show = 3): GoalsView {
  const facts = goalFacts(states, progress);
  const met = new Set(progress.goals ?? []);
  const carried = new Set(progress.goalsCarried ?? []);
  const rows: GoalRow[] = GOALS.map((g) => {
    const st = goalStatus(g, facts);
    const done = met.has(g.id);
    return {
      id: g.id,
      chapter: g.chapter,
      title: g.title,
      detail: g.detail,
      reward: g.reward,
      done,
      // whole percent keeps the card from re-rendering on every bit of XP
      share: done ? 1 : st.target > 0 ? Math.round(Math.max(0, Math.min(1, st.value / st.target)) * 100) / 100 : 0,
      progress: done ? '' : progressText(g, st.value, st.target),
      carried: done && carried.has(g.id),
    };
  });
  const open = rows.filter((r) => !r.done);
  return {
    done: rows.length - open.length,
    total: rows.length,
    rows,
    next: open.slice(0, show),
    chapter: open[0] ? GOAL_CHAPTERS[open[0].chapter] : null,
    earned: rows.reduce((a, r) => a + (r.done && !r.carried ? r.reward : 0), 0),
    carried: rows.filter((r) => r.carried).length,
  };
}
