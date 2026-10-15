// scripts/steam-validate.mjs on small stand-in folders: what a Steam depot folder must hold, what it must
// never carry, and the manifest it writes. The real folder (release-steam/win-unpacked) is checked by
// `npm run steam:validate` after `npm run desktop:steam`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';

type Check = { id: string; ok: boolean; warn?: boolean; message: string; fix?: string };
type Manifest = { fileCount: number; totalBytes: number; contentSha256: string; files: { path: string; size: number; sha256: string }[] };
type Validator = {
  validateSteamFolder(dir: string, options: { root: string; runtime?: string[]; skipExe?: boolean; expectVersion?: string }): { checks: Check[]; files: { path: string; size: number }[]; links: string[] };
  walk(dir: string): { files: { path: string; size: number }[]; links: string[] };
  buildManifest(dir: string, files: { path: string; size: number }[]): Manifest;
  compareManifests(a: Manifest, b: Manifest): { missing: string[]; extra: string[]; changed: string[]; same: boolean };
  readExeInfo(file: string): unknown;
};
const v = (await import(new URL('../scripts/steam-validate.mjs', import.meta.url).href)) as Validator;

const RUNTIME = ['resources.pak', 'icudtl.dat', 'v8_context_snapshot.bin'];

/** An app.asar holding these files: the size pickle, the header pickle (a JSON string), then the files one after another. */
function writeAsar(file: string, files: Record<string, string>): void {
  const tree = { files: {} as Record<string, unknown> };
  const chunks: Buffer[] = [];
  let offset = 0;
  for (const [name, content] of Object.entries(files)) {
    const data = Buffer.from(content);
    const parts = name.split('/');
    let node = tree;
    for (const dir of parts.slice(0, -1)) node = (node.files[dir] ??= { files: {} }) as typeof tree;
    node.files[parts.at(-1)!] = { size: data.length, offset: String(offset) };
    chunks.push(data);
    offset += data.length;
  }
  const json = Buffer.from(JSON.stringify(tree));
  const padded = Math.ceil(json.length / 4) * 4;
  const header = Buffer.alloc(8 + padded);
  header.writeUInt32LE(4 + padded, 0);
  header.writeUInt32LE(json.length, 4);
  json.copy(header, 8);
  const size = Buffer.alloc(8);
  size.writeUInt32LE(4, 0);
  size.writeUInt32LE(header.length, 4);
  writeFileSync(file, Buffer.concat([size, header, ...chunks]));
}

const put = (file: string, content: string) => {
  mkdirSync(path.dirname(file), { recursive: true });
  writeFileSync(file, content);
};

/** A repository (package.json, lockfile, one sound) and a Steam folder built from it, as `desktop:steam` lays it out. */
function fixture(change: { asar?: Record<string, string | null>; files?: Record<string, string | null> } = {}) {
  const base = mkdtempSync(path.join(tmpdir(), 'wareflow-steam-validate-'));
  const root = path.join(base, 'repo');
  const dir = path.join(base, 'win-unpacked');
  put(path.join(root, 'package.json'), JSON.stringify({ name: 'wareflow-logistics-command', productName: 'WareFlow', version: '1.4.0' }));
  put(
    path.join(root, 'package-lock.json'),
    JSON.stringify({ packages: { '': {}, 'node_modules/electron-updater': { version: '6.8.9' }, 'node_modules/three': { version: '0.186.1', dev: true } } }),
  );
  put(path.join(root, 'public', 'audio', 'click.mp3'), 'click');
  const asar: Record<string, string | null> = {
    'package.json': JSON.stringify({ name: 'wareflow-logistics-command', version: '1.4.0', main: 'desktop/main.mjs', wareflowChannel: 'steam' }),
    'desktop/main.mjs': 'main',
    'desktop/preload.cjs': 'preload',
    'desktop/updates.mjs': 'updates',
    'desktop/icon.png': 'png',
    'dist/index.html': '<script type="module" crossorigin src="./assets/index-a1.js"></script><link rel="stylesheet" crossorigin href="./assets/index-b2.css">',
    'dist/assets/index-a1.js': 'js',
    'dist/assets/index-b2.css': 'css',
    'dist/THIRD-PARTY-NOTICES.md': 'notices',
    'dist/audio/CREDITS.md': 'credits',
    'dist/audio/click.mp3': 'click',
    'node_modules/electron-updater/package.json': JSON.stringify({ version: '6.8.9' }),
    ...change.asar,
  };
  mkdirSync(path.join(dir, 'resources'), { recursive: true });
  writeAsar(path.join(dir, 'resources', 'app.asar'), Object.fromEntries(Object.entries(asar).filter((e): e is [string, string] => e[1] !== null)));
  const files: Record<string, string | null> = { 'WareFlow.exe': 'MZ not really', 'locales/en-US.pak': 'en', ...Object.fromEntries(RUNTIME.map((f) => [f, 'x'])), ...change.files };
  for (const [f, content] of Object.entries(files)) if (content !== null) put(path.join(dir, f), content);
  const run = (options: { skipExe?: boolean; expectVersion?: string } = {}) => v.validateSteamFolder(dir, { root, runtime: RUNTIME, skipExe: true, ...options });
  return { base, root, dir, run, done: () => rmSync(base, { recursive: true, force: true }) };
}

