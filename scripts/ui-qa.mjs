// UI check on the built game: screenshots and a readability audit at the screen sizes, UI sizes and
// Windows display scaling a Steam player is likely to have (docs/steam/ui-and-accessibility-qa.md).
// Each scenario runs in its own offscreen Electron process (scripts/ui-qa/main.mjs), so no window opens
// and one that crashes costs only itself. Run `vite build` first. Development only.
//
//   node scripts/ui-qa.mjs [out folder=.cache/ui-qa] [name filter] [--strict]
//
// Prints one line per screenshot and the distinct findings. --strict exits 1 when any text is below
// 4.5:1 contrast or a HUD panel runs past the window.
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
const strict = args.includes('--strict');
const [outArg, filter] = args.filter((a) => !a.startsWith('--'));
const out = path.resolve(outArg ?? path.join(root, '.cache', 'ui-qa'));
mkdirSync(out, { recursive: true });
const electron = (await import('electron')).default;

const start = [['click', 'Skip for now', 800], ['click', 'Quick start', 6000]];
const full = [
  ['shot', 'title-profile'],
  ['click', 'Skip for now', 800],
  ['shot', 'title'],
  ['click', 'Quick start', 6000],
  ['shot', 'play'],
  ['click', 'Contracts', 900],
  ['shot', 'contracts'],
  ['click', 'Performance', 900],
  ['shot', 'performance'],
  // the Dock schedule (B) over the page, closed again
  ['key', 'b', 900],
  ['shot', 'dock-schedule'],
  ['key', 'b', 600],
  ['click', 'Upgrades', 900],
  ['shot', 'upgrades'],
  ['click', 'Staff', 900],
  ['shot', 'staff'],
  ['click', 'Overview', 900],
  ['shot', 'overview'],
  // the forklift list with the service advice over it
  ['click', 'Forklifts', 700],
  ['shot', 'overview-forklifts'],
  ['click', 'Docks', 500],
  ['key', 'g', 900],
  ['shot', 'goals'],
  ['key', 'Escape', 500],
  ['key', 'v', 900],
  ['shot', 'clean-view'],
  // the traffic heat map from the camera bar (it opens the Operations view for itself), then off and back
  ['click', 'Traffic heat map: where forklifts and jobs wait (on the warehouse floor)', 1800],
  ['shot', 'heatmap'],
  ['click', 'Hide the traffic heat map', 600],
  ['key', 'i', 1200],
  // the Operations view (I) over the clean view, then back where it was
  ['key', 'i', 1800],
  ['shot', 'operations'],
  ['key', 'i', 1200],
  ['key', 'v', 600],
  ['key', 'h', 900],
  ['shot', 'controls-help'],
  ['key', 'Escape', 500],
];
const reduced = [...start, ['shot', 'play'], ['click', 'Overview', 900], ['click', 'Forklifts', 700], ['shot', 'overview-forklifts'], ['click', 'Docks', 500], ['click', 'Contracts', 900], ['shot', 'contracts'], ['key', 'b', 900], ['shot', 'dock-schedule'], ['key', 'b', 600], ['key', 'g', 900], ['shot', 'goals'], ['key', 'Escape', 500], ['key', 'v', 900], ['shot', 'clean-view'], ['key', 'i', 1800], ['shot', 'operations']];
const tutorial = [['click', 'Skip for now', 800], ['click', 'New game', 6000], ['shot', 'tutorial']];
// a decision over the world with a management page open (Pause for decisions holds the card), then folded
const decision = [...start, ['key', '4', 26000], ['click', 'Contracts', 900], ['shot', 'decision-with-page'], ['click', 'Fold this decision to its title (it keeps counting down)', 700], ['shot', 'decision-folded'], ['key', 'i', 1800], ['shot', 'decision-operations']];

