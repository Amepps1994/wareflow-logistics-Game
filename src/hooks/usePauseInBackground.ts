/**
 * Pause in background (Settings → Game): when the game window loses focus
 * (alt-tab, another window in front, minimised) the game pauses, so trucks do
 * not pile up and clients do not walk away while nobody is watching. Coming
 * back resumes at the speed it was running, unless the game was already
 * paused, has gone back to the title screen or was opened in another tab
 * meanwhile (it stays paused then, see useAutosave).
 */
import { useEffect } from 'react';
import { useGameStore } from '../stores/gameStore';
import { useUiStore } from '../stores/uiStore';

export function usePauseInBackground(): void {
  useEffect(() => {
    let autoPaused = false;
    const away = () => {
      const g = useGameStore.getState();
      if (!useUiStore.getState().settings.pauseInBackground || !g.started || g.speed === 0) return;
      g.setSpeed(0);
      autoPaused = true;
    };
    const back = () => {
      if (!autoPaused) return;
      autoPaused = false;
      const g = useGameStore.getState();
      if (g.started && g.speed === 0 && !g.openElsewhere) g.setSpeed(g.resumeSpeed);
    };
    const onVisibility = () => {
      if (document.visibilityState === 'hidden') away();
      else if (document.hasFocus()) back();
    };
    window.addEventListener('blur', away);
    window.addEventListener('focus', back);
    document.addEventListener('visibilitychange', onVisibility);
    return () => {
      window.removeEventListener('blur', away);
      window.removeEventListener('focus', back);
      document.removeEventListener('visibilitychange', onVisibility);
    };
  }, []);
}
