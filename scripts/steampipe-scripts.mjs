// Writes the SteamPipe build scripts for one upload of the Steam build, from
// steam/steamworks-templates/, once Steamworks has given the game its App ID and
// Windows depot ID. It never uploads anything and never logs in to Steam: it
// prints the steamcmd command for you to run yourself.
//
//   node scripts/steampipe-scripts.mjs --app <App ID> --depot <depot ID>
//       a preview build: SteamPipe checks the files and writes a manifest, and uploads nothing
//   node scripts/steampipe-scripts.mjs --app <App ID> --depot <depot ID> --upload [--branch <beta branch>]
//       a real upload, optionally set live on a beta branch (never the default branch: that is done
//       by hand in Steamworks)
//
// Before writing anything it checks release-steam/win-unpacked/ with
// scripts/steam-validate.mjs and stops if a check fails. An upload also needs a
// clean Git tree, so the build on Steam can be traced to a commit. The scripts
// go to release-steam/steampipe/scripts/ (not tracked by Git), with absolute
// paths, so it doesn't matter where the Steamworks SDK is unpacked. The IDs
// can also come from the STEAM_APP_ID and STEAM_DEPOT_ID environment variables.
import { execFileSync } from 'node:child_process';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { DEFAULT_FOLDER, validateSteamFolder } from './steam-validate.mjs';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const TEMPLATES = path.join(ROOT, 'steam', 'steamworks-templates');
const OUT = path.join(ROOT, 'release-steam', 'steampipe');
/** Valve's public example game (Spacewar): never the right App ID for WareFlow. */
const EXAMPLE_APP = '480';

