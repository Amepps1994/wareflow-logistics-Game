import type { MouseEvent } from 'react';
import type { BuildingState, UpgradeId } from '../../../types/game';
import { useSim, deepEqual } from '../../../hooks/useSim';
import { runCommand, useGameStore } from '../../../stores/gameStore';
import { useUiStore } from '../../../stores/uiStore';
import { UPGRADES, upgradeCost, type UpgradeDef } from '../../../game/config/upgrades';
import { effectiveFixtures, needsBiggerSize, sizeForNextLevel, upgradeEffectText, upgradeLimit, type SiteId } from '../../../game/config/sites';
import { SIZES, growBlocker, nextSize, sizeNames, siteSize, type SizedSite } from '../../../game/config/warehouse';
import { cashBlocker, levelBlocker } from '../../../game/ui-model/blockers';
import { queueEase, upgradeChanges, upgradeImpact } from '../../../game/ui-model/upgradeImpact';
import { capacityForecast, upgradeModelled } from '../../../game/systems/capacityForecast';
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
  IconCircleCheck,
  IconArrowUp,
  IconBuilding2,
  IconArrowDownUp,
  IconSquareParking,
  IconCoffee,
  IconShieldCheck,
  IconHardHat,
  type IconComponent,
} from '../../ui/icons';
import { audio } from '../../../game/audio/audioService';
import { panelStyles as s } from './common';

const ICONS: Record<UpgradeId, IconComponent> = {
  extraDock: IconWarehouse,
  inboundDock: IconArrowDownUp,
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
  siteOffice: IconBuilding2,
  sortingArea: IconArrowDownUp,
  carPark: IconSquareParking,
  breakroom: IconCoffee,
  pedestrianBarriers: IconShieldCheck,
  safetyTraining: IconHardHat,
};

/** Upgrade shop: the warehouse's size first, then the upgrades. Every purchase changes simulation variables or the site layout. */
export function UpgradesPanel() {
  // (the whole building record: its size, and whether it came with the sort hall or is a parcel hub, which decide what is offered)
  const st = useSim((g) => ({ cash: Math.round(g.economy.cash), level: g.progress.level, siteId: g.siteId, sig: JSON.stringify(g.upgrades), building: g.building ? JSON.stringify(g.building) : '' }));
  const owned = JSON.parse(st.sig) as Partial<Record<UpgradeId, number>>;
  const site: SizedSite = { siteId: st.siteId, upgrades: owned, building: st.building ? (JSON.parse(st.building) as BuildingState) : null };
  const groups: { title: string; items: UpgradeDef[] }[] = [
    { title: 'Warehouse', items: UPGRADES.filter((u) => u.category === 'warehouse') },
    { title: 'Site', items: UPGRADES.filter((u) => u.category === 'site') },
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
      <WarehouseSizeCard />
      {groups.map((g) => (
        <Section key={g.title} title={g.title} className={s.block}>
          {g.items.map((u) => (
            <UpgradeCard key={u.id} def={u} level={owned[u.id] ?? 0} cash={st.cash} netLevel={st.level} site={site} />
          ))}
        </Section>
      ))}
    </div>
  );
}

