import { useUiStore } from '../../stores/uiStore';
import { labelsByPosition, useKeyLabels } from '../../hooks/useKeyLabels';
import { IconButton } from '../ui/primitives';
import { IconPlus, IconMinus, IconRotateCcw, IconRotateCw, IconHouse, IconScan, IconLayers, IconTag, IconLocateFixed, IconFocus } from '../ui/icons';
import s from './CameraToolbar.module.css';

const ROOF_NEXT = { auto: 'on', on: 'off', off: 'auto' } as const;
const ROOF_LABEL = { auto: 'Roof: automatic', on: 'Roof: open (cutaway)', off: 'Roof: closed' } as const;
const LABEL_NEXT = { smart: 'all', all: 'off', off: 'smart' } as const;
const LABEL_LABEL = { smart: 'Labels: smart', all: 'Labels: all', off: 'Labels: off' } as const;

/** Floating camera controls (clean view, zoom, rotate, reset, roof cutaway, labels, follow). */
export function CameraToolbar() {
  const req = useUiStore((u) => u.requestCamera);
  const settings = useUiStore((u) => u.settings);
  const update = useUiStore((u) => u.updateSettings);
  const selection = useUiStore((u) => u.selection);
  const following = useUiStore((u) => u.following);
  const clean = useUiStore((u) => u.hudMode === 'clean');
  // the rotate keys as the player's layout prints them (A and E on AZERTY), or US letters naming the position where the browser cannot tell
  const keys = useKeyLabels();
  const pos = labelsByPosition() ? ' key position' : '';
  const canFollow = selection?.kind === 'truck' || selection?.kind === 'forklift';
  return (
    <nav className={s.bar} aria-label="Camera controls">
      <IconButton
        icon={IconFocus}
        label={clean ? 'Show the panels (V or Esc)' : 'Warehouse view: hide the panels (V)'}
        active={clean}
        aria-pressed={clean}
        className={s.view}
        onClick={() => useUiStore.getState().toggleHudMode()}
      />
      <span className={s.sep} />
      <IconButton icon={IconPlus} label="Zoom in (+)" onClick={() => req({ kind: 'zoom', factor: 1.35 })} />
      <IconButton icon={IconMinus} label="Zoom out (−)" onClick={() => req({ kind: 'zoom', factor: 1 / 1.35 })} />
      <span className={s.sep} />
      <IconButton icon={IconRotateCcw} label={`Rotate left (${keys.KeyQ}${pos})`} onClick={() => req({ kind: 'rotate', dir: -1 })} />
      <IconButton icon={IconRotateCw} label={`Rotate right (${keys.KeyE}${pos})`} onClick={() => req({ kind: 'rotate', dir: 1 })} />
      <IconButton icon={IconHouse} label="Reset view (R)" onClick={() => req({ kind: 'reset' })} />
      <IconButton icon={IconScan} label="Whole site (O)" onClick={() => req({ kind: 'overview' })} />
      <span className={s.sep} />
      <IconButton
        icon={IconLayers}
        label={`${ROOF_LABEL[settings.cutaway]} (C)`}
        active={settings.cutaway !== 'auto'}
        onClick={() => update({ cutaway: ROOF_NEXT[settings.cutaway] })}
      />
      <IconButton icon={IconTag} label={`${LABEL_LABEL[settings.labels]} (L)`} active={settings.labels !== 'smart'} onClick={() => update({ labels: LABEL_NEXT[settings.labels] })} />
      <IconButton
        icon={IconLocateFixed}
        label={canFollow ? (following ? 'Stop following (F)' : 'Follow selected (F twice)') : 'Select a truck or forklift to follow'}
        active={following}
        disabled={!canFollow}
        onClick={() => {
          const ui = useUiStore.getState();
          if (!ui.selection) return;
          const next = !ui.following;
          ui.setFollowing(next);
          if (next) ui.requestCamera({ kind: 'focus', entity: ui.selection, follow: true });
        }}
      />
    </nav>
  );
}
