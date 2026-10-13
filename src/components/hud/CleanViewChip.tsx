import { useUiStore } from '../../stores/uiStore';
import { IconFocus } from '../ui/icons';
import s from './CleanViewChip.module.css';

/** Warehouse view: a small chip under the top bar that names the view and brings the panels back.
 *  Hidden while something is selected: the operations panel is open then, Esc clears the
 *  selection rather than showing the panels, and at 1024 px the chip would sit on the camera bar. */
export function CleanViewChip() {
  const show = useUiStore((u) => u.hudMode === 'clean' && u.selection === null);
  if (!show) return null;
  return (
    <button type="button" className={s.chip} title="Show the panels (V or Esc)" onClick={() => useUiStore.getState().setHudMode('full')}>
      <IconFocus size={14} />
      Warehouse view
      <span className={s.hint}>Show panels · Esc</span>
    </button>
  );
}
