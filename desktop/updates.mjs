/**
 * Updates for the Windows app (used by main.mjs). Once per launch the game asks
 * GitHub for the newest release: electron-updater reads the latest.yml that
 * .github/workflows/windows.yml publishes with every v* tag on the public
 * download repo (the publish section of electron-builder.yml). The installed copy
 * then downloads the new installer in the background (straight away with
 * automatic updates on, the default; when the player presses Update with them
 * off), checks it against the SHA-512 in latest.yml, and runs it silently when
 * the game quits, or at once with Restart now, which also starts the new
 * version. The installer replaces the game's files and nothing else, so the
 * saves in %APPDATA%\WareFlow carry over. The portable .exe can't replace
 * itself: it only says a newer version is out and links to its release page.
 *
 * What electron-updater did is written to update.log next to the save (afresh
 * each launch), so an update that never arrives can be looked into.
 */
import { app, session } from 'electron';
import electronUpdater from 'electron-updater';
import { appendFileSync, mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';

const { NsisUpdater } = electronUpdater;

/** Where releases are published, one per v* tag: the public repo in electron-builder.yml's publish section. */
const RELEASES = 'https://github.com/Amepps1994/wareflow-releases/releases';

/**
 * A newer release and how far this copy has got with it (src/game/desktop.ts
 * describes it for the page).
 * @typedef {{ version: string, url: string, state: 'available' | 'downloading' | 'ready' | 'failed', percent: number, canInstall: boolean }} UpdateStatus
 */

/** @type {InstanceType<typeof NsisUpdater> | null} */
let updater = null;
/** @type {UpdateStatus | null} */
let status = null;
/** @type {Promise<void> | null} */
let checked = null;
let canInstall = false;
let restarting = false;
/** @type {(status: UpdateStatus | null) => void} */
let onChange = () => undefined;

function set(next) {
  status = next;
  onChange(status);
}

/** electron-updater's messages, in update.log next to the save. */
function fileLogger() {
  const file = path.join(app.getPath('userData'), 'update.log');
  let fresh = true;
  const write = (level) => (message) => {
    const line = `${new Date().toISOString()} ${level} ${message instanceof Error ? (message.stack ?? message.message) : String(message)}\n`;
    try {
      if (fresh) writeFileSync(file, line);
      else appendFileSync(file, line);
      fresh = false;
    } catch {
      /* the log is only a help */
    }
  };
  return { info: write('info'), warn: write('warn'), error: write('error') };
}

/**
 * Sets up updates for this launch. `feed` is a folder URL with a latest.yml
 * and the installer that stands in for GitHub (run from source, or in the
 * update self-test); without one only the packaged app asks GitHub, and never
 * during a self-check.
 * @param {{ feed: string | null, selfCheck: boolean, portable: boolean, onChange: (status: UpdateStatus | null) => void }} options
 */
export function setUpUpdates(options) {
  onChange = options.onChange;
  if (!options.feed && (!app.isPackaged || options.selfCheck)) return;
  // a Mac build can only replace itself once it is signed and notarised, which it isn't yet
  if (process.platform === 'darwin') return;
  canInstall = !options.portable;
  updater = new NsisUpdater();
  updater.logger = fileLogger();
  updater.autoDownload = false;
  updater.autoInstallOnAppQuit = canInstall;
  updater.disableWebInstaller = true;
  if (options.feed) {
    mkdirSync(app.getPath('userData'), { recursive: true });
    const config = path.join(app.getPath('userData'), 'update-feed.yml');
    writeFileSync(config, `provider: generic\nurl: ${JSON.stringify(options.feed)}\nupdaterCacheDirName: wareflow-updater-test\n`);
    updater.updateConfigPath = config;
    updater.forceDevUpdateConfig = true;
    // a plain file server: no range requests, so always the whole installer
    updater.disableDifferentialDownload = true;
  }
  let logged = -1;
  updater.on('download-progress', (progress) => {
    const percent = Math.floor(progress.percent);
    if (Math.floor(percent / 10) > logged) {
      logged = Math.floor(percent / 10);
      updater?.logger?.info(`Downloaded ${percent}% of ${(progress.total / 1e6).toFixed(1)} MB at ${(progress.bytesPerSecond / 1e6).toFixed(1)} MB/s`);
    }
    if (status?.state === 'downloading' && percent !== status.percent) set({ ...status, percent });
  });
  // the save the page made on its way out is on disk before the installer starts replacing files
  app.on('will-quit', () => {
    if (status?.state === 'ready') session.defaultSession.flushStorageData();
  });
}

/** Whether this copy can download and install a new version itself (the installed app, not the portable .exe). */
export const canInstallUpdates = () => !!updater && canInstall;

function download() {
  if (!updater || status?.state !== 'available' || !status.canInstall) return;
  set({ ...status, state: 'downloading', percent: 0 });
  updater.downloadUpdate().then(
    () => set({ ...status, state: 'ready', percent: 100 }),
    () => set({ ...status, state: 'failed' }),
  );
}

/**
 * The newer release, if there is one. The first call asks GitHub; offline, with
 * no release yet or on any error the answer is null (update.log says why).
 * With `auto` the installed copy starts downloading what was found.
 * @param {boolean} auto
 */
export async function checkForUpdate(auto) {
  if (!updater) return null;
  checked ??= updater.checkForUpdates().then(
    (result) => {
      if (!result?.isUpdateAvailable) return;
      const version = result.updateInfo.version;
      set({ version, url: `${RELEASES}/tag/v${version}`, state: 'available', percent: 0, canInstall });
    },
    () => undefined,
  );
  await checked;
  if (auto) download();
  return status;
}

/** Update: download the newer version. Restart now: install the downloaded one and start it. */
export function installUpdate() {
  if (status?.state === 'available') download();
  // once only: a second quitAndInstall would make electron-updater start another installer as the game quits
  else if (status?.state === 'ready' && updater && !restarting) {
    restarting = true;
    session.defaultSession.flushStorageData();
    updater.quitAndInstall(true, true);
  }
}
