// scripts/steampipe-scripts.mjs: the SteamPipe build scripts it writes from steam/steamworks-templates/,
// and the IDs and branches it refuses. It never uploads; these tests write nothing.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

type Helper = {
  vdfString(s: string): string;
  vdfFolder(p: string): string;
  fillTemplate(text: string, values: Record<string, string>, header: string[]): string;
  checkIds(o: { app?: string; depot?: string; branch?: string }): string | null;
};
const h = (await import(new URL('../scripts/steampipe-scripts.mjs', import.meta.url).href)) as Helper;
const template = (name: string) => readFileSync(new URL(`../steam/steamworks-templates/${name}`, import.meta.url), 'utf8');

const VALUES = {
  STEAM_APP_ID: '1234560',
  WINDOWS_DEPOT_ID: '1234561',
  BUILD_DESCRIPTION: 'WareFlow 1.4.0 abc1234 preview',
  PREVIEW: '1',
  SET_LIVE_BRANCH: '',
  CONTENT_ROOT: h.vdfString('C:\\Games dev\\wareflow\\release-steam\\win-unpacked\\'),
  BUILD_OUTPUT: h.vdfString('C:\\Games dev\\wareflow\\release-steam\\steampipe\\output\\'),
};

test('the templates hold placeholders only, and fill into scripts with every one replaced', () => {
  const app = template('app_build.template.vdf');
  const depot = template('depot_build.template.vdf');
  assert.doesNotMatch(app + depot, /"\d{3,}"/, 'no real-looking ID is written into a template');
  const filled = h.fillTemplate(app, VALUES, ['Written for a test.']);
  assert.match(filled, /^\/\/ Written for a test\.\n"AppBuild"/, 'the template header is replaced');
  assert.doesNotMatch(filled, /TEMPLATE/);
  assert.match(filled, /"AppID" "1234560"/);
  assert.match(filled, /"Preview" "1"/);
  assert.match(filled, /"ContentRoot" "C:\\\\Games dev\\\\wareflow\\\\release-steam\\\\win-unpacked\\\\"/, 'backslashes doubled, as VDF needs');
  assert.match(filled, /"1234561" "depot_build_1234561\.vdf"/);
  const d = h.fillTemplate(depot, VALUES, ['x']);
  assert.match(d, /"DepotID" "1234561"/);
  assert.match(d, /"LocalPath" "\*"[\s\S]*"DepotPath" "\."[\s\S]*"Recursive" "1"/, 'the whole folder, at the depot root');
  assert.throws(() => h.fillTemplate(app, { ...VALUES, STEAM_APP_ID: undefined as unknown as string }, []), /STEAM_APP_ID/);
});

test('quotes and backslashes in a value cannot break out of its VDF string', () => {
  assert.equal(h.vdfString('a "quoted" C:\\path'), 'a \\"quoted\\" C:\\\\path');
});

test('placeholders, Valve’s example game, equal IDs and the default branch are refused', () => {
  assert.equal(h.checkIds({ app: '1234560', depot: '1234561' }), null);
  assert.equal(h.checkIds({ app: '1234560', depot: '1234561', branch: 'playtest-1' }), null);
  for (const bad of [
    { app: '<STEAM_APP_ID>', depot: '1234561' },
    { app: '1234560', depot: '<WINDOWS_DEPOT_ID>' },
    { depot: '1234561' },
    { app: '0', depot: '1' },
    { app: '480', depot: '481' },
    { app: '1234560', depot: '1234560' },
    { app: '1234560', depot: '1234561', branch: 'default' },
    { app: '1234560', depot: '1234561', branch: 'Public' },
    { app: '1234560', depot: '1234561', branch: 'beta" "SetLive' },
  ]) assert.ok(h.checkIds(bad), JSON.stringify(bad));
});
