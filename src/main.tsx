import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
// fonts ship with the game (no font CDN), so it looks the same offline and in the desktop app
import '@fontsource/barlow/400.css';
import '@fontsource/barlow/500.css';
import '@fontsource/barlow/600.css';
import '@fontsource/barlow/700.css';
import '@fontsource/barlow/800.css';
import '@fontsource/barlow-semi-condensed/500.css';
import '@fontsource/barlow-semi-condensed/600.css';
import '@fontsource/barlow-semi-condensed/700.css';
import './styles/tokens.css';
import './styles/global.css';
import { App } from './App';
import { useGameStore } from './stores/gameStore';
import { useUiStore } from './stores/uiStore';
import { activeSaveSlot, claimSlot, makeSaveFile, restoreSave, setActiveSaveSlot, withDeviceSettings } from './game/save/saveSystem';

/**
 * Optional live-update hook. When WareFlow is published as a hosted page, the
 * page viewer can swap in a newer version while someone is playing; it calls
 * our snapshot on the way out and hands the data back on the way in, so the
 * running game resumes instead of restarting. Outside such a viewer
 * `window.claude` is undefined and the game simply starts.
 */
interface LiveUpdateHook {
  snapshot?: (capture: () => unknown) => void;
  ready?: (start: (data: unknown) => void) => void;
  data?: unknown;
}

const hook = (window as unknown as { claude?: { hot?: LiveUpdateHook } }).claude?.hot;

function start(data: unknown): void {
  const { save, slot } = (data as { save?: unknown; slot?: number } | null | undefined) ?? {};
  const restored = save ? restoreSave(save) : null;
  if (restored) {
    if (typeof slot === 'number') setActiveSaveSlot(slot);
    // the new page is a new tab as far as the slot knows (saveSystem.claimSlot)
    claimSlot();
    const ui = useUiStore.getState();
    ui.updateSettings(withDeviceSettings(restored.settings, ui.settings));
    useGameStore.getState().loadNetwork([restored.state, ...restored.others], restored.selectedSite);
  }
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <App />
    </StrictMode>,
  );
}

try {
  hook?.snapshot?.(() => {
    const g = useGameStore.getState();
    // a practice run lives in no slot (the active one is its career's), and a career another tab took over is
    // saved there: the new version opens on the title screen for those, like after a bankruptcy
    if (!g.started || g.network.gameOver || g.practice || g.openElsewhere) return {};
    const active = g.network.active.state;
    return { save: makeSaveFile(active, useUiStore.getState().settings, g.network.states.filter((s) => s !== active)), slot: activeSaveSlot() };
  });
} catch {
  /* the hook is optional */
}

if (hook?.ready) hook.ready(start);
else start(hook?.data ?? {});
