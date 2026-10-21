import { useUiStore } from '../../stores/uiStore';
import { boundKey, keyCap, type ShortcutAction } from '../../game/config/keys';
import { labelsByPosition, useKeyLabels } from '../../hooks/useKeyLabels';
import { IconButton } from '../ui/primitives';
import { IconPlus, IconMinus, IconRotateCcw, IconRotateCw, IconHouse, IconScan, IconWarehouse, IconLayers, IconTag, IconLocateFixed, IconFlame } from '../ui/icons';
import { getState } from '../../stores/gameStore';
import { heatSummary } from '../../game/ui-model/traffic';
import { pingTop } from './actions';
import s from './CameraToolbar.module.css';

const ROOF_NEXT = { auto: 'on', on: 'off', off: 'auto' } as const;
const ROOF_LABEL = { auto: 'Roof: automatic', on: 'Roof: open (cutaway)', off: 'Roof: closed' } as const;
const LABEL_NEXT = { smart: 'all', all: 'off', off: 'smart' } as const;
const LABEL_LABEL = { smart: 'Labels: smart', all: 'Labels: all', off: 'Labels: off' } as const;

/** Floating camera controls (zoom, rotate, reset, roof cutaway, labels, follow). */
export function CameraToolbar() {
  const req = useUiStore((u) => u.requestCamera);
  const settings = useUiStore((u) => u.settings);
  const update = useUiStore((u) => u.updateSettings);
  const selection = useUiStore((u) => u.selection);
  const following = useUiStore((u) => u.following);
  const operations = useUiStore((u) => u.operations);
  const heatmap = useUiStore((u) => u.heatmap);
  // the rotate keys as the player's layout prints them (A and E on AZERTY), or US letters naming the position where the browser cannot tell
  const keys = useKeyLabels();
  const pos = labelsByPosition() ? ' key position' : '';
  // the lettered shortcuts as the player has bound them (Settings → Controls), as the controls help shows them
  const bound = (id: ShortcutAction) => keyCap(boundKey(id, settings.keybinds));
  const canFollow = selection?.kind === 'truck' || selection?.kind === 'forklift';
  return (
    <nav className={s.bar} aria-label="Camera controls">
      <IconButton icon={IconPlus} label="Zoom in (+)" onClick={() => req({ kind: 'zoom', factor: 1.35 })} />
      <IconButton icon={IconMinus} label="Zoom out (−)" onClick={() => req({ kind: 'zoom', factor: 1 / 1.35 })} />
      <span className={s.sep} />
      <IconButton icon={IconRotateCcw} label={`Rotate left (${keys.KeyQ}${pos})`} onClick={() => req({ kind: 'rotate', dir: -1 })} />
      <IconButton icon={IconRotateCw} label={`Rotate right (${keys.KeyE}${pos})`} onClick={() => req({ kind: 'rotate', dir: 1 })} />
      <IconButton icon={IconHouse} label={`Reset view (${bound('reset')})`} onClick={() => req({ kind: 'reset' })} />
      <IconButton icon={IconScan} label={`Whole site (${bound('overview')})`} onClick={() => req({ kind: 'overview' })} />
      <IconButton
        icon={IconWarehouse}
        label={operations ? `Back to your previous view (${bound('operations')})` : `Operations view: docks, racks and sorting with the roof lifted (${bound('operations')})`}
        active={operations}
        onClick={() => {
          useUiStore.getState().setFollowing(false);
          req({ kind: 'operations' });
        }}
      />
      <span className={s.sep} />
      <IconButton
        icon={IconLayers}
        label={`${ROOF_LABEL[settings.cutaway]} (${bound('roof')})`}
        active={settings.cutaway !== 'auto'}
        onClick={() => update({ cutaway: ROOF_NEXT[settings.cutaway] })}
      />
      <IconButton icon={IconTag} label={`${LABEL_LABEL[settings.labels]} (${bound('labels')})`} active={settings.labels !== 'smart'} onClick={() => update({ labels: LABEL_NEXT[settings.labels] })} />
      <IconButton
        icon={IconFlame}
        label={heatmap ? 'Hide the traffic heat map' : 'Traffic heat map: where forklifts and jobs wait (on the warehouse floor)'}
        active={heatmap}
        aria-pressed={heatmap}
        onClick={() => {
          const ui = useUiStore.getState();
          ui.setHeatmap(!heatmap);
          // it is drawn on the floor: open the roof with the Operations view unless it is open already
          if (!heatmap && !ui.operations && ui.settings.cutaway !== 'on') req({ kind: 'operations' });
          // nothing to colour yet: say so, rather than leave an empty floor
          if (!heatmap) pingTop(heatSummary(getState()));
        }}
      />
      <IconButton
        icon={IconLocateFixed}
        label={canFollow ? (following ? `Stop following (${bound('focus')})` : `Follow selected (${bound('focus')} twice)`) : 'Select a truck or forklift to follow'}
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
