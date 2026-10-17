/** The achievements as the Goals dialog lists them: earned with the day, or still to earn (a hidden one unnamed). Pure. */
import type { GameState, Progress } from '../../types/game';
import { ACHIEVEMENTS, ACHIEVEMENT_GROUPS, achievementFacts, type AchievementGroup } from '../config/achievements';

export interface AchievementRow {
  id: string;
  group: AchievementGroup;
  title: string;
  detail: string;
  done: boolean;
  /** Game day it was earned, or null. */
  day: number | null;
  hidden: boolean;
}

export interface AchievementsView {
  done: number;
  total: number;
  groups: { group: AchievementGroup; label: string; rows: AchievementRow[] }[];
  /** The career has used the developer tools, so it earns none. */
  barred: boolean;
}

export function achievementsView(states: GameState[], progress: Progress): AchievementsView {
  const earned = new Map((progress.achievements ?? []).map((a) => [a.id, a.day]));
  // what is met but not yet announced (the next check will) reads as done too
  const facts = achievementFacts(states, progress);
  const rows: AchievementRow[] = ACHIEVEMENTS.map((a) => {
    const day = earned.get(a.id);
    const done = day !== undefined || (!progress.devToolsUsed && a.done(facts));
    const hidden = !!a.hidden && !done;
    return { id: a.id, group: a.group, title: hidden ? 'A hidden achievement' : a.title, detail: hidden ? 'Keep playing.' : a.detail, done, day: day ?? null, hidden };
  });
  return {
    done: rows.filter((r) => r.done).length,
    total: rows.length,
    groups: (Object.keys(ACHIEVEMENT_GROUPS) as AchievementGroup[]).map((group) => ({ group, label: ACHIEVEMENT_GROUPS[group], rows: rows.filter((r) => r.group === group) })),
    barred: progress.devToolsUsed,
  };
}
