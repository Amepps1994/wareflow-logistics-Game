import type { MouseEvent } from 'react';
import type { UpgradeId } from '../../../types/game';
import { useSim } from '../../../hooks/useSim';
import { runCommand } from '../../../stores/gameStore';
import { useUiStore } from '../../../stores/uiStore';
import { UPGRADES, upgradeCost, type UpgradeDef } from '../../../game/config/upgrades';
import { LEVELS } from '../../../game/config/levels';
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
  const st = useSim((g) => ({ cash: Math.round(g.economy.cash), level: g.progress.level, sig: JSON.stringify(g.upgrades) }));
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
            <UpgradeCard key={u.id} def={u} level={owned[u.id] ?? 0} cash={st.cash} netLevel={st.level} />
          ))}
        </Section>
      ))}
    </div>
  );
}

function UpgradeCard({ def, level, cash, netLevel }: { def: UpgradeDef; level: number; cash: number; netLevel: number }) {
  const maxed = level >= def.maxLevel;
  const locked = netLevel < def.requiresLevel;
  const cost = upgradeCost(def, level);
  const affordable = cash >= cost;
  const Icon = ICONS[def.id];
  const buy = (e: MouseEvent) => {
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
        {def.maxLevel > 1 ? (
          <span className={s.pips} title={`Level ${level} of ${def.maxLevel}`} aria-label={`Level ${level} of ${def.maxLevel}`}>
            {Array.from({ length: def.maxLevel }, (_, i) => (
              <span key={i} className={cx(s.pip, i < level && s.pipOn)} />
            ))}
          </span>
        ) : null}
      </div>
      <div className={s.upgradeBottom}>
        {maxed ? (
          <span className={s.upgradeEffect}>
            <IconCheck size={14} strokeWidth={2.6} /> {def.maxLevel > 1 ? 'Fully upgraded' : 'Installed'}
          </span>
        ) : locked ? (
          <span className={s.lockNote}>
            <IconLock size={13} /> Unlocks at level {def.requiresLevel} · {LEVELS[def.requiresLevel - 1]?.name}
          </span>
        ) : (
          <span className={s.upgradeEffect}>
            <IconTrendingUp size={14} /> {def.effect(level + 1)}
          </span>
        )}
        {maxed || locked ? null : (
          <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <span className={cx(s.price, !affordable && s.priceLow)}>{fmtMoney(cost)}</span>
            <Button size="sm" variant={affordable ? 'primary' : 'secondary'} disabled={!affordable} onClick={buy} title={affordable ? `Buy for ${fmtMoney(cost)}` : `Need ${fmtMoney(cost - cash)} more`}>
              Buy
            </Button>
          </span>
        )}
      </div>
    </article>
  );
}
