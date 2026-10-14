// desktop/updates.mjs with Electron and electron-updater stood in for: whether a downloaded update
// installs as the game quits (the autoInstallOnAppQuit flag electron-updater's own quit handler reads).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { EventEmitter } from 'node:events';
import * as nodeModule from 'node:module';

type Prefs = { check: boolean; auto: boolean };
type Status = { state: string; installsOnQuit: boolean };
type Updates = {
  setUpUpdates(options: { feed: string | null; selfCheck: boolean; portable: boolean; onChange: (status: Status | null) => void }): void;
  setUpdatePrefs(prefs: Prefs): void;
  checkForUpdate(auto: boolean): Promise<Status | null>;
  installUpdate(): void;
};

class FakeUpdater {
  static last: FakeUpdater;
  autoInstallOnAppQuit = false;
  download: { resolve: () => void; reject: (err: Error) => void } | null = null;
  constructor() {
    FakeUpdater.last = this;
  }
  on() {}
  checkForUpdates() {
    return Promise.resolve({ isUpdateAvailable: true, updateInfo: { version: '9.0.0' } });
  }
  downloadUpdate() {
    return new Promise<void>((resolve, reject) => (this.download = { resolve, reject }));
  }
}

const app = new EventEmitter() as EventEmitter & { isPackaged: boolean; getPath(): string };
Object.assign(app, { isPackaged: true, getPath: () => '' });
Object.assign(globalThis, { wareflowFakes: { app, session: { defaultSession: { flushStorageData() {} } }, updater: { NsisUpdater: FakeUpdater } } });
const fakes: Record<string, string> = {
  electron: 'export const { app, session } = globalThis.wareflowFakes;',
  'electron-updater': 'export default globalThis.wareflowFakes.updater;',
};
// registerHooks is in Node 22.15 and later
nodeModule.registerHooks?.({
  resolve: (specifier, context, next) =>
    specifier in fakes ? { url: `data:text/javascript,${encodeURIComponent(fakes[specifier]!)}`, shortCircuit: true } : next(specifier, context),
});

const tick = () => new Promise((r) => setTimeout(r, 0));
let loads = 0;
/** The status last sent to the page, which its update notice describes. */
let shown: Status | null = null;
/** A fresh copy of desktop/updates.mjs, set up as the installed game sets it up. */
async function launch(prefs: Prefs): Promise<Updates> {
  app.removeAllListeners();
  const updates = (await import(`${new URL('../desktop/updates.mjs', import.meta.url).href}?launch=${++loads}`)) as Updates;
  updates.setUpUpdates({ feed: null, selfCheck: false, portable: false, onChange: (status) => (shown = status) });
  updates.setUpdatePrefs(prefs);
  return updates;
}
/** Whether the downloaded update installs as the game quits now, which the notice must say too. */
function installsOnQuit() {
  app.emit('will-quit');
  assert.equal(shown?.installsOnQuit, FakeUpdater.last.autoInstallOnAppQuit, 'the notice says otherwise');
  return FakeUpdater.last.autoInstallOnAppQuit;
}

test('Try again with Automatic updates on, then switching them off, keeps the update from installing on quit', { skip: !nodeModule.registerHooks }, async () => {
  const updates = await launch({ check: true, auto: true });
  assert.equal((await updates.checkForUpdate(true))?.state, 'downloading');
  FakeUpdater.last.download!.reject(new Error('net::ERR_NETWORK_CHANGED'));
  await tick();
  updates.installUpdate(); // Try again
  updates.setUpdatePrefs({ check: true, auto: false });
  FakeUpdater.last.download!.resolve();
  await tick();
  assert.equal(installsOnQuit(), false);
});

test('an update the player pressed Update for with Automatic updates off still installs on quit, after a Try again', { skip: !nodeModule.registerHooks }, async () => {
  const updates = await launch({ check: true, auto: false });
  assert.equal((await updates.checkForUpdate(false))?.state, 'available');
  updates.installUpdate(); // Update
  FakeUpdater.last.download!.reject(new Error('net::ERR_NETWORK_CHANGED'));
  await tick();
  updates.installUpdate(); // Try again
  FakeUpdater.last.download!.resolve();
  await tick();
  assert.equal(installsOnQuit(), true);
  // Check for updates off keeps it out either way
  updates.setUpdatePrefs({ check: false, auto: false });
  assert.equal(installsOnQuit(), false);
});
