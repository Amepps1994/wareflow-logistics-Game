# Steamworks approval runbook

From a Steamworks account to a released game, in order. Every step here is **HUMAN ACTION REQUIRED**: it
happens in the developer's Steamworks account, and nothing is approved, priced or listed yet. Based on
Valve's release, review, store asset, Playtest and content survey docs as read on 2026-10-15.

For the Unity game (2.x) the order and Valve's checks are unchanged; the build and upload steps are in
[steamworks-setup.md](steamworks-setup.md).

## Order of work

| # | Step | Where | Needs | Time to allow |
| --- | --- | --- | --- | --- |
| 1 | Steam Direct onboarding: agreements, identity, tax, bank, app fee | partner.steamgames.com | the developer | days for Valve to confirm |
| 2 | Create the app, depot, launch option, build account | [steamworks-setup.md](steamworks-setup.md) §1–2 | App ID | an hour |
| 3 | First preview build, then an upload to a private branch | steamworks-setup.md §3–4 | the repository, steamcmd | an hour |
| 4 | Test through the Steam client (checklist) | steamworks-setup.md, "Verify in the Steam client" | two Windows PCs | a day |
| 5 | Store page: description, tags, features, system requirements, languages (English), controls | Steamworks → Store presence | [store-page-draft.md](store-page-draft.md) | a day |
| 6 | Graphical assets: capsules, library art, icons, 5+ screenshots, trailer | Steamworks → Graphical assets | [marketing-assets-checklist.md](marketing-assets-checklist.md) | days (art) |
| 7 | Content survey, including the Generative AI section | Steamworks → Content survey | [licensing-findings.md](licensing-findings.md#steam-content-survey-ai-generated-content) | an hour |
| 8 | Store presence checklist → "Mark as ready for review" | Steamworks | steps 5–7 | Valve: 3–5 business days; submit 7+ business days ahead |
| 9 | Coming Soon page live | after store review | approval | at least 2 weeks before release |
| 10 | Optional Steam Playtest | [playtest-plan.md](playtest-plan.md#steam-playtest-setup) | its own app, depot, capsules | its own simplified review |
| 11 | Game build checklist: a near-final build on the **default** branch, set live by hand | SteamPipe → Builds | a build that matches the store page | — |
| 12 | Build review → "Mark as ready for review" | Steamworks | store review submitted first | Valve: 3–5 business days; plan 7 |
| 13 | Price (and regional prices), release date, launch discount if any | Steamworks → pricing | owner's decision, "Manage pricing" permission | — |
| 14 | Release: Release App → Publish Now → Release Now | product landing page | everything approved | approved games don't release by themselves |

## What Valve checks (as documented)

- **Store page**: only features in the game at launch (anything planned must be clearly marked as not yet
  released); capsules show a readable title or logo; screenshots show gameplay only; a detailed, coherent
  description; no links to other websites.
- **Build**: it launches on every OS the store page lists (Windows only here), every feature the page lists
  is in the build, and in-game purchases (there are none) would have to use Steam Wallet.

## Things that would fail review today

- No capsules, library art or screenshots yet.
- Any mention of Steam Cloud, Steam achievements, controller support, Mac/Linux or multiplayer (none exist). The
  game's own 30 achievements may be described as kept in the game.
- The Goals page's line "a Steam copy will unlock the same ones there" (`Game/HudOverlays.cs`, the Goals page's summary): no build does, so
  Valve's build review could read it as a promise. Andrew decides whether it stays.
- A build on the default branch that differs from the store page's feature list.

## Permissions to plan for

Publishing a Coming Soon page or releasing needs "Publish app changes to Steam" and "Manage pricing and
discounts". Keep the build account limited to uploads; do pricing and release from the owner's account.
