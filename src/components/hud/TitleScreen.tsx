import { useEffect, useMemo, useRef, useState, type ChangeEvent } from 'react';
import { useProfileStore } from '../../stores/profileStore';
import { useUiStore } from '../../stores/uiStore';
import { checkSaveText, deleteSave, exportSave, importSave, latestSave, saveFileName, saveSlots, slotsOpenElsewhere, storageAvailable, type SaveSummary } from '../../game/save/saveSystem';
import { resumeCareer, startCareer, startFromTitle } from './startCareer';
import { SAVE } from '../../game/config/balance';
import { siteDef } from '../../game/config/sites';
import { desktop, IN_DESKTOP_APP } from '../../game/desktop';
import { describeUpdate } from '../../game/ui-model/update';
import { runUpdateAction, useUpdate } from '../../hooks/useUpdate';
import { APP_VERSION } from '../../game/version';
import { clockString, fmtMoney } from '../../utils/format';
import { Button, Kbd, cx } from '../ui/primitives';
import { IconPlay, IconGraduationCap, IconFastForward, IconTriangleAlert, IconTrash2, IconLogOut, IconArrowDownToLine, IconArrowUpFromLine, IconSparkles, IconCircleCheck } from '../ui/icons';
import { Logo } from '../ui/TopBar';
import { Avatar, ProfileEditor } from '../ui/Profile';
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

