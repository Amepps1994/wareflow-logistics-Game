# Marketing assets checklist

Sizes from Valve's store asset page as read on 2026-10-15 ("old dimensions are no longer accepted" since
August 2024): check the Steamworks upload page again before making art. None of these exist yet. The capture
notes below are for the Unity game (2.x).

## Store and library art

| Asset | Size | Required | Content | Status |
| --- | --- | --- | --- | --- |
| Header capsule | 920×430 | yes | logo + artwork | NOT STARTED |
| Small capsule | 462×174 | yes | logo + artwork, readable at small size | NOT STARTED |
| Main capsule | 1232×706 | yes | logo + artwork | NOT STARTED |
| Vertical capsule | 748×896 | yes | logo + artwork | NOT STARTED |
| Page background | 1438×810 | optional | subtle artwork, not bright | NOT STARTED |
| Library capsule | 600×900 | yes | logo + artwork | NOT STARTED |
| Library hero | 3840×1240 PNG | yes | artwork only, no logo | NOT STARTED |
| Library logo | 1280 wide and/or 720 tall, PNG | yes | logo on transparency (sits on the hero) | NOT STARTED |
| Library header | 920×430 | yes | logo + artwork | NOT STARTED |
| Shortcut icon | 256×256 .ico or .png | yes | `unity/WareFlow/Assets/WareFlow/Resources/AppIcon.png` (512×512, the game's icon) scaled down can be the start | PARTIAL |
| App icon | 184×184 .jpg | yes | small logo | NOT STARTED |

Capsule artwork can be drawn or rendered from the game's own world (the parcel hub, the warehouse, trucks at the
doors); it must be the developer's own art or properly licensed, and if made with AI tools, declared in the
content survey. The WareFlow logotype in the game is text set in Barlow (OFL), which may be used in art.

## Screenshots (at least 5; 1920×1080 or larger, 16:9, gameplay only)

Capture from the Unity game itself at 1920 × 1080 or 2560 × 1440 (Graphics: Ultra or High, Interface size 100 %),
with the HUD hidden for world shots (the Hide HUD shortcut, X unless moved; Settings → Controls shows its key; X
again or Esc brings the HUD back) and shown for the tab shots. For a busy site, import a save the headless tools
write (title screen → Import a save), or play to day 3 or later:

```powershell
dotnet build unity/Sim/WareFlow.Sim.Tools -c Release
$sim = "unity/Sim/WareFlow.Sim.Tools/bin/Release/net11.0/wareflow-sim.exe"
& $sim peaks save grow 1 4 10 $env:TEMP\wareflow-busy.json --busy=2
```

(Import that file once before relying on it: if Import refuses it, play to day 3 or later instead.) No overlays
added afterwards, no marketing text, nothing from a development session (developer tools off, no debug panel,
Settings → Display → Frame counter off).

1. A busy yard by day: trucks queued at the gate and reversing onto doors, forklifts unloading (HUD hidden).
2. The Contracts tab with an offer, its rush-hour forecast and door wait, the site behind it.
3. Inside, with the roof lifted (C) or the Operations view (I): racks, forklifts carrying pallets, staff in vests.
4. Night: dock floodlights, lit windows, headlights, a truck leaving.
5. The parcel hub's sort hall: sorters at the scan benches, the conveyor running.
6. Weather: rain or snow in the yard, or fog at the gate.
7. The site menu with several sites open, or Eastport's cold room, or the Regional DC's size.
8. The Performance tab: the daily results and Where time went, or the traffic heat map.
9. A decision card (rush order or breakdown) during a busy moment.
10. The Staff tab with traits and levels, and the shift change at the personnel door.

Mark at least four as suitable for all ages. Keep the raw PNGs out of the game files (the Steam validator
fails a folder with screenshots in it).

## Achievement icons (only with Steam achievements)

The game has 53 achievements of its own (`Sim/Config/Achievements.cs`), shown on the Goals page. They become Steam
achievements only with Steamworks code and an App ID, and neither exists. If Andrew wants them: two icons each (the
achievement earned, and the greyed one not yet earned), 106 in all, at the size Steamworks' Stats and Achievements
page asks for on the day, drawn from the game's own world as the capsules are. NOT STARTED.

## Trailer

See [trailer-storyboard.md](trailer-storyboard.md). Not produced.

## Other

- [ ] Store page text approved by the owner ([store-page-draft.md](store-page-draft.md))
- [ ] Developer and publisher names decided (also `Company` in `Game/GameVersion.cs`)
- [ ] Support contact and privacy notice
- [ ] Playtest capsules (library capsule and community icons) if a Playtest runs
