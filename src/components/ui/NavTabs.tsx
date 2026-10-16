import { useSim, useNetwork, deepEqual } from '../../hooks/useSim';
import { shownPage, useUiStore, type RightTab } from '../../stores/uiStore';
import { UPGRADES, upgradeCost } from '../../game/config/upgrades';
import { upgradeLimit } from '../../game/config/sites';
import { levelDef, LEVELS } from '../../game/config/levels';
import { sizeDef, siteSize } from '../../game/config/warehouse';
import { TUTORIAL_STEP } from '../../game/config/tutorial';
import { uncrewedForklifts } from '../../game/systems/staffSystem';
import { inventoryRows } from '../../game/ui-model/views';
import { goalsView } from '../../game/ui-model/goals';
import { fmtInt } from '../../utils/format';
import { cx } from './primitives';
import { IconBoxes, IconChartColumn, IconHandshake, IconLayoutDashboard, IconSparkles, IconStar, IconTarget, IconUsers, IconWarehouse, type IconComponent } from './icons';
import s from './NavTabs.module.css';

interface TabDef {
  id: RightTab | 'goals';
  label: string;
  icon: IconComponent;
  /** What the tab holds, for the tooltip. */
  hint: string;
}

const TABS: TabDef[] = [
  { id: 'overview', label: 'Overview', icon: IconLayoutDashboard, hint: 'The dashboard: the site’s key numbers, what needs attention, today’s target, docks, forklifts and trucks, shipment tracking and your next goals' },
  { id: 'contracts', label: 'Contracts', icon: IconHandshake, hint: 'Your clients and new contract offers' },
  { id: 'stock', label: 'Stock', icon: IconBoxes, hint: 'What is in the racks, what is low, and where pallets are stored' },
  { id: 'staff', label: 'Staff', icon: IconUsers, hint: 'Operators, dock checkers, gate clerks and sorters on each shift, and the site office' },
  { id: 'upgrades', label: 'Upgrades', icon: IconSparkles, hint: 'Grow the warehouse, build the sorting area, rent the site office, buy forklifts, docks and racks' },
  { id: 'performance', label: 'Performance', icon: IconChartColumn, hint: 'Money, on-time record and where time went' },
  { id: 'goals', label: 'Goals', icon: IconTarget, hint: 'Career goals and their rewards (G)' },
];

/** The tab the guided shift is asking the player to open, if any. */
const COACH: Partial<Record<number, RightTab>> = {
  [TUTORIAL_STEP.stock]: 'stock',
  [TUTORIAL_STEP.staff]: 'staff',
  [TUTORIAL_STEP.upgrades]: 'upgrades',
  [TUTORIAL_STEP.contracts]: 'contracts',
};

/**
 * The tabs along the top of the screen, under the top bar: each opens its
 * page in the operations panel on the right (Goals opens the goals list), and
 * a second click closes it again, with a count where something waits for the
 * player. On the right, the company's level, reputation and building size,
 * and how far it is to the next level.
 */
