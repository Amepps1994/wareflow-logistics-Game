# UI and accessibility QA

> **Electron-era record (1.x).** This audit ran on the 1.x Electron game's web page (DOM contrast, CSS tokens) and is
> kept as written. The Unity game's HUD is UI Toolkit (`Game/Theme.cs`, with Settings → Accessibility in
> `Game/HudAccess.cs` and `Game/Accessibility.cs`); this audit has not been repeated on it, and the human checks
> below are still open.

Targeted checks of readability and controls on the real build. This is **not** a WCAG audit or
certification: contrast was measured with an automated approximation, and screen readers, colour
blindness and touch were not tested.

## How it was checked

`node scripts/ui-qa.mjs` (after `npx.cmd vite build`) serves the built `dist/` from `wareflow://game/` as
the desktop app does, in a fresh profile each time, in offscreen windows (nothing opens on screen), at:

- 1280×720, 1366×768, 1600×900, 1920×1080, 2560×1440 at 100 %;
- a 1920×1080 screen at Windows scaling 125 % (the game sees 1536×864) and 150 % (1280×720);
- Compact, Standard and Large UI size at 1280×720 and 1920×1080;
- views: profile prompt, title screen, play after Quick start, Contracts, Performance (daily chart),
  Upgrades, Staff, Overview, the Goals window (G), the clean screen with every page closed (V), Controls help (H),
  the tutorial coach.

That is 59 screenshots. On each, a DOM audit listed text under 11.5 px, clipped text, controls under
24×24 px or off screen, HUD panels running past the window, and every text's contrast against its
composited background (translucent panels composited over the world colour; text over gradients or the
3D view is skipped as unmeasurable).

## Results

| Check | Before (727454b) | After (this branch) |
| --- | --- | --- |
| Distinct texts below 4.5:1 (normal size) | **131**: secondary text `#6b7694` on tinted panels (3.9–4.5:1), white numerals on the green tab badge (3.5:1) and red bell/tab badges (4.1:1), green reward text (4.4:1), status text on red/amber/green tints, staff trait chips (4.2:1) | **0** |
| HUD panels past the window edge | none at any size | none |
| Clipped text | line-clamped client product lists and a long shipment route (both end in "…", by design); **staff names cut to a few letters** in the narrow (≤1280 px) right column | names shown in full; the level pips and trait move under the name |
| Smallest text, Standard | 11 px for overlines, badges and chart ticks (`--fs-xs`); body labels 12–14 px | unchanged |
| Smallest text, Compact | 9.9 px (11 × 0.9) | unchanged: Compact is the player's choice; Standard is the default |
| Controls under 24×24 px | only the rack-slot picking targets inside the 3D view (24×16 when the roof is open); HUD buttons all ≥24 px | unchanged |
| HUD fits | every size down to 1280×720, and 1920×1080 at 150 % scaling, with Standard; Large fits at 1280×720 | unchanged |

What changed (commit "Readable status text and badges…"): `--ink-400` to `#606b89`; badge backgrounds to
`--green-700`/`--red-700`; status text to the `-700` shades; a new `--violet-700` for trait chips and
`--green-800` for the success button's hover; the focus ring from 45 % to 70 % opacity (about 2:1 → 3.3:1
against white). Icons, bars and dots keep their colours.

## Verified in code (not by the harness)

- **Focus ring**: `src/styles/global.css` gives every focusable element a 3 px `:focus-visible` outline; only
  the 3D canvas, menu and dialog containers opt out (their buttons keep it).
- **Keyboard**: Tab cycles trucks and forklifts while the world has focus and moves through the HUD once a
  control has focus (`src/hooks/useKeyboardShortcuts.ts`); `/` focuses search; Esc closes menus and dialogs,
  stops following, deselects and closes the open page in that order; G, H, V, N, F and the camera keys as
  in the README. Dialogs trap focus (`useFocusTrap.ts`).
- **Reduced motion**: Settings → Reduced motion, and the system's `prefers-reduced-motion`, stop camera
  easing and UI animation (`WorldRenderer.ts`, `useDocumentSettings.ts`, `global.css`).
- **UI size**: Compact/Standard/Large scale every type and layout token, not the world (`tokens.css`);
  Ctrl +/−/0 zoom the whole page from 80 % to 125 % in the desktop app.

## Not covered (REQUIRES HUMAN CHECK)

- A real keyboard-only session: the offscreen harness couldn't move focus with Tab, so the focus order was
  read from the code, not watched.
- Tooltips covering controls, a decision card with the right panel open, scroll affordance in long panels:
  look at them in the playtest builds at 1280×720.
- Colour-blind simulation of the status colours (red/green pairs carry text and icons too, which helps).
- Windows' own text scaling and high-contrast themes.

## Repeating the check

```powershell
npx.cmd vite build
node scripts/ui-qa.mjs                      # all scenarios, screenshots in .cache\ui-qa
node scripts/ui-qa.mjs .cache\ui-qa 1280x720 --strict   # one size; exit 1 on low contrast or a panel past the edge
```

Compare the counts with the table above; any new low-contrast text is a regression. The screenshots stay
in `.cache\ui-qa` (ignored by Git), which is also where to pick store screenshot candidates from.
