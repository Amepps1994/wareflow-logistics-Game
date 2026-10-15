import { useEffect, useState } from 'react';
import { useGameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { levelDef } from '../../game/config/levels';
import { SITES, siteDef } from '../../game/config/sites';
import { SIZES, sizeDef, sizeNames } from '../../game/config/warehouse';
import { UPGRADES } from '../../game/config/upgrades';
import { PRODUCTS } from '../../data/products';
import { tierDef } from '../../game/config/contracts';
import { fmtMoney } from '../../utils/format';
import { Button, cx } from '../ui/primitives';
import { IconSparkles, IconTrendingUp, IconWarehouse, IconX, type IconComponent } from '../ui/icons';
import l from './LeftStack.module.css';
import s from './Milestones.module.css';

interface Milestone {
  key: string;
  icon: IconComponent;
  eyebrow: string;
  title: string;
  lines: string[];
  /** The tab worth opening next, if any. */
  open?: { tab: 'upgrades' | 'staff' | 'contracts'; label: string };
}

/** What a new network level brings: growing a building, a site to open, new upgrades and new kinds of goods. */
function levelMilestone(level: number): Milestone {
  const def = levelDef(level);
  const lines: string[] = [];
  for (const z of SIZES) if (z.requiresLevel === level && z.size > 1) lines.push(`Grow into a ${z.name.toLowerCase()} for ${sizeNames(z.trucks.slice(-1))} (${z.requiresReputation} reputation, ${fmtMoney(z.cost)})`);
  for (const site of SITES) if (site.unlockLevel === level && site.openCost > 0) lines.push(`${site.name} can open (${site.minReputation} reputation, ${fmtMoney(site.openCost)})`);
  const ups = UPGRADES.filter((u) => u.requiresLevel === level).map((u) => u.name.toLowerCase());
  if (ups.length) lines.push(`New upgrades: ${ups.join(' and ')}`);
  const goods = PRODUCTS.filter((p) => p.unlockLevel === level).map((p) => p.name.toLowerCase());
  if (goods.length) lines.push(`Clients for ${goods.join(', ')}`);
  return {
    key: `level:${level}`,
    icon: IconSparkles,
    eyebrow: 'Network level up',
    title: `Level ${level}: ${def.name}`,
    lines,
    open: { tab: 'upgrades', label: 'Open Upgrades' },
  };
}

/** What growing a building brought. */
function growthMilestone(siteId: string, size: number, docks: number): Milestone {
  const def = sizeDef(size);
  return {
    key: `grow:${siteId}:${size}`,
    icon: IconWarehouse,
    eyebrow: 'Warehouse grown',
    title: `${siteDef(siteId).short} is now a ${def.name.toLowerCase()}`,
    lines: [
      `It takes ${sizeNames(def.trucks)} now`,
      `${docks} docks, with ${def.adds.rackFaces} more rack line${def.adds.rackFaces === 1 ? '' : 's'}`,
      `Contract offers up to ${tierDef(def.maxTier).label.toLowerCase()} size`,
      'The new door needs a dock checker on each shift (Staff tab)',
    ],
    open: { tab: 'staff', label: 'Open Staff' },
  };
}

/** A new card mounts near the top of the left column: bring the column back up so it shows whole. Module level, so React calls it once per card. */
const reveal = (el: HTMLElement | null) => {
  el?.parentElement?.scrollTo({ top: 0, behavior: 'smooth' });
};

/**
 * A card at the top of the left column when the company reaches a new network level or a building grows: what it
 * brings, and the tab to go to next. Only news while playing (not what a loaded career had already reached); it
 * waits until closed, one at a time.
 */
export function MilestoneCard() {
  const [queue, setQueue] = useState<Milestone[]>([]);
  useEffect(() => {
    let network = useGameStore.getState().network;
    const snapshot = () => ({ level: network.progress.level, sizes: new Map(network.states.map((st) => [st.siteId, st.building?.size ?? 0])) });
    let seen = snapshot();
    return useGameStore.subscribe((g) => {
      if (g.network !== network) {
        // another career: what it had already reached is not news
        network = g.network;
        seen = snapshot();
        setQueue([]);
        return;
      }
      const now = snapshot();
      const news: Milestone[] = [];
      if (now.level > seen.level) for (let l = seen.level + 1; l <= now.level; l++) news.push(levelMilestone(l));
      for (const [id, size] of now.sizes) {
        const before = seen.sizes.get(id);
        // a site opened since is not a growth
        if (before !== undefined && before > 0 && size > before) {
          const st = network.states.find((x) => x.siteId === id);
          news.push(growthMilestone(id, size, st ? Object.keys(st.docks).length : 0));
        }
      }
      seen = now;
      if (news.length) setQueue((q) => [...q, ...news.filter((m) => !q.some((x) => x.key === m.key))]);
    });
  }, []);
  const m = queue[0];
  if (!m) return null;
  const close = () => setQueue((q) => q.slice(1));
  const go = () => {
    if (m.open) useUiStore.getState().openTab(m.open.tab);
    close();
  };
  return (
    <section key={m.key} ref={reveal} className={cx(l.card, s.card)} role="status" aria-live="polite" aria-label={m.title}>
      <div className={s.glow} aria-hidden />
      <header className={s.head}>
        <span className={s.badge}>
          <m.icon size={18} />
        </span>
        <span className={s.eyebrow}>{m.eyebrow}</span>
        <button type="button" className={s.close} aria-label="Close" title="Close" onClick={close}>
          <IconX size={14} />
        </button>
      </header>
      <h2 className={s.title}>{m.title}</h2>
      {m.lines.length ? (
        <ul className={s.lines}>
          {m.lines.map((l) => (
            <li key={l}>
              <IconTrendingUp size={14} />
              <span>{l}</span>
            </li>
          ))}
        </ul>
      ) : null}
      <footer className={s.actions}>
        {m.open ? (
          <Button size="sm" variant="primary" onClick={go}>
            {m.open.label}
          </Button>
        ) : null}
        <Button size="sm" variant="ghost" onClick={close}>
          Continue
        </Button>
        {queue.length > 1 ? <span className={s.more}>+{queue.length - 1} more</span> : null}
      </footer>
    </section>
  );
}
