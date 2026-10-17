// Checks the Steam build's folder before it becomes a SteamPipe depot
// (`npm run desktop:steam` writes it to release-steam/win-unpacked/): WareFlow.exe
// at its root with Electron's runtime files beside it, the game inside
// resources/app.asar complete and naming the `steam` channel at this version,
// nothing that would make it update itself from GitHub (app-update.yml), no
// dependency the page bundle already has, and none of the things a depot must
// never carry (keys, .env files, Steam login files, saves, logs, archives,
// source maps, screenshots). It also reads WareFlow.exe's version resource and
// icon, and says whether it is code-signed.
//
// It only reads: the folder, and package.json, package-lock.json,
// public/audio/ and desktop/icon.ico in this repository. It never follows a
// link out of the folder and never opens the game's saves. The manifest it
// writes (every file's path, size and SHA-256, in byte order) goes next to the
// folder, never into it, so the depot does not carry it.
//
//   node scripts/steam-validate.mjs                      release-steam/win-unpacked, manifest to release-steam/steam-manifest.json
//   node scripts/steam-validate.mjs <folder>             another folder, e.g. a copy Steam installed; no manifest unless --manifest
//   node scripts/steam-validate.mjs --manifest <file>    write the manifest there (not inside the folder)
//   node scripts/steam-validate.mjs <folder> --compare release-steam/steam-manifest.json
//                                                        and list every file that differs from that manifest
//
// Exits 1 when a check fails (each failure says how to fix it), 2 on a usage error.
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { closeSync, existsSync, lstatSync, openSync, readdirSync, readFileSync, readSync, statSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
export const DEFAULT_FOLDER = path.join(ROOT, 'release-steam', 'win-unpacked');
export const DEFAULT_MANIFEST = path.join(ROOT, 'release-steam', 'steam-manifest.json');
const EXE = 'WareFlow.exe';

/**
 * Electron's runtime files a packaged Windows app carries, if node_modules/electron/dist can't be read: the
 * Chromium resources, ICU data, V8 snapshots, the D3D/ANGLE and software-renderer libraries, and the
 * English locale. electron.exe becomes WareFlow.exe and LICENSE becomes LICENSE.electron.txt.
 */
const FALLBACK_RUNTIME = [
  'chrome_100_percent.pak',
  'chrome_200_percent.pak',
  'd3dcompiler_47.dll',
  'ffmpeg.dll',
  'icudtl.dat',
  'LICENSE.electron.txt',
  'LICENSES.chromium.html',
  'resources.pak',
  'snapshot_blob.bin',
  'v8_context_snapshot.bin',
  'vk_swiftshader.dll',
  'vk_swiftshader_icd.json',
  'vulkan-1.dll',
];

/** What the packaged app needs inside app.asar besides the dist/ files index.html names. */
const REQUIRED_IN_ASAR = ['package.json', 'desktop/main.mjs', 'desktop/preload.cjs', 'desktop/updates.mjs', 'desktop/icon.png', 'dist/index.html', 'dist/THIRD-PARTY-NOTICES.md', 'dist/audio/CREDITS.md'];

/**
 * Files a depot must never carry, by path relative to the folder or inside app.asar (forward slashes,
 * lower case). Each says why, which is also how a failure explains itself.
 */
const FORBIDDEN = [
  [/(^|\/)\.env(\.|$)/, 'an environment file (.env), which may hold keys'],
  [/\.(pem|key|pfx|p12|snk|keystore|jks)$/, 'a private key or certificate store'],
  [/(^|\/)(id_rsa|id_ed25519|id_ecdsa)/, 'an SSH key'],
  [/(^|\/)\.(npmrc|netrc|git-credentials)$/, 'a file that holds login tokens'],
  [/(^|\/)ssfn[^/]*$/, 'a Steam Guard sentry file, which logs into a Steam account'],
  [/(^|\/)(config|loginusers)\.vdf$/, "a Steam client file with the account's login"],
  [/\.vdf$/, 'a SteamPipe build script, which belongs beside the depot, not in it'],
  [/(^|\/)\.git(\/|$)/, 'a Git repository'],
  [/\.(log|dmp)$/, 'a log or crash dump'],
  [/\.(zip|7z|rar|tar|tgz|gz)$/, 'an archive'],
  [/(^|\/)(app-update|dev-app-update|latest|latest-linux|update-feed)\.yml$/, "an updater file: the Steam build leaves updates to Steam"],
  [/\.blockmap$/, "the installer's update block map"],
  [/(^|\/)(window-state|result)\.json$/, "a file the game writes beside its save, so someone's game data"],
  [/(^|\/)(local storage|session storage|indexeddb|leveldb|cache|gpucache|code cache|crashpad)(\/|$)/, "an Electron profile folder, so someone's saves or caches"],
  [/\.(ldb|sqlite|db)$/, 'a database file from a browser profile'],
  [/(^|\/)wareflow slot \d[^/]*\.json$/, 'an exported save'],
  [/^dist\/.*\.map$/, "a source map, which ships the game's source"],
  [/^(src|tests|scripts|docs|steam|\.github|\.claude|release|release-steam|node_modules\/\.cache)\//, 'a source or build folder'],
  // a dependency's own images are its business; the game itself uses none but its window icon
  [/^(?!desktop\/icon\.png$|node_modules\/).*\.(png|jpe?g|bmp|gif|webp)$/, 'an image the game does not use, such as a screenshot'],
];

const posix = (p) => p.split(path.sep).join('/');
const sha256 = (data) => createHash('sha256').update(data).digest('hex');
/** Byte order, not locale order, so the manifest is the same on every machine. */
const byPath = (a, b) => (a.path < b.path ? -1 : a.path > b.path ? 1 : 0);

/** SHA-256 of a file, read in 1 MB pieces (WareFlow.exe alone is about 240 MB). */
function hashFile(file) {
  const h = createHash('sha256');
  const fd = openSync(file, 'r');
  try {
    const buf = Buffer.allocUnsafe(1 << 20);
    for (let n; (n = readSync(fd, buf, 0, buf.length, null)) > 0; ) h.update(buf.subarray(0, n));
  } finally {
    closeSync(fd);
  }
  return h.digest('hex');
}

/**
 * Every file under `dir`, relative and with forward slashes, in byte order. Links (symlinks, junctions) are
 * listed as links and never followed, so nothing outside the folder is read or hashed.
 */
export function walk(dir) {
  const files = [];
  const links = [];
  const visit = (abs, rel) => {
    for (const name of readdirSync(abs)) {
      const a = path.join(abs, name);
      const r = rel ? `${rel}/${name}` : name;
      const st = lstatSync(a);
      if (st.isSymbolicLink()) links.push(r);
      else if (st.isDirectory()) visit(a, r);
      else if (st.isFile()) files.push({ path: r, size: st.size });
    }
  };
  visit(dir, '');
  files.sort(byPath);
  links.sort();
  return { files, links };
}

/** The manifest of a folder: every file with its size and SHA-256, and one SHA-256 over that list. */
export function buildManifest(dir, files, extra = {}) {
  const listed = files.map((f) => ({ path: f.path, size: f.size, sha256: hashFile(path.join(dir, ...f.path.split('/'))) }));
  const lines = listed.map((f) => `${f.sha256}  ${f.size}  ${f.path}\n`).join('');
  return {
    generator: 'scripts/steam-validate.mjs',
    ...extra,
    fileCount: listed.length,
    totalBytes: listed.reduce((n, f) => n + f.size, 0),
    contentSha256: sha256(lines),
    files: listed,
  };
}

/** What differs between two manifests' file lists. */
export function compareManifests(expected, actual) {
  const want = new Map(expected.files.map((f) => [f.path, f]));
  const have = new Map(actual.files.map((f) => [f.path, f]));
  const missing = [...want.keys()].filter((p) => !have.has(p));
  const extra = [...have.keys()].filter((p) => !want.has(p));
  const changed = [...want.keys()].filter((p) => have.has(p) && (have.get(p).sha256 !== want.get(p).sha256 || have.get(p).size !== want.get(p).size));
  return { missing, extra, changed, same: !missing.length && !extra.length && !changed.length };
}

/**
 * An app.asar's file list and a way to read a file from it. The format: an 8-byte pickle with the header's
 * size, the header (a pickled JSON string listing every file's size and offset), then the files.
 */
export function readAsar(file) {
  const fd = openSync(file, 'r');
  const read = (pos, len) => {
    const buf = Buffer.alloc(len);
    const n = readSync(fd, buf, 0, len, pos);
    if (n !== len) throw new Error('app.asar ends early');
    return buf;
  };
  try {
    const sizePickle = read(0, 8);
    const headerSize = sizePickle.readUInt32LE(4);
    const header = read(8, headerSize);
    const jsonLength = header.readUInt32LE(4);
    const tree = JSON.parse(header.subarray(8, 8 + jsonLength).toString('utf8'));
    const base = 8 + headerSize;
    const entries = new Map();
    const visit = (node, rel) => {
      for (const [name, child] of Object.entries(node.files ?? {})) {
        const r = rel ? `${rel}/${name}` : name;
        if (child.files) visit(child, r);
        else entries.set(r, { size: child.size ?? 0, offset: child.offset === undefined ? null : Number(child.offset), unpacked: child.unpacked === true, link: child.link ?? null });
      }
    };
    visit(tree, '');
    return {
      entries,
      readFile(name) {
        const e = entries.get(name);
        if (!e || e.offset === null || e.unpacked) return null;
        const fd2 = openSync(file, 'r');
        try {
          const buf = Buffer.alloc(e.size);
          readSync(fd2, buf, 0, e.size, base + e.offset);
          return buf;
        } finally {
          closeSync(fd2);
        }
      },
    };
  } finally {
    closeSync(fd);
  }
}

/**
 * What a Windows .exe says about itself: its version strings (ProductName, FileVersion, CompanyName …),
 * its resource section (to look for the icon in) and whether an Authenticode signature is embedded.
 * Reads only the headers and the resource section, not the whole file. Null if it isn't a 64-bit PE file.
 */
export function readExeInfo(file) {
  const fd = openSync(file, 'r');
  const read = (pos, len) => {
    const buf = Buffer.alloc(len);
    readSync(fd, buf, 0, len, pos);
    return buf;
  };
  try {
    const size = statSync(file).size;
    if (size < 512) return null;
    const dos = read(0, 64);
    if (dos.toString('latin1', 0, 2) !== 'MZ') return null;
    const pe = dos.readUInt32LE(0x3c);
    const head = read(pe, 24 + 240);
    if (head.toString('latin1', 0, 4) !== 'PE\0\0') return null;
    const sections = head.readUInt16LE(6);
    const optSize = head.readUInt16LE(20);
    const opt = head.subarray(24);
    if (opt.readUInt16LE(0) !== 0x20b) return null; // PE32+, a 64-bit program
    const dataDir = (i) => ({ rva: opt.readUInt32LE(112 + i * 8), size: opt.readUInt32LE(116 + i * 8) });
    const res = dataDir(2);
    const cert = dataDir(4);
    const table = read(pe + 24 + optSize, sections * 40);
    let rsrc = Buffer.alloc(0);
    for (let i = 0; i < sections; i++) {
      const s = table.subarray(i * 40, i * 40 + 40);
      const va = s.readUInt32LE(12);
      const raw = s.readUInt32LE(16);
      const ptr = s.readUInt32LE(20);
      if (res.rva >= va && res.rva < va + Math.max(raw, s.readUInt32LE(8))) {
        rsrc = read(ptr + (res.rva - va), Math.min(res.size, raw - (res.rva - va)));
        break;
      }
    }
    return { strings: versionStrings(rsrc), resources: rsrc, signed: cert.size > 0 };
  } finally {
    closeSync(fd);
  }
}

/** The StringFileInfo entries of a version resource: each a String structure (length, value length, type, key, value). */
function versionStrings(rsrc) {
  const out = {};
  for (const key of ['CompanyName', 'FileDescription', 'FileVersion', 'InternalName', 'LegalCopyright', 'OriginalFilename', 'ProductName', 'ProductVersion']) {
    const needle = Buffer.from(`${key}\0`, 'utf16le');
    for (let at = rsrc.indexOf(needle); at >= 6; at = rsrc.indexOf(needle, at + 2)) {
      const start = at - 6;
      const valueChars = rsrc.readUInt16LE(start + 2);
      const type = rsrc.readUInt16LE(start + 4);
      if (type !== 1) continue; // 1: text
      const value = (at + needle.length + 3) & ~3;
      out[key] = rsrc.toString('utf16le', value, value + Math.max(0, valueChars - 1) * 2).replace(/\0+$/, '');
      break;
    }
  }
  return out;
}

/** The images inside an .ico file, as stored (a Windows program keeps each one as is among its resources). */
export function icoImages(buf) {
  if (buf.length < 6 || buf.readUInt16LE(0) !== 0 || buf.readUInt16LE(2) !== 1) return [];
  const count = buf.readUInt16LE(4);
  const images = [];
  for (let i = 0; i < count; i++) {
    const e = 6 + i * 16;
    const bytes = buf.readUInt32LE(e + 8);
    const offset = buf.readUInt32LE(e + 12);
    images.push(buf.subarray(offset, offset + bytes));
  }
  return images;
}

/** Electron's runtime files as the package installs them, named as they are in a packaged app. */
function electronRuntime(root) {
  const dist = path.join(root, 'node_modules', 'electron', 'dist');
  if (!existsSync(dist)) return { files: FALLBACK_RUNTIME, from: 'a built-in list (node_modules/electron/dist was not found)' };
  const files = readdirSync(dist, { withFileTypes: true })
    .filter((d) => d.isFile() && d.name !== 'version' && d.name !== 'electron.exe')
    .map((d) => (d.name === 'LICENSE' ? 'LICENSE.electron.txt' : d.name));
  return { files, from: 'node_modules/electron/dist' };
}

/** Name → versions of every package the app may ship: those package-lock.json does not mark as development only. */
function productionPackages(lock) {
  const out = new Map();
  for (const [key, info] of Object.entries(lock?.packages ?? {})) {
    if (!key || info.dev) continue;
    const name = key.slice(key.lastIndexOf('node_modules/') + 'node_modules/'.length);
    if (!out.has(name)) out.set(name, new Set());
    out.get(name).add(info.version);
  }
  return out;
}

/** Every package in app.asar's node_modules (nested ones included) with the version its package.json gives. */
function asarPackages(asar) {
  const found = [];
  for (const name of asar.entries.keys()) {
    const m = /^(.*node_modules\/((?:@[^/]+\/)?[^/]+))\/package\.json$/.exec(name);
    if (!m || m[1].slice(0, -m[2].length - 1).split('/').at(-1) !== 'node_modules') continue;
    let version = null;
    try {
      version = JSON.parse(asar.readFile(name).toString('utf8')).version ?? null;
    } catch {
      /* unreadable: reported as an unknown version */
    }
    found.push({ name: m[2], at: m[1], version });
  }
  return found;
}

/**
 * Runs every check on `dir`. Returns the checks ({ id, ok, warn?, message, fix? }), the folder's files and links.
 * `options`: root (the repository, for package.json and the rest), expectVersion, runtime (file names), skipExe.
 */
export function validateSteamFolder(dir, options = {}) {
  const root = options.root ?? ROOT;
  const checks = [];
  const pass = (id, message) => checks.push({ id, ok: true, message });
  const fail = (id, message, fix) => checks.push({ id, ok: false, message, fix });
  const warn = (id, message, fix) => checks.push({ id, ok: true, warn: true, message, fix });
  const rebuild = 'Run `npm.cmd run desktop:steam` again and check its output.';

  if (!existsSync(dir) || !statSync(dir).isDirectory()) {
    fail('folder', `${dir} is not a folder`, 'Build it first: `npm.cmd run desktop:steam` writes release-steam/win-unpacked/.');
    return { checks, files: [], links: [] };
  }
  const { files, links } = walk(dir);
  const has = new Set(files.map((f) => f.path));
  const sizeOf = new Map(files.map((f) => [f.path, f.size]));
  pass('folder', `${files.length} files, ${(files.reduce((n, f) => n + f.size, 0) / 1e6).toFixed(1)} MB`);

  if (links.length) fail('links', `links in the folder (never followed): ${links.join(', ')}`, 'A depot holds plain files only; rebuild without them.');
  else pass('links', 'no links or junctions');

  // Steam's launch option runs WareFlow.exe relative to the depot root: it has to be there, and be the only program
  if (sizeOf.get(EXE) > 0) pass('exe', `${EXE} at the root (${(sizeOf.get(EXE) / 1e6).toFixed(1)} MB)`);
  else fail('exe', `${EXE} is not at the folder's root`, `The Steam launch option points at ${EXE} in the depot root. ${rebuild}`);
  const programs = files.filter((f) => /\.(exe|msi|bat|cmd|ps1|vbs)$/i.test(f.path) && f.path !== EXE).map((f) => f.path);
  if (programs.length) fail('one-program', `other programs in the folder: ${programs.join(', ')}`, 'An installer or uninstaller does not belong in a Steam depot: electron-builder.steam.yml builds the `dir` target only.');
  else pass('one-program', `${EXE} is the only program`);

  const runtime = options.runtime ? { files: options.runtime, from: 'the given list' } : electronRuntime(root);
  const missingRuntime = [...runtime.files, 'locales/en-US.pak'].filter((f) => !(sizeOf.get(f) > 0));
  if (missingRuntime.length) fail('runtime', `Electron files missing or empty: ${missingRuntime.join(', ')}`, `The game cannot start without them. ${rebuild}`);
  else pass('runtime', `all ${runtime.files.length + 1} Electron runtime files present (compared with ${runtime.from})`);

  // electron-builder writes app-update.yml for an installer target; with it the GitHub updater would run
  const updaterFiles = files.filter((f) => /\.ya?ml$/i.test(f.path)).map((f) => f.path);
  if (updaterFiles.length) fail('no-updater', `updater settings in the folder: ${updaterFiles.join(', ')}`, 'The Steam build must not carry app-update.yml: build with electron-builder.steam.yml (`npm.cmd run desktop:steam`), whose only target is `dir` and whose publish is null.');
  else pass('no-updater', 'no app-update.yml or other updater settings');

  const forbiddenHere = (rel) => FORBIDDEN.find(([re]) => re.test(rel.toLowerCase()));
  const badHere = files.filter((f) => !f.path.startsWith('resources/app.asar') && forbiddenHere(f.path)).map((f) => `${f.path} (${forbiddenHere(f.path)[1]})`);

  const pkgSource = JSON.parse(readFileSync(path.join(root, 'package.json'), 'utf8'));
  const expectVersion = options.expectVersion ?? pkgSource.version;
  let asar = null;
  if (has.has('resources/app.asar')) {
    try {
      asar = readAsar(path.join(dir, 'resources', 'app.asar'));
      pass('asar', `resources/app.asar holds ${asar.entries.size} files`);
    } catch (err) {
      fail('asar', `resources/app.asar cannot be read: ${err.message}`, rebuild);
    }
  } else fail('asar', 'resources/app.asar is missing', `It holds the game itself. ${rebuild}`);
  if (has.has('resources/app.asar.unpacked') || files.some((f) => f.path.startsWith('resources/app.asar.unpacked/'))) warn('asar-unpacked', 'resources/app.asar.unpacked exists: files outside the archive', 'Nothing in WareFlow needs unpacking; check asarUnpack in the builder config.');

  if (asar) {
    const missing = REQUIRED_IN_ASAR.filter((f) => !asar.entries.has(f));
    if (missing.length) fail('asar-contents', `app.asar lacks ${missing.join(', ')}`, 'electron-builder.yml `files` lists what goes in: dist/**/*, the desktop/ files and package.json. Run `npm.cmd run build` before packaging.');
    else pass('asar-contents', `app.asar has ${REQUIRED_IN_ASAR.length} required files`);

    // every script, style sheet and icon index.html loads
    const html = asar.readFile('dist/index.html')?.toString('utf8') ?? '';
    const refs = [...html.matchAll(/(?:src|href)="\.\/([^"?#]+)"/g)].map((m) => `dist/${m[1]}`);
    const unresolved = refs.filter((r) => !asar.entries.has(r));
    if (!refs.length) fail('page', 'dist/index.html loads no scripts', 'Run `npm.cmd run build`: the Vite build writes index.html with its assets.');
    else if (unresolved.length) fail('page', `index.html loads files that are not in app.asar: ${unresolved.join(', ')}`, 'The dist/ folder was built separately from what was packaged; run `npm.cmd run desktop:steam`, which builds then packages.');
    else pass('page', `index.html's ${refs.length} assets are all inside`);

    // the sound samples, as in public/audio
    const audioDir = path.join(root, 'public', 'audio');
    if (existsSync(audioDir)) {
      const want = readdirSync(audioDir).filter((f) => f.endsWith('.mp3'));
      const wrong = want.filter((f) => asar.entries.get(`dist/audio/${f}`)?.size !== statSync(path.join(audioDir, f)).size);
      if (wrong.length) fail('audio', `sound files missing or different from public/audio: ${wrong.join(', ')}`, 'Run `npm.cmd run desktop:steam` so dist/ is built from the current public/ folder.');
      else pass('audio', `all ${want.length} sound files match public/audio`);
    }

    let packaged = null;
    try {
      packaged = JSON.parse(asar.readFile('package.json').toString('utf8'));
    } catch {
      fail('metadata', "the packaged package.json can't be read", rebuild);
    }
    if (packaged) {
      if (packaged.wareflowChannel === 'steam') pass('channel', 'packaged package.json names the steam channel');
      else fail('channel', `packaged package.json has wareflowChannel ${JSON.stringify(packaged.wareflowChannel)}, not "steam"`, 'Only electron-builder.steam.yml adds it (extraMetadata); without it the game runs the GitHub updater. Build with `npm.cmd run desktop:steam`.');
      if (packaged.version === expectVersion) pass('version', `version ${packaged.version}`);
      else fail('version', `packaged version ${packaged.version}, expected ${expectVersion}`, 'Set the version in package.json, commit, then build again.');
      if (packaged.main === 'desktop/main.mjs' && asar.entries.has('desktop/main.mjs')) pass('entry', 'starts desktop/main.mjs');
      else fail('entry', `packaged main is ${JSON.stringify(packaged.main)}`, 'package.json "main" must be desktop/main.mjs.');
    }

    // Vite bundles everything the page uses, so app.asar carries only the main process's dependencies
    let lock = null;
    try {
      lock = JSON.parse(readFileSync(path.join(root, 'package-lock.json'), 'utf8'));
    } catch {
      warn('dependencies', 'package-lock.json could not be read, so the shipped packages were not checked');
    }
    if (lock) {
      const allowed = productionPackages(lock);
      const shipped = asarPackages(asar);
      const strays = shipped.filter((p) => !allowed.get(p.name)?.has(p.version)).map((p) => `${p.name}@${p.version}`);
      if (strays.length) fail('dependencies', `packages that are not runtime dependencies: ${strays.join(', ')}`, 'Only "dependencies" in package.json ship (electron-updater and what it needs); a package the page uses belongs in devDependencies, since Vite bundles it.');
      else pass('dependencies', `${shipped.length} packages, all runtime dependencies in package-lock.json`);
    }

    for (const name of asar.entries.keys()) {
      const hit = forbiddenHere(name);
      if (hit) badHere.push(`app.asar: ${name} (${hit[1]})`);
    }
  }
  if (badHere.length) fail('forbidden', `files that must not ship: ${badHere.join('; ')}`, 'Remove them from what electron-builder packs (the `files` list in electron-builder.yml) and build again.');
  else pass('forbidden', 'no keys, Steam login files, saves, logs, archives, source maps or screenshots');

  if (!options.skipExe && sizeOf.get(EXE) > 0) {
    const info = readExeInfo(path.join(dir, EXE));
    if (!info) fail('exe-info', `${EXE} is not a 64-bit Windows program`, rebuild);
    else {
      const s = info.strings;
      const productOk = s.ProductName === pkgSource.productName;
      const versionOk = s.FileVersion === expectVersion || s.ProductVersion?.startsWith(expectVersion);
      if (productOk && versionOk) pass('exe-info', `ProductName ${s.ProductName}, FileVersion ${s.FileVersion}`);
      else fail('exe-info', `${EXE} says ProductName ${JSON.stringify(s.ProductName)}, FileVersion ${JSON.stringify(s.FileVersion)}`, `Expected ${pkgSource.productName} ${expectVersion}: productName and version in package.json.`);
      // CompanyName comes from package.json's author; without one the exe keeps Electron's own, "GitHub, Inc."
      if (!s.CompanyName || /github/i.test(s.CompanyName)) warn('exe-company', `CompanyName is ${JSON.stringify(s.CompanyName ?? '')}: Windows shows it in Task Manager and the file's properties`, 'Set "author" in package.json to the name the game is published under.');
      else pass('exe-company', `CompanyName ${s.CompanyName}`);
      const ico = path.join(root, 'desktop', 'icon.ico');
      if (existsSync(ico)) {
        const images = icoImages(readFileSync(ico));
        const found = images.filter((img) => info.resources.indexOf(img) >= 0).length;
        if (images.length && found === images.length) pass('exe-icon', `carries all ${images.length} images of desktop/icon.ico`);
        else fail('exe-icon', `${EXE} carries ${found} of the ${images.length} images in desktop/icon.ico`, 'electron-builder.yml `win.icon` must be desktop/icon.ico; without it the game shows Electron\'s icon.');
      }
      // Steam does not need a signature; a signed exe only keeps SmartScreen and some antivirus quieter outside Steam
      if (info.signed) pass('signature', `${EXE} carries an Authenticode signature (who signed it is not checked here)`);
      else warn('signature', `${EXE} is not code-signed (electron-builder logs "signing with signtool.exe" even with no certificate)`, 'Optional for Steam; see docs/steam/steam-build-and-qa.md.');
    }
  }
  return { checks, files, links };
}

function gitSource(root) {
  try {
    const commit = execFileSync('git', ['rev-parse', 'HEAD'], { cwd: root, encoding: 'utf8' }).trim();
    const dirty = execFileSync('git', ['status', '--porcelain', '--untracked-files=no'], { cwd: root, encoding: 'utf8' }).trim() !== '';
    return { commit, dirty };
  } catch {
    return null;
  }
}

function main(argv) {
  const args = [...argv];
  let folder = null;
  let manifestOut;
  let compare = null;
  let writeManifest = true;
  while (args.length) {
    const a = args.shift();
    if (a === '--manifest') manifestOut = args.shift();
    else if (a === '--compare') compare = args.shift();
    else if (a === '--no-manifest') writeManifest = false;
    else if (a === '--help' || a === '-h') {
      console.log('node scripts/steam-validate.mjs [folder] [--manifest <file> | --no-manifest] [--compare <manifest.json>]');
      return 0;
    } else if (a.startsWith('-') || folder !== null) {
      console.error(`Unknown argument ${a}. Usage: node scripts/steam-validate.mjs [folder] [--manifest <file> | --no-manifest] [--compare <manifest.json>]`);
      return 2;
    } else folder = a;
    if ((a === '--manifest' && !manifestOut) || (a === '--compare' && !compare)) {
      console.error(`${a} needs a file`);
      return 2;
    }
  }
  const dir = path.resolve(folder ?? DEFAULT_FOLDER);
  // a manifest goes next to the default build folder, or where it is asked for; never into the folder itself
  manifestOut = manifestOut ? path.resolve(manifestOut) : !folder || dir === DEFAULT_FOLDER ? DEFAULT_MANIFEST : null;
  const rel = manifestOut ? path.relative(dir, manifestOut) : '..';
  if (!rel.startsWith('..') && !path.isAbsolute(rel)) {
    console.error(`The manifest can't go inside ${dir}: the depot would carry it. Write it next to the folder.`);
    return 2;
  }

  console.log(`Checking ${dir}`);
  const { checks, files, links } = validateSteamFolder(dir);
  for (const c of checks) {
    console.log(`${c.ok ? (c.warn ? 'WARN' : 'PASS') : 'FAIL'}  ${c.id.padEnd(14)} ${c.message}`);
    if (!c.ok || c.warn) if (c.fix) console.log(`      ${''.padEnd(14)} → ${c.fix}`);
  }
  const failed = checks.filter((c) => !c.ok);
  let differs = false;
  if (files.length && !links.length && (manifestOut || compare) && (writeManifest || compare)) {
    const pkg = JSON.parse(readFileSync(path.join(ROOT, 'package.json'), 'utf8'));
    const manifest = buildManifest(dir, files, { product: pkg.productName, version: pkg.version, channel: 'steam', source: dir === DEFAULT_FOLDER ? gitSource(ROOT) : null });
    console.log(`\n${manifest.fileCount} files, ${(manifest.totalBytes / 1e6).toFixed(1)} MB, content SHA-256 ${manifest.contentSha256}`);
    if (manifestOut && writeManifest) {
      writeFileSync(manifestOut, `${JSON.stringify(manifest, null, 2)}\n`);
      console.log(`Manifest written to ${posix(path.relative(process.cwd(), manifestOut)) || manifestOut}`);
    }
    if (compare) {
      const diff = compareManifests(JSON.parse(readFileSync(path.resolve(compare), 'utf8')), manifest);
      differs = !diff.same;
      if (diff.same) console.log(`PASS  matches ${compare} file for file`);
      else {
        console.log(`FAIL  differs from ${compare}:`);
        for (const p of diff.missing) console.log(`      missing  ${p}`);
        for (const p of diff.extra) console.log(`      extra    ${p}`);
        for (const p of diff.changed) console.log(`      changed  ${p}`);
      }
    }
  }
  const warnings = checks.filter((c) => c.warn).length;
  if (failed.length || differs) {
    console.error(`\nSteam folder check FAILED: ${failed.length} check${failed.length === 1 ? '' : 's'} failed${differs ? ', and the files differ from the manifest' : ''}.`);
    return 1;
  }
  console.log(`\nSteam folder check passed (${checks.length} checks${warnings ? `, ${warnings} warning${warnings === 1 ? '' : 's'}` : ''}).`);
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) process.exit(main(process.argv.slice(2)));
