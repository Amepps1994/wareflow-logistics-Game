import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './styles/tokens.css';
import './styles/global.css';
import { App } from './App';
import { useGameStore } from './stores/gameStore';
import { useUiStore } from './stores/uiStore';
import { makeSaveFile, restoreSave } from './game/save/saveSystem';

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
  const save = (data as { save?: unknown } | null | undefined)?.save;
  const restored = save ? restoreSave(save) : null;
  if (restored) {
    useUiStore.getState().updateSettings(restored.settings);
    useGameStore.getState().loadState(restored.state);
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
    if (!g.started || g.sim.state.gameOver) return {};
    return { save: makeSaveFile(g.sim.state, useUiStore.getState().settings) };
  });
} catch {
  /* the hook is optional */
}

if (hook?.ready) hook.ready(start);
else start(hook?.data ?? {});
