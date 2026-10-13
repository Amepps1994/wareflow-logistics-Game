/**
 * Starting a new career, shared by the title screen (New game, Quick start)
 * and the bankruptcy dialog (Start over): a new game takes the first empty
 * save slot and never replaces a career without asking, and the HUD is reset
 * so nothing from the last game (tab, tracked shipment, camera) carries over.
 */
import { useGameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { saveSlots, setActiveSaveSlot, storageAvailable, type SlotInfo } from '../../game/save/saveSystem';
import { audio } from '../../game/audio/audioService';

/** The shipment the guided shift tracks from the start (the arriving truck's). */
const TUTORIAL_SHIPMENT = 'SHP-78466';

/**
 * The slot a new career can take without asking: the first empty one, or slot 1
 * when nothing can be saved anyway. Null when every slot holds a career, so the
 * player has to pick which one to replace.
 */
export function slotForNewCareer(slots: SlotInfo[] = saveSlots()): number | null {
  const free = slots.find((x) => !x.used);
  if (free) return free.slot;
  return storageAvailable() ? null : 1;
}

/** Start a new career in `slot` (the autosave writes it there at once). */
export function startCareer(tutorial: boolean, slot: number): void {
  audio.unlock();
  const ui = useUiStore.getState();
  ui.setTitleHint(null);
  setActiveSaveSlot(slot);
  ui.openTab('overview');
  ui.trackShipment(tutorial ? TUTORIAL_SHIPMENT : null);
  useGameStore.getState().newGame({ tutorial });
  ui.requestCamera({ kind: 'reset' });
}
