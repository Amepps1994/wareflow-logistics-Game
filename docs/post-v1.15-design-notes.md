# Post-1.15 design notes: what was not built, and how it could be

Companion to the post-v1.15 report (`docs/post-v1.15-report.md`). These are designs and test plans only: nothing
here ships, and each needs Andrew's word before any of it is built. Status words as in the report.

## X1. A second cross-aisle connection or a sorting pad near the docks (RESEARCHED, not merged)

**Researched on Andrew's "Yes" (21 Oct).** A third shape, cheaper than both below, was built on the local branch
`x1-sort-split`: the existing sorting lane cut in two, its east half entered from the cross aisle at x −7.6 by the
conveyor doors, so its halves take a forklift each. Behind a switch (off in the game). The 36-run suite passed its
gates: Regional 4 +$3.9k a run and no collapses (2 before), Regional 10 dwell p95 88.6 → 79.4 game min, grow −$4.0k.
Details in the report, D5. The two shapes below were not built.

**What failed before.** The 1.14 pass built a second sorting lane at the far east end (zone `sort2`). It halved the
time jobs were held by the sorting lane at Regional 10 (1,712 → 713 job-minutes in a 40-hour trace) but every trip to
it ran the whole cross aisle, whose middle stretch's queueing rose 153 → 252 forklift-minutes; Regional 10's on time
fell 67.9 → 62.5 % and Regional 4's reputation 71.7 → 63.9. The patch is kept on the PC
(`.worktrees/master-1.14/.cache/review-v114/experiment-second-sort-lane.patch`) and is not used here.

**What a replacement must target.** The route topology, not the number of sort slots: the one cross aisle is the
only east–west path, and every sorting trip, put-away to a far aisle and charger trip crosses its middle.

Two shapes worth measuring, in an isolated branch:

1. **A second cross-aisle connection** north of the racks (z ≈ −44, behind the rack ends), joined to the existing
   cross aisle at the charging bay (west) and at the cold-room corridor (east): an east–west route that sorting and
   cold-room trips can take without the middle stretch. Needs: nav-graph nodes and junction boxes (junctions.ts),
   walk-graph crossings, a rack face's last bay given up (the slot count changes: a layout and save question),
   the renderer's floor paint. Risk: a second junction set doubles the places deadlocks can form.
2. **A sorting pad by the conveyor doors** (docks 4–5), fed straight off the conveyors, so a sorted pallet's put-away
   starts near the racks it goes to. Needs: the conveyor root moved, sort slots relocated, the dispatch office moved.

**How to judge.** The 36-run suite (gates as for any change), plus a 40-hour Regional 10 trace per shape comparing
job-minutes held by the sorting lane and forklift-minutes queued on each cross-aisle stretch, trip length per
put-away, ghost overlaps (`sim:traffic`), dwell p95 and on time at grow, grown, Regional 4 and Regional 10. Reject if
any ordinary site does worse than the gates allow. Saves: a new layout needs a save migration plan before any build.

## X2. Inter-site stock transfers (NOT BUILT; architecture only)

The network shares money, reputation and progression, not stock. A real transfer needs:

- **Ownership and booking**: a transfer order (from-site, to-site, SKU, pallets) as a shipment pair: an outbound
  order at the sender (picked, staged, loaded like any order) and an inbound delivery at the receiver, booked from the
  sender's departure plus a road time between the sites.
- **Carrier and truck**: a company truck (the WareFlow Fleet) whose round trip takes real time, with a cost per
  trip on the ledger (`addLedger` 'transfer'), never a teleport.
- **Both sites simulating**: background sites already run (Network); the receiving delivery must survive a save
  taken with the truck on the road (both states saved, the truck's arrival time absolute).
- **Interactions**: off-peak agreements (a company truck is not a client's, so not deferred), the Dock schedule
  (movable like any booking), contracts' stock targets (cover hours) at both ends, reorders.
- **UI**: a Stock tab action (move N pallets of X to site Y, with cost and arrival), the trucks list, the day report.

Test plan: two-site determinism (1x/8x, save/reload mid-road), cash conservation across sites after every transfer,
no pallet in two places (invariants), and a suite run with a player that balances stock between sites.

## X3–X5

- **X3 wear-based breakdowns**: out of scope (the brief), not designed.
- **X4 automatic hot-aisle routing**: out of scope; Andrew chose "Heat map only" in 1.14, and the 20 m and 60 m
  experiments failed the gates. The heat map's cause panel (this pass) points at the player's own choices instead.
- **X5 post-processing (GTAO, SMAA)**: not built. The render-target graph it would have to join:

  ```
  plain drawing (upscaler off):  scene ──► canvas (MSAA from the context; tone map + sRGB in the materials)
  upscaling (FSR / NIS):         scene ──► sceneTarget (RGBA8, 4× MSAA, isXRRenderTarget: tone-mapped, sRGB)
                                              ├─ FSR: EASU ──► upTarget ──► RCAS ──► canvas
                                              └─ NIS: NVScaler ──► canvas   (at 100 %: RCAS or NVSharpen only)
  Intel Auto: the canvas is a desynchronized (low-latency) context: a separate layer the compositor does not blend
  with the HUD every frame (the GPU-memory growth fix, post-v1.11).
  ```

  An AO pass needs depth and normals the scene target does not keep (`resolveDepthBuffer: false`) and would run
  before tone mapping, which the materials do in-shader: it would need a second, linear HDR target, a normal pass and
  a re-ordering of FSR/NIS's input, at roughly twice the scene target's memory, on Intel too. SMAA duplicates the
  MSAA the scene target and the canvas already do. The baked contact shades (racks, walls, and this pass's pallet
  footprints) already ground what an AO pass would. Not worth the risk to the Intel path this pass; revisit only with
  a High/Ultra-only prototype measured on the Intel low-latency canvas.
