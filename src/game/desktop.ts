/**
 * The Windows desktop app (desktop/main.mjs) serves the game from
 * wareflow://game/ and gives the page a small bridge (desktop/preload.cjs) for
 * what a web page cannot do itself: fullscreen, the interface size,
 * quitting and asking GitHub for a newer release. In a browser `desktop` is
 * null and none of this shows.
 */
export interface DesktopState {
  fullscreen: boolean;
  /** Interface size: the page zoom, 1 = 100%. */
  zoom: number;
}

/** A published release newer than this copy. */
export interface UpdateInfo {
  version: string;
  /** Its GitHub release page. */
  url: string;
}

export interface DesktopBridge {
  getState(): Promise<DesktopState>;
  setFullscreen(on: boolean): void;
  setZoom(factor: number): void;
  quit(): void;
  /** Called when the window changes (F11, Ctrl+= and so on); returns an unsubscribe. */
  onState(cb: (state: DesktopState) => void): () => void;
  /** The newest release if it is newer than this copy; null when up to date, offline or run from source. */
  checkForUpdate?(): Promise<UpdateInfo | null>;
}

export const IN_DESKTOP_APP = typeof location !== 'undefined' && location.protocol === 'wareflow:';

export const desktop: DesktopBridge | null = (typeof window !== 'undefined' && (window as { wareflowDesktop?: DesktopBridge }).wareflowDesktop) || null;

/** Interface sizes on offer (Ctrl+= and Ctrl+- step through the same list in desktop/main.mjs). */
export const ZOOM_STEPS = [0.8, 0.9, 1, 1.1, 1.25] as const;
