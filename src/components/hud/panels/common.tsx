import type { ReactNode, MouseEvent } from 'react';
import type { EntityRef, GameState } from '../../../types/game';
import { useSim, rowsEqual } from '../../../hooks/useSim';
import { getState } from '../../../stores/gameStore';
import type { Tone } from '../../../game/ui-model/describe';
import { useUiStore } from '../../../stores/uiStore';
import { product, SKU_COLORS } from '../../../data/products';
import { Button, Chip, IconButton, IconTile, Progress, cx } from '../../ui/primitives';
import {
  IconWarehouse,
  IconPause,
  IconPlay,
  IconStar,
  IconSquareParking,
  IconLogOut,
  IconFocus,
  IconLocateFixed,
  IconRoute,
  IconBatteryCharging,
  IconRefreshCw,
  IconPackage,
  IconPackageCheck,
  IconScanLine,
  IconArrowDownToLine,
  IconArrowUpFromLine,
  IconMove,
  IconWrench,
  IconSlidersHorizontal,
  IconInfo,
  IconTruck,
  IconConveyor,
  IconX,
  IconSnowflake,
  IconFlame,
  IconBox,
  IconBatteryLow,
  IconBatteryMedium,
  IconBatteryFull,
  IconTractor,
  type IconComponent,
} from '../../ui/icons';
import { perform, pointOf, selectAndFocus, type Action, type ActionIcon } from '../actions';
import s from './Panel.module.css';

export const ACTION_ICONS: Record<ActionIcon, IconComponent> = {
  tractor: IconTractor,
  dock: IconWarehouse,
  hold: IconPause,
  release: IconPlay,
  priority: IconStar,
  staging: IconSquareParking,
  depart: IconLogOut,
  focus: IconFocus,
  follow: IconLocateFixed,
  shipment: IconRoute,
  charge: IconBatteryCharging,
  resume: IconRefreshCw,
  pickup: IconArrowUpFromLine,
  store: IconArrowDownToLine,
  deliver: IconPackage,
  move: IconMove,
  repair: IconWrench,
  repack: IconPackageCheck,
  recount: IconScanLine,
  mode: IconSlidersHorizontal,
  details: IconInfo,
  truck: IconTruck,
  conveyor: IconConveyor,
};

export function PanelHead({
  icon,
  tone = 'info',
  eyebrow,
  title,
  subtitle,
  chip,
  chipTone,
  actions,
}: {
  icon: IconComponent;
  tone?: Tone;
  eyebrow: ReactNode;
  title: ReactNode;
  subtitle?: ReactNode;
  chip?: ReactNode;
  chipTone?: Tone;
  actions?: ReactNode;
}) {
  return (
    <>
      <header className={s.head}>
        <IconTile icon={icon} tone={tone} size="lg" />
        <div className={s.headText}>
          <span className={s.eyebrow}>{eyebrow}</span>
          <h2 className={s.title}>{title}</h2>
          {subtitle ? <span className={s.subtitle}>{subtitle}</span> : null}
        </div>
        <div className={s.headActions}>
          {actions}
          <IconButton icon={IconX} label="Close (Esc)" size="sm" onClick={() => useUiStore.getState().select(null)} />
        </div>
      </header>
      {chip ? (
        <div className={s.statusRow}>
          <Chip tone={chipTone ?? 'neutral'}>{chip}</Chip>
        </div>
      ) : null}
    </>
  );
}

type ActionView = Omit<Action, 'run'>;

const strip = (a: Action): ActionView => ({ id: a.id, label: a.label, hint: a.hint, icon: a.icon, primary: a.primary, danger: a.danger, disabled: a.disabled });

/**
 * Buttons for a list of actions built from live state. The list re-renders only
 * when a label/availability changes; clicking rebuilds the action from the
 * current state so it never runs against stale data.
 */
export function ActionButtons({ build, columns = 2 }: { build: (st: GameState) => Action[]; columns?: 1 | 2 }) {
  const list = useSim((st) => build(st).map(strip), rowsEqual);
  if (!list.length) return null;
  const run = (id: string, e: MouseEvent<HTMLButtonElement>) => {
    // one order per gesture: the second click of a double-click is dropped (keyboard activation has detail 0)
    if (e.detail > 1) return;
    const a = build(getState()).find((x) => x.id === id);
    if (a) perform(a, pointOf(e));
  };
  return (
    <div className={s.actions} style={columns === 1 ? { gridTemplateColumns: '1fr' } : undefined}>
      {list.map((a) => (
        <Button
          key={a.id}
          size="sm"
          variant={a.danger ? 'danger' : a.primary ? 'primary' : 'secondary'}
          icon={ACTION_ICONS[a.icon]}
          disabled={a.disabled}
          title={a.hint ? `${a.label}: ${a.hint}` : a.label}
          className={cx(a.label.length > 20 && columns === 2 && s.actionWide)}
          onClick={(e: MouseEvent<HTMLButtonElement>) => run(a.id, e)}
        >
          {a.label}
        </Button>
      ))}
    </div>
  );
}

const STORAGE_ICON: Record<string, IconComponent> = {
  cold: IconSnowflake,
  hazard: IconFlame,
};

export function ProductSwatch({ sku, size = 24 }: { sku: string; size?: number }) {
  const p = product(sku);
  const Icon = STORAGE_ICON[p.storage] ?? IconBox;
  return (
    <span className={s.swatch} style={{ background: SKU_COLORS[sku] ?? '#c99a5b', width: size, height: size }} aria-hidden>
      <Icon size={Math.round(size * 0.55)} strokeWidth={2.2} />
    </span>
  );
}

export function EntityLink({ entity, children }: { entity: EntityRef; children: ReactNode }) {
  return (
    <button type="button" className={s.link} onClick={() => selectAndFocus(entity)}>
      {children}
    </button>
  );
}

export function BatteryMeter({ value, charging }: { value: number; charging?: boolean }) {
  const tone: Tone = value < 20 ? 'bad' : value < 40 ? 'warn' : 'good';
  const Icon = charging ? IconBatteryCharging : value < 25 ? IconBatteryLow : value < 70 ? IconBatteryMedium : IconBatteryFull;
  return (
    <span className={s.battery} title={`Battery ${value}%${charging ? ' (charging)' : ''}`}>
      <Progress value={value / 100} tone={tone} size="sm" label="Battery" />
      <span style={{ display: 'inline-flex', alignItems: 'center', gap: 3 }}>
        <Icon size={13} /> {value}%
      </span>
    </span>
  );
}

export function Note({ tone, children }: { tone?: 'warn' | 'bad'; children: ReactNode }) {
  return <p className={cx(s.note, tone === 'warn' && s.noteWarn, tone === 'bad' && s.noteBad)}>{children}</p>;
}

export { s as panelStyles };
