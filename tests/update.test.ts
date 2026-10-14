import { test } from 'node:test';
import assert from 'node:assert/strict';
import { describeUpdate } from '../src/game/ui-model/update';
import type { UpdateInfo } from '../src/game/desktop';

const found = (over: Partial<UpdateInfo> = {}): UpdateInfo => ({
  version: '1.3.0',
  url: 'https://github.com/Amepps1994/wareflow-releases/releases/tag/v1.3.0',
  state: 'available',
  percent: 0,
  canInstall: true,
  installsOnQuit: true,
  ...over,
});

test('the installed app offers to download a newer version', () => {
  const v = describeUpdate(found(), '1.2.0');
  assert.match(v.text, /1\.3\.0 is out\. You have 1\.2\.0/);
  assert.deepEqual(v.action, { kind: 'download', label: 'Update' });
});

test('the portable copy links to the release page instead', () => {
  assert.deepEqual(describeUpdate(found({ canInstall: false }), '1.2.0').action, { kind: 'page', label: 'Get it' });
});

test('a download shows how far it has got, with nothing to press', () => {
  const v = describeUpdate(found({ state: 'downloading', percent: 42 }), '1.2.0');
  assert.match(v.text, /42%/);
  // quitting before the download finishes installs nothing
  assert.match(v.text, /Once it has finished/);
  assert.equal(v.action, null);
});

test('a downloaded version installs on quit, or now with a restart', () => {
  const v = describeUpdate(found({ state: 'ready', percent: 100 }), '1.2.0');
  assert.match(v.text, /installs when you quit/);
  assert.deepEqual(v.action, { kind: 'restart', label: 'Restart now' });
});

test('a failed download can be tried again in the installed app', () => {
  assert.deepEqual(describeUpdate(found({ state: 'failed' }), '1.2.0').action, { kind: 'download', label: 'Try again' });
  // a copy that cannot install has only the release page
  assert.deepEqual(describeUpdate(found({ state: 'failed', canInstall: false }), '1.2.0').action, { kind: 'page', label: 'Get it' });
});

test('with Automatic updates turned off mid-download, the notice no longer promises an install on quit', () => {
  const downloading = describeUpdate(found({ state: 'downloading', percent: 42, installsOnQuit: false }), '1.2.0');
  assert.doesNotMatch(downloading.text, /installs when you quit/);
  assert.match(downloading.text, /only with Restart now/);
  const ready = describeUpdate(found({ state: 'ready', percent: 100, installsOnQuit: false }), '1.2.0');
  assert.doesNotMatch(ready.text, /installs when you quit/);
  assert.match(ready.text, /Automatic updates are off, so it installs only with Restart now/);
  assert.deepEqual(ready.action, { kind: 'restart', label: 'Restart now' });
});