const failed = (checks: Check[]) => checks.filter((c) => !c.ok).map((c) => c.id);
const check = (checks: Check[], id: string) => checks.find((c) => c.id === id)!;

test('a complete Steam folder passes every check', () => {
  const f = fixture();
  try {
    const { checks } = f.run();
    assert.deepEqual(failed(checks), [], checks.filter((c) => !c.ok).map((c) => c.message).join('; '));
    for (const id of ['exe', 'one-program', 'runtime', 'no-updater', 'asar-contents', 'page', 'audio', 'channel', 'version', 'entry', 'dependencies', 'forbidden']) assert.ok(check(checks, id)?.ok, id);
  } finally {
    f.done();
  }
});

test('a folder that would update itself from GitHub, or names no Steam channel, or another version, fails and says how to fix it', () => {
  const cases: [Parameters<typeof fixture>[0], string, RegExp, string[]?][] = [
    // also among the files that must not ship
    [{ files: { 'resources/app-update.yml': 'provider: github' } }, 'no-updater', /electron-builder\.steam\.yml/, ['no-updater', 'forbidden']],
    [{ asar: { 'package.json': JSON.stringify({ version: '1.4.0', main: 'desktop/main.mjs' }) } }, 'channel', /desktop:steam/],
    [{ asar: { 'package.json': JSON.stringify({ version: '1.3.0', main: 'desktop/main.mjs', wareflowChannel: 'steam' }) } }, 'version', /version in package\.json/],
  ];
  for (const [change, id, fix, all] of cases) {
    const f = fixture(change);
    try {
      const { checks } = f.run();
      assert.deepEqual(failed(checks), all ?? [id]);
      assert.match(check(checks, id).fix ?? '', fix);
    } finally {
      f.done();
    }
  }
});

test('an installer, a Steam login file, a profile, an exported save, a source map or a bundled dev dependency must not ship', () => {
  const cases: [Parameters<typeof fixture>[0], string][] = [
    [{ files: { 'Uninstall WareFlow.exe': 'MZ' } }, 'one-program'],
    [{ files: { ssfn1234567890: 'sentry' } }, 'forbidden'],
    [{ files: { 'steam/app_build.vdf': '"AppBuild" {}' } }, 'forbidden'],
    [{ files: { '.env.local': 'TOKEN=1' } }, 'forbidden'],
    [{ files: { 'Local Storage/leveldb/000003.log': 'saves' } }, 'forbidden'],
    [{ files: { 'WareFlow slot 1, day 14.json': '{}' } }, 'forbidden'],
    [{ files: { 'screenshot.png': 'png' } }, 'forbidden'],
    [{ asar: { 'dist/assets/index-a1.js.map': '{}' } }, 'forbidden'],
    [{ asar: { 'node_modules/three/package.json': JSON.stringify({ version: '0.186.1' }) } }, 'dependencies'],
  ];
  for (const [change, id] of cases) {
    const f = fixture(change);
    try {
      assert.deepEqual(failed(f.run().checks), [id], JSON.stringify(change));
    } finally {
      f.done();
    }
  }
});

