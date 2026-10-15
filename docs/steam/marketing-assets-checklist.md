# Marketing assets checklist

Sizes from Valve's store asset page as read on 2026-10-15 ("old dimensions are no longer accepted" since
August 2024): check the Steamworks upload page again before making art. None of these exist yet.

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
| Shortcut icon | 256×256 .ico or .png | yes | `desktop/icon.png` (512×512) scaled down can be the start | PARTIAL |
| App icon | 184×184 .jpg | yes | small logo | NOT STARTED |

Capsule artwork can be drawn or rendered from the game's own world (the isometric warehouse, trucks at the
docks); it must be the developer's own art or properly licensed, and if made with AI tools, declared in the
content survey. The WareFlow logotype in the game is HTML text in Barlow (OFL), which may be used in art.

## Screenshots (at least 5; 1920×1080 or larger, 16:9, gameplay only)

Capture from the game itself at 1920×1080 or 2560×1440 (Graphics: High or Ultra, Standard UI), from a
busy save (`npx.cmd tsx scripts/bench-save.ts save.json` writes one; Import save, or play to day 3+).
No overlays added afterwards, no marketing text, nothing from development builds (no debug panel).

1. A busy yard by day: trucks queued at the gate and reversing onto docks, forklifts unloading (clean view, V).
2. The Contracts tab with an offer and the workload bar, the warehouse behind it.
3. Inside the warehouse with the roof cut away: racks, forklifts carrying pallets, staff in vests.
4. Night: dock floodlights, lit windows, headlights, a truck leaving.
5. The site menu with several sites open, or Eastport's cold room, or Regional DC's size.
6. Performance tab: the daily results chart and Where Time Went.
7. A decision card (rush order or breakdown) during a busy moment.
8. The Staff tab with traits and levels, and the shift change at the personnel door.

Mark at least four as suitable for all ages. Keep the raw PNGs out of the game files (the Steam validator
fails a folder with screenshots in it).

## Trailer

See [trailer-storyboard.md](trailer-storyboard.md). Not produced.

## Other

- [ ] Store page text approved by the owner ([store-page-draft.md](store-page-draft.md))
- [ ] Developer and publisher names decided (also `author` in package.json)
- [ ] Support contact and privacy notice
- [ ] Playtest capsules (library capsule and community icons) if a Playtest runs
