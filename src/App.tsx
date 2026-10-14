import { useCallback, useRef } from 'react';
import { GameViewport } from './components/game/GameViewport';
import { TopBar, useCloseOverlaysOnOutsideClick } from './components/ui/TopBar';
import { KpiStrip } from './components/hud/KpiStrip';
import { CameraToolbar } from './components/hud/CameraToolbar';
import { CleanViewChip } from './components/hud/CleanViewChip';
import { ShipmentTracking } from './components/hud/ShipmentTracking';
import { RightColumn } from './components/hud/RightColumn';
import { LeftStack } from './components/hud/LeftStack';
import { Toasts } from './components/hud/Toasts';
import { ContextMenu, CommandPing } from './components/hud/ContextMenu';
import { TitleScreen } from './components/hud/TitleScreen';
import { HelpOverlay, GameOverOverlay, OpenElsewhereBanner } from './components/hud/Overlays';
import { GoalsOverlay } from './components/hud/Goals';
import { DebugPanel } from './components/hud/DebugPanel';
import { FpsMeter } from './components/hud/FpsMeter';
import { buildContextMenu } from './components/hud/actions';
import { useGameStore } from './stores/gameStore';
import { useUiStore } from './stores/uiStore';
import { DEV_TOOLS } from './game/devTools';
import { useKeyboardShortcuts } from './hooks/useKeyboardShortcuts';
import { useAutosave } from './hooks/useAutosave';
import { useHudLayout } from './hooks/useHudLayout';
import { useDocumentSettings } from './hooks/useDocumentSettings';
import { useGameFlow } from './hooks/useGameFlow';
import { usePauseInBackground } from './hooks/usePauseInBackground';
import { usePauseForDecisions } from './hooks/usePauseForDecisions';
import type { WorldRenderer } from './game/render/WorldRenderer';
import s from './App.module.css';

/**
 * Screen composition: the Three.js world fills the window and the HUD panels
 * float around its edges. The simulation and renderer live outside React; the
 * HUD reads them through small selectors (see hooks/useSim).
 *
 * The HUD root carries data-hud-mode ("full" or the clean Warehouse View) and
 * data-selected while something is selected; App.module.css hides the panels
 * from those attributes and the layout hooks measure what is left.
 */
export function App() {
  const started = useGameStore((g) => g.started);
  const devTools = useUiStore((u) => u.settings.devTools);
  const hudMode = useUiStore((u) => u.hudMode);
  const selected = useUiStore((u) => u.selection !== null);
  const root = useRef<HTMLElement>(null);

  useDocumentSettings();
  useKeyboardShortcuts();
  useAutosave();
  useHudLayout(root);
  useGameFlow();
  usePauseInBackground();
  usePauseForDecisions();
  useCloseOverlaysOnOutsideClick();

  const onReady = useCallback((r: WorldRenderer) => {
    r.onContext = (pick, screen) => {
      if (!useGameStore.getState().started) return;
      const menu = buildContextMenu(pick, screen);
      useUiStore.getState().openContextMenu(menu ? { ...menu, x: screen.x, y: screen.y } : null);
    };
  }, []);

  return (
    <main ref={root} className={s.app}>
      <GameViewport onReady={onReady} />
      {started ? (
        <div className={s.hud} data-hud-mode={hudMode} data-selected={selected ? '' : undefined}>
          <TopBar />
          <KpiStrip />
          <CameraToolbar />
          <CleanViewChip />
          <LeftStack />
          <RightColumn />
          <ShipmentTracking />
          <Toasts />
          <FpsMeter />
          {DEV_TOOLS && (import.meta.env.DEV || devTools) ? <DebugPanel /> : null}
          <ContextMenu />
          <CommandPing />
          <HelpOverlay />
          <GoalsOverlay />
          <GameOverOverlay />
          <OpenElsewhereBanner />
        </div>
      ) : (
        <TitleScreen />
      )}
    </main>
  );
}
