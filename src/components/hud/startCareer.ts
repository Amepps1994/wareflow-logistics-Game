/**
 * Starting or resuming a career, shared by the title screen (New game, Quick
 * start, Continue, Load), the bankruptcy dialog (Start over) and the account
 * menu (Back to my career): a new game takes the first empty save slot and
 * never replaces a career without asking, the slot played is claimed for this
 * tab, and the HUD is reset so nothing from the last game (open page, tracked
 * shipment, camera) carries over: the game starts on a clean screen.
 */
import { useGameStore, type GameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { activeSaveSlot, claimSlot, loadGame, saveSlots, setActiveSaveSlot, storageAvailable, withDeviceSettings, type SlotInfo } from '../../game/save/saveSystem';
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

function begin(tutorial: boolean, practice: boolean): void {
  audio.unlock();
  const ui = useUiStore.getState();
  ui.setTitleHint(null);
  ui.resetPages();
  ui.trackShipment(tutorial ? TUTORIAL_SHIPMENT : null, false);
  useGameStore.getState().newGame({ tutorial, practice });
  ui.requestCamera({ kind: 'reset' });
}

/** Start a new career in `slot` (the autosave writes it there at once). */
export function startCareer(tutorial: boolean, slot: number): void {
  setActiveSaveSlot(slot);
  // a tab still playing a career this one replaces hears that it was replaced, not opened
  claimSlot(slot, 'replaced');
  begin(tutorial, false);
}

/** How the career was running when the player left it for a practice run (paused or not, and at what speed), for Back to my career. */
let careerSpeed: Pick<GameStore, 'speed' | 'resumeSpeed'> | null = null;

/**
 * The guided shift again, from "Replay the guided shift": a practice run that
 * takes no slot and saves nothing. The active slot stays the career's, for
 * Back to my career and Continue.
 */
export function startPractice(): void {
  const g = useGameStore.getState();
  // the career is still the game in memory (the title screen does not run it)
  if (!g.practice) careerSpeed = { speed: g.speed, resumeSpeed: g.resumeSpeed };
  begin(true, true);
}

/**
 * New game or Quick start on the title screen; after "Replay the guided shift"
 * New game is the practice run (where something can be saved: otherwise there
 * is no career to go back to). False when every slot holds a career and the
 * player has to pick which one to replace. The slots are read as they are now,
 * not as the title screen last listed them: another tab may have started a
 * career in one since.
 */
export function startFromTitle(tutorial: boolean, replay: boolean): boolean {
  if (tutorial && replay && storageAvailable()) {
    startPractice();
    return true;
  }
  const slot = slotForNewCareer();
  if (slot === null) return false;
  startCareer(tutorial, slot);
  return true;
}

/** Load the career in `slot` and play it; false when its save cannot be read (it is then kept as a backup). */
export function resumeCareer(slot: number): boolean {
  audio.unlock();
  const res = loadGame(slot);
  if (!res) return false;
  setActiveSaveSlot(slot);
  claimSlot(slot);
  const ui = useUiStore.getState();
  ui.setTitleHint(null);
  ui.updateSettings(withDeviceSettings(res.settings, ui.settings));
  ui.resetPages();
  ui.trackShipment(null);
  useGameStore.getState().loadNetwork([res.state, ...res.others], res.selectedSite);
  ui.requestCamera({ kind: 'reset' });
  return true;
}

/**
 * Leave a practice run for the career it came from, paused or running as the
 * player left it, or for the main menu when that save is gone or cannot be read.
 */
export function backToCareer(): void {
  const left = careerSpeed;
  careerSpeed = null;
  if (!resumeCareer(activeSaveSlot())) {
    useGameStore.getState().setStarted(false);
    return;
  }
  if (!left) return;
  // the speed Play brings back is set on its own, so a game paused for a decision on load still carries on once it is settled
  useGameStore.setState({ resumeSpeed: left.resumeSpeed });
  useGameStore.getState().setSpeed(left.speed);
}
