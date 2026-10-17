/**
 * The Windows desktop app (desktop/main.mjs) serves the game from
 * wareflow://game/ and gives the page a small bridge (desktop/preload.cjs) for
 * what a web page cannot do itself: fullscreen, the interface size,
 * quitting, updates (desktop/updates.mjs) and how an exported save went. In
 * a browser `desktop` is null and none of this shows; the Steam build, which
 * Steam updates, has no update calls.
 */
export interface DesktopState {
  fullscreen: boolean;
  /** Interface size: the page zoom, 1 = 100%. */
  zoom: number;
}

/** A published release newer than this copy, and how far this copy has got with it. */
export interface UpdateInfo {
  version: string;
  /** Its GitHub release page. */
  url: string;
  /**
   * available: out, not downloaded yet; downloading; ready: downloaded and
   * checked, waiting for the game to quit (or Restart now); failed: the
   * download did not work, and can be tried again.
   */
  state: 'available' | 'downloading' | 'ready' | 'failed';
  /** How much of the download is done, 0–100. */
  percent: number;
  /** False in the portable .exe, which can't replace itself: it links to the release page. */
  canInstall: boolean;
  /**
   * Once downloaded it installs when the game quits: Automatic updates is on,
   * or the player pressed Update for it. Off, only Restart now installs it.
   */
  installsOnQuit: boolean;
}

/** How an exported save went once its Save dialog closed: written, cancelled, or interrupted (nothing written). */
export interface ExportResult {
  state: 'completed' | 'cancelled' | 'interrupted';
  /** The file it was written to, when completed. */
  file: string;
}

export interface DesktopBridge {
  /** This copy's version. */
  version?: string;
  /** Whether this copy downloads and installs new versions itself (the installed app, not the portable .exe). */
  canInstallUpdates?: boolean;
  /** Started with --dev-tools: the developer tools are on offer (src/game/devTools.ts). */
  devTools?: boolean;
  getState(): Promise<DesktopState>;
  setFullscreen(on: boolean): void;
  setZoom(factor: number): void;
  quit(): void;
  /** Called when the window changes (F11, Ctrl+= and so on); returns an unsubscribe. */
  onState(cb: (state: DesktopState) => void): () => void;
  /**
   * The newest release if it is newer than this copy; null when up to date,
   * offline or run from source. The first call asks GitHub, once per launch;
   * with `auto` the installed app starts downloading what it found.
   */
  checkForUpdate?(auto: boolean): Promise<UpdateInfo | null>;
  /** Available: download it. Failed: try the download again. Ready: restart into the new version now. */
  installUpdate?(): void;
  /**
   * The Check for updates and Automatic updates switches, sent whenever they
   * change: the desktop app reads them as the game quits to decide whether a
   * downloaded update installs then.
   */
  setUpdatePrefs?(prefs: { check: boolean; auto: boolean }): void;
  /** Called as the update moves on (found, downloading, ready); returns an unsubscribe. */
  onUpdate?(cb: (info: UpdateInfo | null) => void): () => void;
  /** Called when an export's Save dialog has closed (the desktop app has no download bar to say so); returns an unsubscribe. */
  onExportDone?(cb: (result: ExportResult) => void): () => void;
  /** Write what localStorage holds to disk now (flushSaves). */
  flushStorage?(): void;
  /** An achievement was earned (config/achievements.ts id): a Steam build unlocks it there; other copies need do nothing. */
  achievement?(id: string): void;
}

export const IN_DESKTOP_APP = typeof location !== 'undefined' && location.protocol === 'wareflow:';

export const desktop: DesktopBridge | null = (typeof window !== 'undefined' && (window as { wareflowDesktop?: DesktopBridge }).wareflowDesktop) || null;

/**
 * After a save: in the desktop app, have Chromium write localStorage to disk now. It otherwise
 * commits a few seconds later, and a game ended in that time (Task Manager, a forced shutdown, a
 * crash) comes back without that save: measured, a write is lost to a kill up to 4 s after it, and
 * kept with this. A browser keeps its own timing. Looked up when called, so tests can stand in.
 */
export function flushSaves(): void {
  try {
    (globalThis as { wareflowDesktop?: DesktopBridge }).wareflowDesktop?.flushStorage?.();
  } catch {
    /* the save itself is made: this only hurries it to disk */
  }
}

/** Interface sizes on offer (Ctrl+= and Ctrl+- step through the same list in desktop/main.mjs). */
export const ZOOM_STEPS = [0.8, 0.9, 1, 1.1, 1.25] as const;