/** By device scale factor: 1.25 and 1.5 are a 1920×1080 screen with Windows scaling at 125 % and 150 %. */
const RUNS = {
  1: [
    { name: '1280x720-standard', w: 1280, h: 720, uiScale: 'standard', steps: full },
    { name: '1366x768-standard', w: 1366, h: 768, uiScale: 'standard', steps: reduced },
    { name: '1600x900-standard', w: 1600, h: 900, uiScale: 'standard', steps: reduced },
    { name: '1920x1080-standard', w: 1920, h: 1080, uiScale: 'standard', steps: full },
    { name: '2560x1440-standard', w: 2560, h: 1440, uiScale: 'standard', steps: reduced },
    { name: '1280x720-compact', w: 1280, h: 720, uiScale: 'compact', steps: reduced },
    { name: '1280x720-large', w: 1280, h: 720, uiScale: 'large', steps: reduced },
    { name: '1920x1080-compact', w: 1920, h: 1080, uiScale: 'compact', steps: reduced },
    { name: '1920x1080-large', w: 1920, h: 1080, uiScale: 'large', steps: reduced },
    { name: '1280x720-tutorial', w: 1280, h: 720, uiScale: 'standard', steps: tutorial },
    { name: '1920x1080-large-tutorial', w: 1920, h: 1080, uiScale: 'large', steps: tutorial },
    { name: '1280x720-decision', w: 1280, h: 720, uiScale: 'standard', settings: { pauseForDecisions: true }, steps: decision },
    { name: '1366x768-decision', w: 1366, h: 768, uiScale: 'standard', settings: { pauseForDecisions: true }, steps: decision },
    { name: '1920x1080-large-decision', w: 1920, h: 1080, uiScale: 'large', settings: { pauseForDecisions: true }, steps: decision },
  ],
  1.25: [{ name: '1920x1080@125-standard', w: 1536, h: 864, uiScale: 'standard', steps: reduced }],
  1.5: [{ name: '1920x1080@150-standard', w: 1280, h: 720, uiScale: 'standard', steps: reduced }],
};

for (const [dpi, scenarios] of Object.entries(RUNS)) {
  for (const sc of scenarios.filter((s) => !filter || s.name.includes(filter))) {
    const file = path.join(out, `scenario-${sc.name}.json`);
    writeFileSync(file, JSON.stringify([sc]));
    const profile = mkdtempSync(path.join(tmpdir(), 'wareflow-uiqa-'));
    const r = spawnSync(electron, [path.join(root, 'scripts', 'ui-qa', 'main.mjs')], {
      env: { ...process.env, UIQA_DIST: path.join(root, 'dist'), UIQA_OUT: out, UIQA_SCENARIOS: file, UIQA_DPI: dpi, UIQA_PROFILE: profile },
      stdio: ['ignore', 'ignore', 'pipe'],
      timeout: 300_000,
    });
    if (r.status || r.error) console.error(`${sc.name}: ${r.error ? r.error.message : `exit ${r.status}`}\n${String(r.stderr ?? '').split('\n').slice(-5).join('\n')}`);
    try {
      rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
    } catch {
      /* a file still held: the temp folder stays */
    }
  }
}

const findings = { lowContrast: new Map(), hudOverflow: new Map(), clipped: new Map(), small: new Map(), tinyControls: new Map(), offscreenControls: new Map() };
const key = { lowContrast: (x) => `${x.ratio}:1 ${x.fg} on ${x.bg} ${x.px}px "${x.text}"`, hudOverflow: (x) => `${x.hud} ${x.rect.join(',')}`, clipped: (x) => `${x.ellipsis ? '(…) ' : ''}${x.text}`, small: (x) => `${x.px}px ${x.text}`, tinyControls: (x) => `${x.w}x${x.h} ${x.text}`, offscreenControls: (x) => x.text };
for (const f of readdirSync(out).filter((f) => f.startsWith('results-'))) {
  for (const sc of JSON.parse(readFileSync(path.join(out, f), 'utf8')).scenarios) {
    if (sc.error) console.log(`${sc.name}: ERROR ${sc.error}`);
    for (const s of sc.steps?.filter((x) => 'click' in x && !x.ok) ?? []) console.log(`${sc.name}: no "${s.click}" to click`);
    for (const s of sc.steps?.filter((x) => x.shot) ?? []) {
      const a = s.audit;
      const where = `${sc.name}/${s.shot}`;
      console.log(`${where.padEnd(42)} ${a.viewport.join('x')}  low contrast ${a.lowContrast.length}  past edge ${a.hudOverflow.length}  clipped ${a.clipped.length}  <11.5px ${a.small.length}  small controls ${a.tinyControls.length}`);
      for (const [k, m] of Object.entries(findings)) for (const x of a[k]) m.set(key[k](x), [...(m.get(key[k](x)) ?? []), where]);
    }
  }
}
for (const [k, m] of Object.entries(findings)) {
  console.log(`\n${k}: ${m.size} distinct`);
  for (const [v, w] of [...m.entries()].slice(0, 30)) console.log(`  ${v}  (${w.length}×, e.g. ${w[0]})`);
}
console.log(`\nScreenshots in ${out}`);
if (strict && (findings.lowContrast.size || findings.hudOverflow.size)) process.exit(1);
