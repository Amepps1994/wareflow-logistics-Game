# Toolchain upgrade (October 2026)

Stage 2 of the local-first work: Electron, React, TypeScript, Three.js and the packages they drag along,
brought to the newest stable releases that work together. Everything ran on Andrew's PC (Windows 11, Node
26.11.1, npm 11.20.0, pwsh 7.6). Versions were verified against the npm registry and the projects' own
release pages on **2026-10-13 at 03:07 (UTC+1)**.

## 1. Before and after

| Package | Declared before | Locked before | Latest stable (npm `latest`) | Declared after | Locked after | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| electron | ^44.7.0 | 44.7.0 | 44.7.0 (7 Oct; 45 still beta) | ^44.7.0 | 44.7.0 | Already newest. Bundles Chromium 152.0.7977.130, Node 24.21.0, V8 15.2. |
| react, react-dom | ^19.2.0 | 19.3.0 | 19.3.0 (9 Sep) | ^19.3.0 | 19.3.0 | Already newest; range tightened. |
| @types/react, @types/react-dom | ^19.2.0 | 19.3.0 | 19.3.0 | ^19.3.0 | 19.3.0 | |
| typescript (`tsc`) | ^6.0.3 | 6.0.3 | 7.0.2 (20 Aug) | `@typescript/native`: npm:typescript@^7.0.2 | 7.0.2 | The native (Go) compiler: `npx tsc` is 7.0.2. See §2. |
| typescript (API for tooling) | – | – | – | `typescript`: npm:@typescript/typescript6@^6.0.2 | 6.0.3 | What typescript-eslint and editors import. See §2. |
| three | ^0.185.0 | 0.185.1 | 0.186.1 (r186, 24 Sep) | ^0.186.1 | 0.186.1 | |
| @types/three | ^0.185.0 | 0.185.4 | 0.186.0 | ^0.186.0 | 0.186.0 | |
| vite | ^6.3.5 | 6.4.4 | 8.3.4 | ^8.3.4 | 8.3.4 | Rolldown + Oxc bundler. |
| @vitejs/plugin-react | ^4.3.4 | 4.7.0 | 6.1.2 | ^6.1.2 | 6.1.2 | Needs Vite 8. |
| typescript-eslint | ^8.71.1 | 8.71.1 | 8.71.2 | ^8.71.2 | 8.71.2 | Peer range `typescript >=4.8.4 <6.1.0`. |
| electron-builder | ^26.15.3 | 26.15.3 | 26.15.3 | unchanged | 26.15.3 | |
| electron-updater | ^6.8.9 | 6.8.9 | 6.8.9 | unchanged | 6.8.9 | The app's only runtime dependency. |
| eslint, zustand, tsx | current | 10.12.0, 5.0.15, 4.23.15 | same | unchanged | same | Already newest. |
| @types/node | ^22.15.0 | 22.20.5 | 26.6.5 | unchanged | 22.20.5 | Kept on the Node line the project supports (`engines` ≥ 22.12). |

Sources: npm registry (`npm view … version/peerDependencies/engines`), github.com/electron/electron/releases,
github.com/facebook/react/releases, github.com/microsoft/TypeScript/releases and the TypeScript 7.0
announcement (devblogs.microsoft.com/typescript/announcing-typescript-7-0), github.com/mrdoob/three.js
(releases/tag/r186 and the wiki Migration Guide), vite.dev/guide/migration and v7.vite.dev/guide/migration.

## 2. The one real compatibility constraint: TypeScript 7

TypeScript 7.0 is the native compiler and **ships no programmatic API** (a new one is expected in 7.1).
typescript-eslint, which the lint step relies on for type-aware rules, needs that API and declares
`typescript >=4.8.4 <6.1.0`. The TypeScript team's documented answer, used here, is to run both:

- `@typescript/native` → `typescript@7.0.2` provides the `tsc` binary, so `npm run typecheck` and the
  `build` script use the native compiler (type-check of both tsconfigs: 1 s, was 4 s).
- `typescript` → `@typescript/typescript6` (6.0.3 API, `tsc6` binary) is what `import 'typescript'`
  resolves to, so typescript-eslint and any editor using the workspace TypeScript keep working.

Nothing in `tsconfig.json` needed changing: it already used `moduleResolution: bundler`, `strict`,
`types: []` and no `baseUrl`, which are the settings 7.0 makes mandatory or default. If this split is not
wanted, the rollback is `npm.cmd install -D typescript@^6.0.3` and removing `@typescript/native`; the
alternative "stay on 6.0.3" matrix is otherwise identical.

## 3. Compatibility edits

- `package.json`: the version ranges above, `engines.node` ≥ 22.12.0 (Vite 8's floor; CI already runs Node 22
  through `.nvmrc`), and a `sim:traffic` script from stage 1.
