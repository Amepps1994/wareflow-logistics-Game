/**
 * The developer tools: the debug panel (spawn trucks, add cash, level up,
 * finish tasks) and Settings → Developer tools, which shows it. The dev server
 * always has them. A shipped build offers them only when asked for, with
 * `?devtools` in the browser build's address or the desktop app started with
 * --dev-tools, so they are not one switch away in the game players buy. A
 * career they changed keeps the mark (Progress.devToolsUsed, shown on its
 * saved game), so achievements and leaderboards can leave it out.
 */
import { desktop } from './desktop';

export interface DevToolsAsk {
  /** The Vite dev server. */
  dev: boolean;
  /** The page address's query string. */
  search: string;
  /** The desktop app was started with --dev-tools. */
  desktopFlag: boolean;
}

export function devToolsOffered({ dev, search, desktopFlag }: DevToolsAsk): boolean {
  return dev || desktopFlag || new URLSearchParams(search).has('devtools');
}

/** Whether this copy offers the developer tools. */
export const DEV_TOOLS = devToolsOffered({
  dev: import.meta.env?.DEV === true,
  search: typeof location !== 'undefined' ? location.search : '',
  desktopFlag: desktop?.devTools === true,
});