export function NavTabs() {
  // a tab reads as open while its page is what the operations panel shows
  const shown = useUiStore(shownPage);
  const goalsOpen = useUiStore((u) => u.overlay === 'goals');
  const badges = useSim(
    (st) => ({
      // upgrades the player could buy right now, within what this site's building can take
      upgrades: UPGRADES.filter((u) => (st.upgrades[u.id] ?? 0) < upgradeLimit(u, st) && st.progress.level >= u.requiresLevel && st.economy.cash >= upgradeCost(u, st.upgrades[u.id] ?? 0)).length,
      staff: uncrewedForklifts(st).length,
      offers: st.contracts.offers.length,
      unhappy: Object.values(st.contracts.active).filter((c) => c.warnedAt >= 0).length,
      lowStock: inventoryRows(st).filter((r) => r.active && (r.tone === 'bad' || r.tone === 'warn')).length,
      coach: st.tutorial.active ? (COACH[st.tutorial.step] ?? null) : null,
    }),
    deepEqual,
  );
  const goals = useNetwork((n) => {
    const v = goalsView(n.states, n.progress);
    return { done: v.done, total: v.total };
  }, deepEqual);

  const badge = (id: TabDef['id']): { n: number; alarm?: boolean } | null => {
    switch (id) {
      case 'contracts':
        return badges.offers + badges.unhappy ? { n: badges.offers + badges.unhappy, alarm: badges.unhappy > 0 } : null;
      case 'stock':
        return badges.lowStock ? { n: badges.lowStock, alarm: true } : null;
      case 'staff':
        return badges.staff ? { n: badges.staff, alarm: true } : null;
      case 'upgrades':
        return badges.upgrades ? { n: badges.upgrades } : null;
      default:
        return null;
    }
  };

  const open = (id: TabDef['id']) => {
    const ui = useUiStore.getState();
    if (id === 'goals') ui.setOverlay(goalsOpen ? 'none' : 'goals');
    else if (shown === id && !goalsOpen) ui.closePage();
    else ui.openTab(id);
  };

  return (
    <nav className={s.nav} aria-label="Game sections">
      <div className={s.tabs} role="tablist" aria-label="Operations views">
        {TABS.map((t) => {
          const on = t.id === 'goals' ? goalsOpen : shown === t.id && !goalsOpen;
          const b = badge(t.id);
          const coach = badges.coach === t.id && !on;
          return (
            <button
              key={t.id}
              type="button"
              role="tab"
              aria-selected={on}
              aria-label={b ? `${t.label} (${b.n})` : t.label}
              title={t.hint}
              className={cx(s.tab, on && s.on, coach && s.coach)}
              data-tab={t.id}
              onClick={() => open(t.id)}
            >
              <t.icon size={16} />
              <span className={s.label}>{t.label}</span>
              {t.id === 'goals' ? (
                <span className={s.count}>
                  {goals.done}/{goals.total}
                </span>
              ) : b ? (
                <span className={cx(s.badge, b.alarm && s.alarm)}>{b.n}</span>
              ) : null}
            </button>
          );
        })}
      </div>
      <CareerTracker />
    </nav>
  );
}

/** Level, XP to the next level, reputation and the building's size, at the right of the tab strip. A click opens the goals. */
function CareerTracker() {
  const v = useSim(
    (st) => {
      const level = st.progress.level;
      const next = LEVELS.find((l) => l.level === level + 1);
      const from = levelDef(level).xp;
      return {
        level,
        name: levelDef(level).name,
        xp: Math.floor(st.progress.xp),
        next: next ? next.xp : null,
        share: next ? Math.max(0, Math.min(1, (st.progress.xp - from) / (next.xp - from))) : 1,
        rep: Math.floor(st.reputation),
        size: sizeDef(siteSize(st)).name,
        legacy: !st.building,
      };
    },
    deepEqual,
  );
  return (
    <button type="button" className={s.tracker} onClick={() => useUiStore.getState().setOverlay('goals')} title="Network level, reputation and building size. Click for your goals.">
      <span className={s.level}>
        <b>Level {v.level}</b>
        <span className={s.levelName}>{v.name}</span>
      </span>
      <span className={s.xp} aria-label={v.next ? `${fmtInt(v.xp)} of ${fmtInt(v.next)} XP` : 'Top level'}>
        <span className={s.xpBar}>
          <span style={{ transform: `scaleX(${v.share})` }} />
        </span>
        <span className={s.xpText}>{v.next ? `${fmtInt(v.xp)} / ${fmtInt(v.next)} XP` : 'Top level'}</span>
      </span>
      <span className={s.rep} title="Reputation settles a little above your on-time share: late or short loads, trucks queued on the road and damaged goods cost it (the Performance tab shows what moved it today). Growing the warehouse and opening sites need it.">
        <IconStar size={14} /> {v.rep}
      </span>
      {v.legacy ? null : (
        <span className={s.size}>
          <IconWarehouse size={14} /> {v.size}
        </span>
      )}
    </button>
  );
}
