import type { MouseEvent } from 'react';
import type { UpgradeId } from '../../../types/game';
import { useSim } from '../../../hooks/useSim';
import { runCommand } from '../../../stores/gameStore';
import { useUiStore } from '../../../stores/uiStore';
import { UPGRADES, upgradeCost, type UpgradeDef } from '../../../game/config/upgrades';
import { upgradeEffectText, upgradeLimit } from '../../../game/config/sites';
import { cashBlocker, levelBlocker } from '../../../game/ui-model/blockers';
import { fmtMoney } from '../../../utils/format';
import { Button, IconTile, Section, cx } from '../../ui/primitives';
import {
  IconWarehouse,
  IconBoxes,
  IconScanLine,
  IconRoute,
  IconBatteryCharging,
  IconCpu,
  IconSnowflake,
  IconForklift,
  IconGauge,
  IconBatteryFull,
  IconTruck,
  IconLock,
  IconTrendingUp,
  IconCheck,
  IconGraduationCap,
  type IconComponent,
} from '../../ui/icons';
import { audio } from '../../../game/audio/audioService';
import { panelStyles as s } from './common';

const ICONS: Record<UpgradeId, IconComponent> = {
  extraDock: IconWarehouse,
  expandedStorage: IconBoxes,
  automatedSorting: IconScanLine,
  improvedYard: IconRoute,
  fastCharger: IconBatteryCharging,
  opsSoftware: IconCpu,
  coldRoom: IconSnowflake,
  buyForklift: IconForklift,
  forkliftSpeed: IconGauge,
  forkliftBattery: IconBatteryFull,
  yardTractor: IconTruck,
  trainingCentre: IconGraduationCap,
};

/** Upgrade shop. Every purchase changes simulation variables or the site layout. */
export function UpgradesPanel() {
  const st = useSim((g) => ({ cash: Math.round(g.economy.cash), level: g.progress.level, siteId: g.siteId, sig: JSON.stringify(g.upgrades) }));
  const owned = JSON.parse(st.sig) as Partial<Record<UpgradeId, number>>;
  const groups: { title: string; items: UpgradeDef[] }[] = [
    { title: 'Warehouse', items: UPGRADES.filter((u) => u.category === 'warehouse') },
    { title: 'Fleet', items: UPGRADES.filter((u) => u.category === 'fleet') },
    { title: 'Staff', items: UPGRADES.filter((u) => u.category === 'staff') },
  ];
  return (
    <div className={s.view}>
      <div className={s.money} style={{ marginTop: 2 }}>
        <span className={s.tileLabel}>Available cash</span>
        <span className={s.moneyValue}>{fmtMoney(st.cash)}</span>
        <span className={s.tileSub}>Upgrades take effect immediately and are kept in your save.</span>
      </div>
      {groups.map((g) => (
        <Section key={g.title} title={g.title} className={s.block}>
          {g.items.map((u) => (
            <UpgradeCard key={u.id} def={u} level={owned[u.id] ?? 0} cash={st.cash} netLevel={st.level} siteId={st.siteId} />
          ))}
        </Section>
      ))}
    </div>
  );
}

function UpgradeCard({ def, level, cash, netLevel, siteId }: { def: UpgradeDef; level: number; cash: number; netLevel: number; siteId: string }) {
  // the building caps what it can take: Riverside fits one more dock, Eastport's cold room is already there
  const limit = upgradeLimit(def, siteId);
  const builtIn = limit === 0;
  const maxed = level >= limit;
  const locked = netLevel < def.requiresLevel;
  const cost = upgradeCost(def, level);
  const affordable = cash >= cost;
  const Icon = ICONS[def.id];
  const buy = (e: MouseEvent) => {
    // the second click of a double-click would buy the next level too
    if (e.detail > 1) return;
    const r = runCommand('purchaseUpgrade', def.id);
    const ui = useUiStore.getState();
    ui.showPing(e.clientX, e.clientY, r.ok ? `${def.name} purchased` : r.message, r.ok);
    if (!r.ok) audio.play('warning');
  };
  return (
    <article className={cx(s.upgrade, maxed && s.upgradeMaxed, locked && s.upgradeLocked)} aria-label={def.name}>
      <div className={s.upgradeTop}>
        <IconTile icon={Icon} tone={maxed ? 'good' : locked ? 'neutral' : 'info'} size="md" />
        <div>
          <div className={s.upgradeName}>{def.name}</div>
          <div className={s.upgradeDesc}>{def.description}</div>
        </div>
        {limit > 1 ? (
          <span className={s.pips} title={`Level ${level} of ${limit}`} aria-label={`Level ${level} of ${limit}`}>
            {Array.from({ length: limit }, (_, i) => (
              <span key={i} className={cx(s.pip, i < level && s.pipOn)} />
            ))}
          </span>
        ) : null}
      </div>
      <div className={s.upgradeBottom}>
        {builtIn ? (
          <span className={s.upgradeEffect}>
            <IconCheck size={14} strokeWidth={2.6} /> Built into this site
          </span>
        ) : maxed ? (
          <span className={s.upgradeEffect}>
            <IconCheck size={14} strokeWidth={2.6} /> {limit > 1 ? 'Fully upgraded' : 'Installed'}
          </span>
        ) : locked ? (
          <span className={s.lockNote}>
            <IconLock size={13} /> {levelBlocker(netLevel, def.requiresLevel)}
          </span>
        ) : (
          <span className={s.upgradeEffect}>
            <IconTrendingUp size={14} /> {upgradeEffectText(def, level + 1, siteId)}
          </span>
        )}
        {maxed || locked ? null : (
          <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <span className={cx(s.price, !affordable && s.priceLow)}>{fmtMoney(cost)}</span>
            <Button size="sm" variant={affordable ? 'primary' : 'secondary'} disabled={!affordable} onClick={buy} title={cashBlocker(cash, cost, def.name) ?? `Buy for ${fmtMoney(cost)}`}>
              Buy
            </Button>
          </span>
        )}
      </div>
    </article>
  );
}