- `README.md`: the Node requirement line.
- No source edits were needed: `vite.config.ts` uses no removed options (`base`, `plugins`, `define`,
  `server`, `build.target`, `build.chunkSizeWarningLimit` are all current in Vite 8); the renderer uses no
  API renamed in r186 (`Source`→`TextureSource`, `LightProbeGrid`, `PCFSoftShadowMap` on WebGPU,
  `toTrianglesDrawMode`) and no `Object3D` subclass with its own `dispose()`; React 19.3 adds features
  (View Transitions, Fragment refs) and no breaking change for this app's single `createRoot` under
  `StrictMode`; Electron did not change.
- `.claude/launch.json` (dev convenience): `vite preview` / `vite` entries for the in-app browser.

## 4. Checks run

| Check | Before upgrade | After upgrade |
| --- | --- | --- |
| `npm.cmd run typecheck` | pass (4 s, tsc 6.0.3) | pass (1 s, tsc 7.0.2) |
| `npm.cmd run lint` | pass | pass (typescript-eslint 8.71.2 on the 6.0 API) |
| `npm.cmd test` | 220 pass | 220 pass |
| `npm.cmd run sim:test` | 19/19 | 19/19 |
| `npm.cmd run sim:soak` / `sim:career` | pass, no stuck reports | pass (stage 1 numbers) |
| `npx vite build` | 2.5 s; `index-*.js` 1,356 kB (gzip 403.2 kB) | 0.64 s; 1,366 kB (gzip 396.9 kB) |
| `npm.cmd run desktop:smoke` (from source) | pass: rendered, WebGL 2, fonts, audio, bridge, no console errors | pass |
| `npm.cmd run desktop:win` | – | pass: `release/WareFlow-Setup-1.4.0.exe` (107.8 MB) and `WareFlow-1.4.0-portable.exe`, with `app-update.yml` |
| `node scripts/desktop-smoke.mjs release/win-unpacked/WareFlow.exe` | – | pass; the exe carries the `Electron/44.7.0` version string |
| Title screen and a quick-start game in the browser pane (Vite preview of `dist/`) | – | renders; no console errors |
| `npm.cmd audit` | – | 8 moderate, all dev-only (electron-builder → @electron/get → global-agent → roarr); `--omit=dev`: 0 |

Not run: hands-on play of the packaged build (needs a person), FPS comparison on real hardware (the
renderer code did not change; r186 lists no lighting or colour-management default changes that apply to
`WebGLRenderer` + `MeshStandardMaterial` scenes). GPU acceleration flags in `desktop/main.mjs` are
unchanged (`force_high_performance_gpu`, `enable-unsafe-swiftshader` for machines without a usable GPU).

## 5. Electron security review (unchanged, re-read)

`contextIsolation: true`, `nodeIntegration: false`, `sandbox: true`; the game is served from the privileged
`wareflow://` scheme with a strict CSP (`default-src 'self'`, no remote scripts); `will-navigate` and
`setWindowOpenHandler` keep the window on the game and send links to the system browser; IPC handlers
check the sender frame's origin; devtools only when not packaged. Nothing was weakened.

## 6. Unresolved warnings

- npm 11 refuses to run install scripts it has not been told to allow: `esbuild` (an optional Vite peer now,
  not used by the build) and `electron-winstaller` (electron-builder's Squirrel target, not used: the app
  builds NSIS and portable). Harmless; `npm install-scripts approve <pkg>` would silence them.
- The audit's 8 moderate findings sit in electron-builder's dependency chain and only run on the build PC;
  electron-builder 26.15.3 is its newest release, so there is no fix to take yet.

## 7. Rollback

The upgrade is one commit on the local branch `claude/project-thread-uokrf2`: `git revert <that commit>`
or `git checkout 950dcb3 -- package.json package-lock.json README.md` followed by `npm.cmd ci` puts the
previous toolchain back without touching anything else.

## 8. Reproduce

```powershell
Set-Location 'C:\Users\andre\Documents\GitHub\wareflow-logistics-command'
npm.cmd ci --no-audit --no-fund
npm.cmd run check          # typecheck, lint, unit tests, acceptance
npx.cmd vite build
npm.cmd run desktop:smoke
npm.cmd run desktop:win    # release\WareFlow-Setup-1.4.0.exe and release\WareFlow-1.4.0-portable.exe
node scripts/desktop-smoke.mjs release/win-unpacked/WareFlow.exe
```

## 9. Windows QA checklist for a release build

1. Install `WareFlow-Setup-<version>.exe` on a clean user account and on the main PC (next to the existing
   install only when a release is intended): first launch maximised, title screen, fonts, sound.
2. Load each existing save slot; play ten minutes; save; relaunch; the save is still there.
3. Fullscreen (F11), interface size (Ctrl +/-/0), Quit from the title screen, exported save dialog.
4. Graphics setting low/medium/high: the frame counter (Settings → Show FPS) in a busy yard.
5. Update check on the title screen against the published release.