/** Hand a save to the browser (or the desktop app's Save dialog) as a .json file. */
function download(name: string, text: string): void {
  const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/** A new game, or an imported save, waiting for the player to pick a career to replace (every slot is in use). */
type Replacing = { kind: 'new'; tutorial: boolean } | { kind: 'import'; text: string };

/**
 * Main menu: Continue / New game / Quick start, the careers in each save slot
 * (load, export to a file, delete), importing a save file, and in the desktop
 * app the version, a notice when a newer one is out, and Quit. The live world
 * idles behind it. Until the player has a profile it opens on the form to make
 * one (which they can skip), and the player's badge in the corner edits it.
 */
export function TitleScreen() {
  // read again after a save is deleted or found unreadable, and whenever another tab saves, starts, imports or
  // deletes a career, so the list and Continue stay current while the game is open in more than one tab
  const [slots, setSlots] = useState(saveSlots);
  const refresh = () => setSlots(saveSlots());
  useEffect(() => {
    const onStorage = (e: StorageEvent) => {
      if (e.key === null || e.key.startsWith(SAVE.key)) setSlots(saveSlots());
    };
    window.addEventListener('storage', onStorage);
    return () => window.removeEventListener('storage', onStorage);
  }, []);
  // the careers another tab is playing now: read with the list and every couple of seconds, as a tab that closes
  // says nothing
  const [elsewhere, setElsewhere] = useState<number[]>([]);
  useEffect(() => {
    let live = true;
    const check = () => void slotsOpenElsewhere().then((open) => live && setElsewhere((cur) => (cur.join() === open.join() ? cur : open)));
    check();
    const timer = window.setInterval(check, 2000);
    return () => {
      live = false;
      window.clearInterval(timer);
    };
  }, [slots]);
  const latest = useMemo(() => latestSave(slots), [slots]);
  const used = slots.filter((x) => x.used).length;
  const canStore = useMemo(() => storageAvailable(), []);
  const [replacing, setReplacing] = useState<Replacing | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<number | null>(null);
  // replacing or deleting a career another tab plays ends it there too, so it is asked about once more
  const [confirmOpen, setConfirmOpen] = useState<number | null>(null);
  const unlessOpenElsewhere = (slot: number, go: () => void) => {
    // asked afresh: the list may be a moment behind
    void slotsOpenElsewhere().then((open) => {
      setElsewhere(open);
      if (open.includes(slot)) setConfirmOpen(slot);
      else go();
    });
  };
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const fileInput = useRef<HTMLInputElement>(null);
  const profile = useProfileStore((p) => p.profile);
  const skippedProfile = useProfileStore((p) => p.skipped);
  const [editingProfile, setEditingProfile] = useState(false);
  const profileForm = editingProfile || (!profile && !skippedProfile);
  const update = useUpdate();
  const updateView = update ? describeUpdate(update, APP_VERSION) : null;
  // set by "Replay the guided shift" in the account menu; gone once any game starts
  const replay = useUiStore((u) => u.titleHint === 'replay');
  const say = (message: { error?: string; notice?: string }) => {
    setError(message.error ?? '');
    setNotice(message.notice ?? '');
  };
  // the desktop app's Save dialog closes without a word (a browser has its own download bar): say where the export
  // went or that it failed. One the player cancelled needs no word
  useEffect(
    () =>
      desktop?.onExportDone?.(({ state, file }) => {
        setError(state === 'interrupted' ? 'Export failed: the save could not be written there. Try another folder.' : '');
        setNotice(state === 'completed' ? `Save exported to ${file}` : '');
      }),
    [],
  );

  // a new game takes the first empty slot; it never overwrites a career without asking. After "Replay the
  // guided shift", New game is a practice run that takes no slot, so it never asks. The slots are read afresh:
  // another tab may have started a career in one this list still shows empty
  const start = (tutorial: boolean) => {
    if (startFromTitle(tutorial, replay)) return;
    refresh();
    say({});
    setConfirmDelete(null);
    setConfirmOpen(null);
    setReplacing({ kind: 'new', tutorial });
  };
  // an imported save also takes the first empty slot, or asks which career it replaces
  const store = (text: string, slot: number) => {
    const res = importSave(text, slot);
    setReplacing(null);
    setConfirmOpen(null);
    refresh();
    if (!res.ok) say({ error: res.message });
    else say({ notice: `Imported into slot ${slot}: day ${res.summary.day}${res.summary.sites > 1 ? `, ${res.summary.sites} sites` : ''}. Press Load to play it.` });
  };
  const onFile = (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.currentTarget.files?.[0];
    e.currentTarget.value = ''; // picking the same file again still counts
    if (!file) return;
    file.text().then(
      (text) => {
        const check = checkSaveText(text);
        if (!check.ok) return say({ error: check.message });
        const free = saveSlots().find((x) => !x.used);
        if (free) store(text, free.slot);
        else {
          say({});
          setConfirmDelete(null);
          setConfirmOpen(null);
          setReplacing({ kind: 'import', text });
        }
      },
      () => say({ error: 'That file could not be read.' }),
    );
  };
  const exportSlot = (slot: number, summary: SaveSummary | null) => {
    const text = exportSave(slot);
    if (text) download(saveFileName(slot, summary), text);
  };
  // the new game or the imported save into `slot`, once the player has picked it
  const put = (slot: number) => {
    if (!replacing) return;
    if (replacing.kind === 'import') store(replacing.text, slot);
    else startCareer(replacing.tutorial, slot);
  };
  const remove = (slot: number) => {
    deleteSave(slot);
    setConfirmDelete(null);
    setConfirmOpen(null);
    refresh();
  };
  const resume = (slot: number) => {
    if (resumeCareer(slot)) return;
    setError(`The save in slot ${slot} could not be read. It was kept as a backup; load another or start a new game.`);
    refresh();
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
          {profileForm ? null : (
            <button
              type="button"
              className={s.profileChip}
              onClick={() => {
                say({});
                setReplacing(null);
                setConfirmDelete(null);
                setEditingProfile(true);
              }}
              title={profile ? 'Edit your profile' : 'Create your profile'}
              data-profile-chip
            >
              <Avatar profile={profile} size={30} />
              <span className={s.profileChipText}>
                <strong>{profile ? profile.name : 'Create profile'}</strong>
                <span>{profile ? 'Edit profile' : 'Not set up yet'}</span>
              </span>
            </button>
          )}
        </div>
        <p className={s.pitch}>
          Start with a small van unit at Southfield. Dock the trucks, dispatch the forklifts, keep the racks stocked and every shipment on time, then grow
          into a warehouse for lorries, a distribution centre for artics, and a logistics network.
        </p>

        {profileForm ? (
          <section className={s.profileCard}>
            <ProfileEditor
              heading={profile ? 'Edit profile' : 'Create your profile'}
              intro={profile ? undefined : 'Pick the name and badge you play under. They show at the top of the screen in every game on this computer.'}
              submitLabel={profile ? 'Save' : 'Create profile'}
              cancelLabel={profile ? 'Cancel' : 'Skip for now'}
              onDone={() => setEditingProfile(false)}
              onCancel={() => {
                if (!profile) useProfileStore.getState().skip();
                setEditingProfile(false);
              }}
            />
          </section>
        ) : null}

        {latest && !replacing && !profileForm ? (
          <button type="button" className={s.continue} onClick={() => resume(latest.slot)} autoFocus={!replay}>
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

        {update && updateView ? (
          <div className={s.update} role="status">
            <IconSparkles size={16} />
            <span>{updateView.text}</span>
            {updateView.action ? (
              <Button size="sm" variant="secondary" onClick={() => runUpdateAction(update, updateView.action!)} data-update-action={updateView.action.kind}>
                {updateView.action.label}
              </Button>
            ) : null}
          </div>
        ) : null}

        {profileForm ? null : replacing ? (
          <div className={s.replaceNote} role="alert">
            <span>
              All {SAVE.slots} save slots are in use. Pick the career to replace with{' '}
              {replacing.kind === 'import' ? 'the imported save' : `your ${replacing.tutorial ? 'new game' : 'quick start'}`}.
            </span>
            <Button
              size="sm"
              variant="ghost"
              onClick={() => {
                setReplacing(null);
                setConfirmOpen(null);
              }}
            >
              Cancel
            </Button>
          </div>
        ) : (
          <>
            {replay ? (
              <p className={s.update} role="status" data-title-hint="replay">
                <IconGraduationCap size={16} />
                <span>
                  {canStore
                    ? 'Pick New game to play the guided first shift again as a practice run: it is not saved, and your career stays as you left it.'
                    : 'Pick New game to play the guided first shift again.'}
                </span>
              </p>
            ) : null}
            <div className={s.grid}>
              <button type="button" className={s.option} onClick={() => start(true)} autoFocus={!latest || replay}>
                <IconGraduationCap size={20} />
                <strong>New game</strong>
                <span>With a guided first-shift mission</span>
              </button>
              <button type="button" className={s.option} onClick={() => start(false)}>
                <IconFastForward size={20} />
                <strong>Quick start</strong>
                <span>Skip the tutorial, autopilot on</span>
              </button>
            </div>
          </>
        )}

        {used && !profileForm ? (
          <section className={s.slots} aria-label="Saved games">
            <h2 className={s.slotsTitle}>Saved games</h2>
            <ul>
              {slots.map(({ slot, summary, used: taken }) => {
                const newer = !!summary && summary.version > SAVE.version;
                const playedElsewhere = taken && elsewhere.includes(slot);
                return (
                  <li key={slot} className={cx(s.slot, !taken && s.slotEmpty)}>
                    <span className={s.slotNo}>{slot}</span>
                    <span className={s.slotText}>
                      {summary ? (
                        <>
                          <strong>
                            Day {summary.day} · {clockString(summary.clock)} · {where(summary)}
                          </strong>
                          <span>
                            {newer ? 'Saved by a newer version of WareFlow' : `Level ${summary.level} · ${fmtMoney(summary.cash)} · saved ${ago(summary.savedAt)}`}
                          </span>
                          {/* lines of their own, so the ellipsis on the line above never hides them */}
                          {summary.devToolsUsed ? <span title="This career was changed with the debug panel.">Developer tools used</span> : null}
                          {playedElsewhere ? (
                            <span className={s.slotOpen} title="Replacing or deleting it here stops that tab saving it.">
                              Open in another tab
                            </span>
                          ) : null}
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
                        confirmOpen === slot ? (
                          <span className={s.confirm}>
                            Replace anyway?
                            <Button size="sm" variant="ghost" onClick={() => setConfirmOpen(null)}>
                              Keep
                            </Button>
                            <Button size="sm" variant="danger" onClick={() => put(slot)}>
                              Replace
                            </Button>
                          </span>
                        ) : (
                          <Button
                            size="sm"
                            variant={taken ? 'danger' : 'primary'}
                            onClick={() => {
                              // a slot shown empty that another tab has filled since: show it as it is, to be replaced on purpose
                              if (!taken && saveSlots()[slot - 1]?.used) refresh();
                              else if (taken) unlessOpenElsewhere(slot, () => put(slot));
                              else put(slot);
                            }}
                          >
                            {taken ? 'Replace' : 'Use'}
                          </Button>
                        )
                      ) : confirmDelete === slot ? (
                        <span className={s.confirm}>
                          {confirmOpen === slot ? 'Delete anyway?' : 'Delete?'}
                          <Button
                            size="sm"
                            variant="ghost"
                            onClick={() => {
                              setConfirmDelete(null);
                              setConfirmOpen(null);
                            }}
                          >
                            Keep
                          </Button>
                          <Button
                            size="sm"
                            variant="danger"
                            onClick={() => {
                              if (confirmOpen === slot) remove(slot);
                              else unlessOpenElsewhere(slot, () => remove(slot));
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
                          {summary ? (
                            <button
                              type="button"
                              className={s.slotIcon}
                              aria-label={`Export the save in slot ${slot} to a file`}
                              title="Export to a file"
                              onClick={() => exportSlot(slot, summary)}
                            >
                              <IconArrowDownToLine size={15} />
                            </button>
                          ) : null}
                          <button
                            type="button"
                            className={cx(s.slotIcon, s.slotDelete)}
                            aria-label={`Delete the save in slot ${slot}`}
                            title="Delete this save"
                            onClick={() => {
                              setConfirmOpen(null);
                              setConfirmDelete(slot);
                            }}
                          >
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
          <p className={s.error} role="alert">
            <IconTriangleAlert size={14} /> {error}
          </p>
        ) : null}
        {notice ? (
          <p className={s.notice} role="status">
            <IconCircleCheck size={14} /> {notice}
          </p>
        ) : null}

        <footer className={s.footer}>
          <span className={s.keys}>
            <Kbd>LMB</Kbd> select <Kbd>RMB</Kbd> orders <Kbd>Drag</Kbd> pan <Kbd>Wheel</Kbd> zoom <Kbd>Space</Kbd> pause
          </span>
        </footer>
        <div className={s.meta}>
          <span className={s.version}>Version {APP_VERSION}</span>
          {!used && !desktop ? (
            <span className={s.note}>{canStore ? `Progress saves automatically ${IN_DESKTOP_APP ? 'on this computer' : 'in this browser'}.` : 'Saving is unavailable in this browser window.'}</span>
          ) : null}
          <span className={s.footerActions}>
            {canStore ? (
              <>
                <input ref={fileInput} type="file" accept=".json,application/json" hidden onChange={onFile} data-import-input />
                <Button size="sm" variant="ghost" icon={IconArrowUpFromLine} onClick={() => fileInput.current?.click()} title="Add a save exported from WareFlow">
                  Import save
                </Button>
              </>
            ) : null}
            {desktop ? (
              <Button size="sm" variant="ghost" icon={IconLogOut} onClick={() => desktop?.quit()} data-desktop-quit>
                Quit
              </Button>
            ) : null}
          </span>
        </div>
      </div>
    </div>
  );
}
