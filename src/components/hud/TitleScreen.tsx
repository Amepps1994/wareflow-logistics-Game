import { useMemo, useState } from 'react';
import { useGameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { deleteSave, latestSave, loadGame, saveSlots, setActiveSaveSlot, storageAvailable, withDeviceSettings, type SaveSummary } from '../../game/save/saveSystem';
import { SAVE } from '../../game/config/balance';
import { siteDef } from '../../game/config/sites';
import { desktop, IN_DESKTOP_APP } from '../../game/desktop';
import { clockString, fmtMoney } from '../../utils/format';
import { Button, Kbd, cx } from '../ui/primitives';
import { IconPlay, IconGraduationCap, IconFastForward, IconTriangleAlert, IconTrash2, IconLogOut } from '../ui/icons';
import { Logo } from '../ui/TopBar';
import { audio } from '../../game/audio/audioService';
import s from './TitleScreen.module.css';

function ago(iso: string): string {
  const t = Date.parse(iso);
  if (!Number.isFinite(t)) return '';
  const m = Math.round((Date.now() - t) / 60000);
  if (m < 1) return 'just now';
  if (m < 60) return `${m} min ago`;
  const h = Math.round(m / 60);
  if (h < 48) return `${h} h ago`;
  return new Date(t).toLocaleDateString();
}

function where(sum: SaveSummary): string {
  return `${siteDef(sum.siteId).short}${sum.sites > 1 ? ` + ${sum.sites - 1} more site${sum.sites > 2 ? 's' : ''}` : ''}`;
}

/** Main menu: Continue / New game / Quick start, the careers in each save slot, and Quit in the desktop app. The live world idles behind it. */
export function TitleScreen() {
  // read again after a save is deleted or found unreadable
  const [slots, setSlots] = useState(saveSlots);
  const refresh = () => setSlots(saveSlots());
  const latest = useMemo(() => latestSave(slots), [slots]);
  const used = slots.filter((x) => x.used).length;
  const canStore = useMemo(() => storageAvailable(), []);
  /** A new game waiting for the player to pick a career to replace (every slot is in use). */
  const [replacing, setReplacing] = useState<{ tutorial: boolean } | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<number | null>(null);
  const [error, setError] = useState('');

  const begin = (tutorial: boolean, slot: number) => {
    audio.unlock();
    setActiveSaveSlot(slot);
    useUiStore.getState().select(null);
    useUiStore.getState().trackShipment(tutorial ? 'SHP-78466' : null);
    useGameStore.getState().newGame({ tutorial });
    useUiStore.getState().requestCamera({ kind: 'reset' });
  };
  // a new game takes the first empty slot; it never overwrites a career without asking
  const start = (tutorial: boolean) => {
    const free = slots.find((x) => !x.used);
    if (free || !canStore) begin(tutorial, free?.slot ?? 1);
    else {
      setError('');
      setConfirmDelete(null);
      setReplacing({ tutorial });
    }
  };
  const resume = (slot: number) => {
    audio.unlock();
    const res = loadGame(slot);
    if (!res) {
      setError(`The save in slot ${slot} could not be read. It was kept as a backup; load another or start a new game.`);
      refresh();
      return;
    }
    setActiveSaveSlot(slot);
    const ui = useUiStore.getState();
    ui.updateSettings(withDeviceSettings(res.settings, ui.settings));
    ui.select(null);
    ui.trackShipment(null);
    useGameStore.getState().loadNetwork([res.state, ...res.others], res.selectedSite);
    ui.requestCamera({ kind: 'reset' });
  };

  return (
    <div className={s.backdrop}>
      <div className={s.card} role="dialog" aria-modal="true" aria-labelledby="wf-title">
        <div className={s.brand}>
          <Logo />
          <div>
            <h1 id="wf-title" className={s.title}>
              WareFlow
            </h1>
            <span className={s.sub}>Logistics Command</span>
          </div>
        </div>
        <p className={s.pitch}>
          Run Southfield Distribution Center from above. Dock the trucks, dispatch the forklifts, keep the racks stocked and every shipment on time, then grow a
          logistics network.
        </p>

        {latest && !replacing ? (
          <button type="button" className={s.continue} onClick={() => resume(latest.slot)} autoFocus>
            <span className={s.continueIcon}>
              <IconPlay size={18} />
            </span>
            <span className={s.continueText}>
              <strong>Continue</strong>
              <span>
                Day {latest.day} · {clockString(latest.clock)} · {fmtMoney(latest.cash)} · {where(latest)} · level {latest.level}
              </span>
              <small>
                {used > 1 ? `Slot ${latest.slot} · ` : ''}Saved {ago(latest.savedAt)}
              </small>
            </span>
          </button>
        ) : null}

        {replacing ? (
          <div className={s.replaceNote} role="alert">
            <span>
              All {SAVE.slots} save slots are in use. Pick the career to replace with your {replacing.tutorial ? 'new game' : 'quick start'}.
            </span>
            <Button size="sm" variant="ghost" onClick={() => setReplacing(null)}>
              Cancel
            </Button>
          </div>
        ) : (
          <div className={s.grid}>
            <button type="button" className={s.option} onClick={() => start(true)} autoFocus={!latest}>
              <IconGraduationCap size={20} />
              <strong>New game</strong>
              <span>With a short guided first shift</span>
            </button>
            <button type="button" className={s.option} onClick={() => start(false)}>
              <IconFastForward size={20} />
              <strong>Quick start</strong>
              <span>Skip the tutorial, autopilot on</span>
            </button>
          </div>
        )}

        {used ? (
          <section className={s.slots} aria-label="Saved games">
            <h2 className={s.slotsTitle}>Saved games</h2>
            <ul>
              {slots.map(({ slot, summary, used: taken }) => {
                const newer = !!summary && summary.version > SAVE.version;
                return (
                  <li key={slot} className={cx(s.slot, !taken && s.slotEmpty)}>
                    <span className={s.slotNo}>{slot}</span>
                    <span className={s.slotText}>
                      {summary ? (
                        <>
                          <strong>
                            Day {summary.day} · {clockString(summary.clock)} · {where(summary)}
                          </strong>
                          <span>{newer ? 'Saved by a newer version of WareFlow' : `Level ${summary.level} · ${fmtMoney(summary.cash)} · saved ${ago(summary.savedAt)}`}</span>
                        </>
                      ) : taken ? (
                        <>
                          <strong>Unreadable save</strong>
                          <span>Kept as it is until you delete it</span>
                        </>
                      ) : (
                        <strong>Empty slot</strong>
                      )}
                    </span>
                    <span className={s.slotActions}>
                      {replacing ? (
                        <Button size="sm" variant={taken ? 'danger' : 'primary'} onClick={() => begin(replacing.tutorial, slot)}>
                          {taken ? 'Replace' : 'Use'}
                        </Button>
                      ) : confirmDelete === slot ? (
                        <span className={s.confirm}>
                          Delete?
                          <Button size="sm" variant="ghost" onClick={() => setConfirmDelete(null)}>
                            Keep
                          </Button>
                          <Button
                            size="sm"
                            variant="danger"
                            onClick={() => {
                              deleteSave(slot);
                              setConfirmDelete(null);
                              refresh();
                            }}
                          >
                            Delete
                          </Button>
                        </span>
                      ) : taken ? (
                        <>
                          {summary && !newer ? (
                            <Button size="sm" variant="secondary" onClick={() => resume(slot)}>
                              Load
                            </Button>
                          ) : null}
                          <button type="button" className={s.slotDelete} aria-label={`Delete the save in slot ${slot}`} title="Delete this save" onClick={() => setConfirmDelete(slot)}>
                            <IconTrash2 size={15} />
                          </button>
                        </>
                      ) : null}
                    </span>
                  </li>
                );
              })}
            </ul>
          </section>
        ) : null}

        {error ? (
          <p className={s.error}>
            <IconTriangleAlert size={14} /> {error}
          </p>
        ) : null}

        <footer className={s.footer}>
          <span className={s.keys}>
            <Kbd>LMB</Kbd> select <Kbd>RMB</Kbd> orders <Kbd>Drag</Kbd> pan <Kbd>Wheel</Kbd> zoom <Kbd>Space</Kbd> pause
          </span>
          {desktop ? (
            <Button size="sm" variant="ghost" icon={IconLogOut} onClick={() => desktop?.quit()} data-desktop-quit>
              Quit
            </Button>
          ) : !used ? (
            <span className={s.note}>{canStore ? `Progress saves automatically ${IN_DESKTOP_APP ? 'on this computer' : 'in this browser'}.` : 'Saving is unavailable in this browser window.'}</span>
          ) : null}
        </footer>
      </div>
    </div>
  );
}
