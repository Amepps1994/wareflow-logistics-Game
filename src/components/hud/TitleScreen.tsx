import { useMemo, useState } from 'react';
import { useGameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { deleteSave, loadGame, saveSummary, storageAvailable } from '../../game/save/saveSystem';
import { siteDef } from '../../game/config/sites';
import { clockString, fmtMoney } from '../../utils/format';
import { Button, Kbd } from '../ui/primitives';
import { IconPlay, IconRotateCcw, IconGraduationCap, IconFastForward, IconTriangleAlert } from '../ui/icons';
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

/** The Windows desktop app serves the game from wareflow://game/ (desktop/main.mjs). */
const IN_DESKTOP_APP = typeof location !== 'undefined' && location.protocol === 'wareflow:';

/** Main menu: Continue / New game / Reset save. The live world idles behind it. */
export function TitleScreen() {
  // read again after the save is deleted or found unreadable
  const [summary, setSummary] = useState(saveSummary);
  const canStore = useMemo(() => storageAvailable(), []);
  const [confirm, setConfirm] = useState(false);
  const [error, setError] = useState('');

  const start = (tutorial: boolean) => {
    audio.unlock();
    useUiStore.getState().select(null);
    useUiStore.getState().trackShipment(tutorial ? 'SHP-78466' : null);
    useGameStore.getState().newGame({ tutorial });
    useUiStore.getState().requestCamera({ kind: 'reset' });
  };
  const resume = () => {
    audio.unlock();
    const res = loadGame();
    if (!res) {
      setError('That save could not be read. It was kept as a backup; start a new game instead.');
      setSummary(saveSummary());
      return;
    }
    const ui = useUiStore.getState();
    ui.updateSettings(res.settings);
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

        {summary ? (
          <button type="button" className={s.continue} onClick={resume} autoFocus>
            <span className={s.continueIcon}>
              <IconPlay size={18} />
            </span>
            <span className={s.continueText}>
              <strong>Continue</strong>
              <span>
                Day {summary.day} · {clockString(summary.clock)} · {fmtMoney(summary.cash)} · {siteDef(summary.siteId).short}
                {summary.sites > 1 ? ` + ${summary.sites - 1} more site${summary.sites > 2 ? 's' : ''}` : ''} · level {summary.level}
              </span>
              <small>Saved {ago(summary.savedAt)}</small>
            </span>
          </button>
        ) : null}

        <div className={s.grid}>
          <button type="button" className={s.option} onClick={() => start(true)} autoFocus={!summary}>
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

        {error ? (
          <p className={s.error}>
            <IconTriangleAlert size={14} /> {error}
          </p>
        ) : null}

        <footer className={s.footer}>
          <span className={s.keys}>
            <Kbd>LMB</Kbd> select <Kbd>RMB</Kbd> orders <Kbd>Drag</Kbd> pan <Kbd>Wheel</Kbd> zoom <Kbd>Space</Kbd> pause
          </span>
          {summary ? (
            confirm ? (
              <span className={s.confirm}>
                Delete the save?
                <Button size="sm" variant="ghost" onClick={() => setConfirm(false)}>
                  Keep
                </Button>
                <Button
                  size="sm"
                  variant="danger"
                  onClick={() => {
                    deleteSave();
                    setConfirm(false);
                    setSummary(saveSummary());
                  }}
                >
                  Delete
                </Button>
              </span>
            ) : (
              <Button size="sm" variant="ghost" icon={IconRotateCcw} onClick={() => setConfirm(true)}>
                Reset save
              </Button>
            )
          ) : (
            <span className={s.note}>{canStore ? `Progress saves automatically ${IN_DESKTOP_APP ? 'on this computer' : 'in this browser'}.` : 'Saving is unavailable in this browser window.'}</span>
          )}
        </footer>
      </div>
    </div>
  );
}
