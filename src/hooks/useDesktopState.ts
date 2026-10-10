/**
 * The desktop window's fullscreen and interface-size state, kept current when
 * F11 or Ctrl+= change it (null in a browser, where there is no such window).
 */
import { useEffect, useState } from 'react';
import { desktop, type DesktopState } from '../game/desktop';

export function useDesktopState(): DesktopState | null {
  const [state, setState] = useState<DesktopState | null>(null);
  useEffect(() => {
    if (!desktop) return;
    let live = true;
    void desktop.getState().then((s) => {
      if (live) setState(s);
    });
    const off = desktop.onState(setState);
    return () => {
      live = false;
      off();
    };
  }, []);
  return state;
}