/** A value inside a VDF string: backslashes doubled and quotes escaped. */
export const vdfString = (s) => String(s).replace(/\\/g, '\\\\').replace(/"/g, '\\"');

/** A folder path as SteamPipe wants it in a script: absolute, with a trailing separator, escaped. */
export const vdfFolder = (p) => vdfString(path.resolve(p) + path.sep);

/** The template with each <PLACEHOLDER> replaced and its header comment (which says it is a template) swapped for `header`. */
export function fillTemplate(text, values, header) {
  const body = text.replace(/^(\s*\/\/.*\r?\n|\s*\r?\n)*/, '');
  const out = body.replace(/<([A-Z_]+)>/g, (m, key) => (typeof values[key] === 'string' ? values[key] : m));
  const left = [...out.matchAll(/<([A-Z_]+)>/g)].map((m) => m[1]);
  if (left.length) throw new Error(`placeholders left unfilled: ${[...new Set(left)].join(', ')}`);
  return `${header.map((l) => `// ${l}`).join('\n')}\n${out}`;
}

/** What is wrong with the arguments, or null. */
export function checkIds({ app, depot, branch }) {
  const id = (v) => typeof v === 'string' && /^[1-9]\d{0,9}$/.test(v);
  if (!id(app)) return `--app must be the App ID Steamworks gave the game (a number), not ${JSON.stringify(app ?? '')}`;
  if (!id(depot)) return `--depot must be the game's Windows depot ID from Steamworks (a number), not ${JSON.stringify(depot ?? '')}`;
  if (app === EXAMPLE_APP) return '480 is Valve\'s example game, Spacewar, not WareFlow';
  if (app === depot) return 'the depot ID is a different number from the App ID (usually the App ID + 1)';
  if (branch !== undefined && !/^[a-z0-9_-]{1,64}$/i.test(branch)) return `--branch must be a beta branch name made in Steamworks, not ${JSON.stringify(branch)}`;
  if (branch !== undefined && ['default', 'public'].includes(branch.toLowerCase())) return 'the default branch can only be set live by hand in Steamworks (App Admin → SteamPipe → Builds), not from a script';
  return null;
}

function git(args) {
  try {
    return execFileSync('git', args, { cwd: ROOT, encoding: 'utf8' }).trim();
  } catch {
    return null;
  }
}

function main(argv) {
  const args = [...argv];
  const opts = { app: process.env.STEAM_APP_ID, depot: process.env.STEAM_DEPOT_ID, branch: undefined, upload: false };
  while (args.length) {
    const a = args.shift();
    if (a === '--app') opts.app = args.shift();
    else if (a === '--depot') opts.depot = args.shift();
    else if (a === '--branch') opts.branch = args.shift() ?? '';
    else if (a === '--upload') opts.upload = true;
    else {
      console.error(`Unknown argument ${a}.\nUsage: node scripts/steampipe-scripts.mjs --app <App ID> --depot <depot ID> [--upload [--branch <beta branch>]]`);
      return 2;
    }
  }
  const problem = checkIds(opts);
  if (problem) {
    const where = /branch/.test(problem) ? '' : "\nThe IDs are on the game's page in Steamworks (App Admin → SteamPipe → Depots); see docs/steam/steamworks-setup.md.";
    console.error(`${problem}.${where}`);
    return 2;
  }
  if (opts.branch !== undefined && !opts.upload) {
    console.error('--branch sets an uploaded build live on that branch, so it needs --upload; a preview build uploads nothing.');
    return 2;
  }

  const { checks } = validateSteamFolder(DEFAULT_FOLDER);
  const failed = checks.filter((c) => !c.ok);
  if (failed.length) {
    console.error(`The Steam folder fails ${failed.length} check(s); nothing written:`);
    for (const c of failed) console.error(`- ${c.id}: ${c.message}${c.fix ? ` → ${c.fix}` : ''}`);
    console.error('Run `npm.cmd run desktop:steam`, then `npm.cmd run steam:validate`.');
    return 1;
  }

  const { version } = JSON.parse(readFileSync(path.join(ROOT, 'package.json'), 'utf8'));
  const commit = git(['rev-parse', '--short', 'HEAD']);
  // new files count too (a new source file changes the build); ignored ones, such as release-steam/, don't
  const dirty = git(['status', '--porcelain']);
  if (opts.upload && (commit === null || dirty)) {
    console.error('An upload needs a clean Git tree, so the build on Steam can be traced to a commit: commit your changes, run `npm.cmd run desktop:steam` again, then this.');
    return 1;
  }
  const desc = `WareFlow ${version} ${commit ?? 'unknown commit'}${dirty ? ' (uncommitted changes)' : ''}${opts.upload ? '' : ' preview'}`.replace(/["\r\n]/g, '');
  const scripts = path.join(OUT, 'scripts');
  mkdirSync(scripts, { recursive: true });
  mkdirSync(path.join(OUT, 'output'), { recursive: true });
  const values = {
    STEAM_APP_ID: opts.app,
    WINDOWS_DEPOT_ID: opts.depot,
    BUILD_DESCRIPTION: vdfString(desc),
    PREVIEW: opts.upload ? '0' : '1',
    SET_LIVE_BRANCH: vdfString(opts.branch ?? ''),
    CONTENT_ROOT: vdfFolder(DEFAULT_FOLDER),
    BUILD_OUTPUT: vdfFolder(path.join(OUT, 'output')),
  };
  const header = [
    `Written by scripts/steampipe-scripts.mjs from steam/steamworks-templates/ for ${desc}.`,
    opts.upload ? `An UPLOAD${opts.branch ? `, set live on the beta branch "${opts.branch}"` : ', set live on no branch'}.` : 'A PREVIEW build: SteamPipe checks the files and writes a manifest to BuildOutput, and uploads nothing.',
  ];
  const appFile = path.join(scripts, `app_build_${opts.app}.vdf`);
  const depotFile = path.join(scripts, `depot_build_${opts.depot}.vdf`);
  writeFileSync(appFile, fillTemplate(readFileSync(path.join(TEMPLATES, 'app_build.template.vdf'), 'utf8'), values, header));
  writeFileSync(depotFile, fillTemplate(readFileSync(path.join(TEMPLATES, 'depot_build.template.vdf'), 'utf8'), values, header));

  console.log(`Steam folder checked (${checks.length} checks passed). Wrote:\n  ${appFile}\n  ${depotFile}\n`);
  console.log(opts.upload ? 'This build UPLOADS when you run it.' : 'This is a preview build: nothing is uploaded.');
  console.log('Run it yourself from the Steamworks SDK (tools\\ContentBuilder\\builder\\steamcmd.exe), signed in as your build account.');
  console.log("Type the password and Steam Guard code when steamcmd asks; don't put them in the command or in a file:\n");
  console.log(`  & "<Steamworks SDK>\\tools\\ContentBuilder\\builder\\steamcmd.exe" +login <build account name> +run_app_build "${appFile}" +quit\n`);
  console.log(`Then read the logs in ${path.join(OUT, 'output')}${opts.upload ? ' and find the build under App Admin → SteamPipe → Builds' : ''}.`);
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) process.exit(main(process.argv.slice(2)));