test('a missing Electron file, a missing page asset or a sound that differs from public/audio fails', () => {
  const cases: [Parameters<typeof fixture>[0], string][] = [
    [{ files: { 'icudtl.dat': null } }, 'runtime'],
    [{ files: { 'locales/en-US.pak': null } }, 'runtime'],
    [{ asar: { 'dist/assets/index-b2.css': null } }, 'page'],
    [{ asar: { 'dist/audio/click.mp3': 'an older click' } }, 'audio'],
    [{ asar: { 'desktop/preload.cjs': null } }, 'asar-contents'],
  ];
  for (const [change, id] of cases) {
    const f = fixture(change);
    try {
      assert.deepEqual(failed(f.run().checks), [id], JSON.stringify(change));
    } finally {
      f.done();
    }
  }
});

test('the manifest lists every file in byte order with its size and SHA-256, the same each time, and a comparison finds what changed', () => {
  const f = fixture({ files: { 'Zeta.txt': 'z', 'alpha.txt': 'a' } });
  try {
    const first = v.buildManifest(f.dir, v.walk(f.dir).files);
    const again = v.buildManifest(f.dir, v.walk(f.dir).files);
    assert.deepEqual(again, first, 'nothing in it changes between runs');
    const paths = first.files.map((x) => x.path);
    assert.deepEqual(paths, [...paths].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0)), 'byte order: capitals first, whatever the locale');
    assert.ok(paths.includes('locales/en-US.pak') && paths.includes('resources/app.asar'), 'forward slashes, relative to the folder');
    assert.equal(first.fileCount, paths.length);
    assert.match(first.files.find((x) => x.path === 'alpha.txt')!.sha256, /^ca978112ca1bbdcafac231b39a23dc4da786eff8147c4e72b9807785afee48bb$/);
    assert.ok(v.compareManifests(first, again).same);
    writeFileSync(path.join(f.dir, 'alpha.txt'), 'b');
    rmSync(path.join(f.dir, 'Zeta.txt'));
    put(path.join(f.dir, 'extra.dll'), 'new');
    const diff = v.compareManifests(first, v.buildManifest(f.dir, v.walk(f.dir).files));
    assert.deepEqual(diff, { missing: ['Zeta.txt'], extra: ['extra.dll'], changed: ['alpha.txt'], same: false });
  } finally {
    f.done();
  }
});

test('a link out of the folder is reported and never followed', (t) => {
  const f = fixture();
  const outside = path.join(f.base, 'outside');
  put(path.join(outside, 'secret.txt'), 'not part of the game');
  try {
    try {
      // a junction needs no administrator rights on Windows
      symlinkSync(outside, path.join(f.dir, 'linked'), process.platform === 'win32' ? 'junction' : 'dir');
    } catch {
      t.skip('this machine allows no links');
      return;
    }
    const { files, links } = v.walk(f.dir);
    assert.deepEqual(links, ['linked']);
    assert.ok(!files.some((x) => x.path.includes('secret')), 'the file behind the link is not listed or hashed');
    assert.deepEqual(failed(f.run().checks), ['links']);
  } finally {
    f.done();
  }
});

test('a file that is not a 64-bit Windows program is not taken for WareFlow.exe', () => {
  const f = fixture();
  try {
    assert.equal(v.readExeInfo(path.join(f.dir, 'WareFlow.exe')), null);
    const { checks } = f.run({ skipExe: false });
    assert.deepEqual(failed(checks), ['exe-info']);
  } finally {
    f.done();
  }
});