function UpgradeCard({ def, level, cash, netLevel, site }: { def: UpgradeDef; level: number; cash: number; netLevel: number; site: SizedSite }) {
  // the building caps what it can take: a small unit has room for no more docks, Eastport's cold room is already there
  const limit = upgradeLimit(def, site);
  // full at this size, but a bigger building would have room (a staged upgrade names the size its next stage needs)
  const needsSize = needsBiggerSize(def, site);
  const sizeNeeded = needsSize ? sizeForNextLevel(def, site) : null;
  const builtIn = limit === 0 && !needsSize;
  const maxed = level >= limit;
  const locked = netLevel < def.requiresLevel;
  const cost = upgradeCost(def, level);
  const affordable = cash >= cost;
  const Icon = ICONS[def.id];
  // what it would change (the Contracts tab's capacity forecast) and whether it goes at today's hold-ups
  const impact = useSim((g) => (maxed || locked || needsSize || builtIn ? null : upgradeImpact(g, def.id)));
  const buy = (e: MouseEvent) => {
    // the second click of a double-click would buy the next level too
    if (e.detail > 1) return;
    const before = impact?.load ?? '';
    // what the forecast expects it to ease, for the day report's look at the next full day
    const game = useGameStore.getState();
    const st = game.sim.state;
    const now = upgradeModelled(def.id) ? capacityForecast(st) : null;
    const then = now ? capacityForecast(st, { upgrade: def.id }) : null;
    const expects = now && then ? upgradeChanges(now, then) : [];
    // and the door wait it should shorten (another dock), which is not a share of capacity
    const waits = now && then ? queueEase(now, then) : '';
    const r = runCommand('purchaseUpgrade', def.id);
    const ui = useUiStore.getState();
    if (r.ok && expects.length) ui.noteDecision({ session: game.session, siteId: st.siteId as SiteId, upgrade: def.id, name: def.name, day: st.day, expects, ...(waits ? { waits } : {}) });
    // the confirmation says what changed, where the capacity forecast covers it ("Forklifts 72% → about 63%")
    const moved = /^At the busiest hour: (.+?) \(estimate\)\./.exec(before)?.[1] ?? '';
    const change = r.ok && moved.includes('→') ? `: ${moved}` : '';
    ui.showPing(e.clientX, e.clientY, r.ok ? `${def.name} purchased${change}` : r.message, r.ok);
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
      {impact && (impact.load || impact.fit) ? (
        <p className={s.upgradeImpact}>
          {impact.load ? <span className={impact.loadTone === 'bad' ? s.badText : impact.loadTone === 'warn' ? s.warnText : undefined}>{impact.load}</span> : null}
          {impact.fit ? <span className={impact.fitTone === 'warn' ? s.warnText : impact.fitTone === 'good' ? s.goodText : undefined}>{impact.fit}</span> : null}
        </p>
      ) : null}
      <div className={s.upgradeBottom}>
        {needsSize ? (
          <span className={s.lockNote}>
            <IconLock size={13} />{' '}
            {sizeNeeded
              ? `${def.levelNames?.[level] ?? 'The next stage'} needs a ${sizeNeeded.name.toLowerCase()}: grow the building first`
              : level > 0
                ? 'Full for now: grow the warehouse for more room'
                : 'No room yet: grow the warehouse first'}
          </span>
        ) : builtIn ? (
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
            <IconTrendingUp size={14} /> {upgradeEffectText(def, level + 1, site)}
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

/**
 * The building's size: what it is now and which trucks it takes, the three sizes in a row, and what growing to the
 * next one builds, needs (network level, reputation) and costs. A site from before sizes already takes every truck.
 */
function WarehouseSizeCard() {
  const v = useSim((g) => {
    const next = nextSize(g);
    const fx = effectiveFixtures(g);
    return {
      legacy: !g.building,
      size: siteSize(g),
      docks: fx.docks,
      inDocks: fx.inDocks ?? 0,
      racks: fx.rackFaces,
      cash: Math.round(g.economy.cash),
      level: g.progress.level,
      rep: Math.floor(g.reputation),
      next: next ? { name: next.name, size: next.size, cost: next.cost, level: next.requiresLevel, rep: next.requiresReputation, newTrucks: sizeNames(next.trucks.slice(-1)), adds: next.adds, hubAdds: next.hub.adds, blurb: next.blurb } : null,
      blocker: growBlocker(g, g.progress.level, g.reputation),
    };
  }, deepEqual);
  const current = SIZES[v.size - 1]!;
  const grow = (e: MouseEvent) => {
    if (e.detail > 1) return;
    const r = runCommand('expandWarehouse');
    useUiStore.getState().showPing(e.clientX, e.clientY, r.ok ? `Now a ${v.next?.name.toLowerCase() ?? 'bigger site'}` : r.message, r.ok);
    if (!r.ok) audio.play('warning');
  };
  const ready = !!v.next && !v.blocker;
  const affordable = !!v.next && v.cash >= v.next.cost;
  return (
    <Section title="Warehouse size" className={s.block}>
      <article className={cx(s.upgrade, s.sizeCard)} aria-label="Warehouse size">
        <div className={s.upgradeTop}>
          <IconTile icon={IconWarehouse} tone="info" size="md" />
          <div>
            <div className={s.upgradeName}>{v.legacy ? 'Distribution centre (original building)' : current.name}</div>
            <div className={s.upgradeDesc}>
              {v.docks} {v.inDocks ? 'loading docks' : 'docks'}{v.inDocks ? ` · ${v.inDocks} inbound door${v.inDocks === 1 ? '' : 's'}` : ''} · {v.racks} rack lines · takes {sizeNames(current.trucks)}
            </div>
          </div>
        </div>
        <ol className={s.sizeSteps} aria-label="Warehouse sizes">
          {SIZES.map((z) => (
            <li key={z.size} className={cx(s.sizeStep, z.size < v.size && s.sizeDone, z.size === v.size && s.sizeNow)}>
              {z.size <= v.size ? <IconCircleCheck size={14} /> : <IconLock size={13} />}
              <span>
                <b>{z.name}</b>
                <small>{sizeNames(z.trucks.slice(-1))}</small>
              </span>
            </li>
          ))}
        </ol>
        {v.next ? (
          <div className={s.sizeNext}>
            <div className={s.sizeNextHead}>
              <IconArrowUp size={14} /> Grow into a {v.next.name.toLowerCase()}
            </div>
            <p className={s.upgradeDesc}>{v.next.blurb}</p>
            <ul className={s.sizeReqs}>
              <li className={cx(v.level >= v.next.level ? s.reqMet : s.reqMissing)}>
                {v.level >= v.next.level ? <IconCheck size={13} strokeWidth={2.6} /> : <IconLock size={12} />} Network level {v.next.level}
              </li>
              <li className={cx(v.rep >= v.next.rep ? s.reqMet : s.reqMissing)}>
                {v.rep >= v.next.rep ? <IconCheck size={13} strokeWidth={2.6} /> : <IconLock size={12} />} {v.next.rep} reputation (you have {v.rep})
              </li>
            </ul>
            <div className={s.upgradeBottom}>
              <span className={s.upgradeEffect}>
                <IconTrendingUp size={14} /> +{v.inDocks ? v.next.hubAdds.docks : v.next.adds.docks} dock, {v.inDocks ? `+${v.next.hubAdds.inDocks} inbound door, ` : ''}+{v.next.adds.rackFaces} rack line{v.next.adds.rackFaces === 1 ? '' : 's'}, {v.next.newTrucks} too
              </span>
              <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <span className={cx(s.price, !affordable && s.priceLow)}>{fmtMoney(v.next.cost)}</span>
                <Button
                  size="sm"
                  variant={ready && affordable ? 'primary' : 'secondary'}
                  disabled={!ready || !affordable}
                  onClick={grow}
                  title={v.blocker ?? cashBlocker(v.cash, v.next.cost, `Growing into a ${v.next.name.toLowerCase()}`) ?? `Grow for ${fmtMoney(v.next.cost)}`}
                >
                  Grow
                </Button>
              </span>
            </div>
          </div>
        ) : (
          <span className={s.upgradeEffect}>
            <IconCheck size={14} strokeWidth={2.6} /> {v.legacy ? 'Built before warehouse sizes: it takes every truck.' : 'The largest size: artics, large and major contracts.'}
          </span>
        )}
      </article>
    </Section>
  );
}
