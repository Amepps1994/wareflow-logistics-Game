# Inter-site freight: design RFC (post-1.16.1, M7)

Status: **DESIGN ONLY. NOT IMPLEMENTED.** Nothing in this document ships, and no transfer command, button, truck or
save field exists in the game. Building any of it needs Andrew's separate approval (brief, section 10). It extends the
earlier sketch in `docs/post-v1.15-design-notes.md` (X2) with what the code does today.

## 1. What the code does today (read from the source, 1.16.1, `c909af1`)

- **The network** (`src/game/simulation/Network.ts`) holds one `Simulation` per open site and ticks them all in
  lockstep on one clock and one game speed. The company's cash and reputation pass from site to site within a tick
  ("the baton") and are folded together by `settle()` so no site's change is lost; `progress` is one shared object.
  Only the site on screen sends sounds and effects; background sites raise alerts.
- **Stock is per site.** A pallet (`Pallet` in `src/types/game.ts`) lives in one site's `s.pallets` with a location
  (`slot`, `forklift`, `truck`, a dock's staging, the sorting area). There is no field naming another site, and no
  system reads another site's state during a tick.
- **Ownership of goods** is by SKU through each site's contracts (`Contract.skus`); deliveries are booked by
  `scheduleInbound` from a contract's booking (supplier, SKUs, pallets, ETA, deadline), orders by `scheduleOutbound`
  (customer, destination, lines, ETA, deadline, revenue, penalty). Both create a `Shipment` and a `Truck` that spawns
  on the public road (`spawnAt`) and drives in.
- **Other sites already appear as customers.** `src/data/carriers.ts` `DESTINATIONS` lists "Riverside Hub" (transit 40
  game minutes) and "Eastport" (70) as order destinations, and `scheduleOutbound` leaves out the site's own name. Those
  orders are labels: nothing arrives at Riverside. A transfer must not be confused with them (section 4).
- **The company's own carrier exists** (`CARRIERS` `wareflow`, "WareFlow Fleet": about 45 % of outbound orders are
  given to it), but it is a livery, not a fleet: no truck is owned, kept, fuelled or limited in number.
- **Ids** come from per-site counters that start in different ranges (`SITES[].counters`: trucks 2490…, shipments
  78466…), so ids are unique per site but not guaranteed unique across sites forever.

## 2. The smallest honest transfer

A transfer moves real pallets from site A to site B by a real truck, booked as a pair of shipments that both sites
already know how to work:

1. **Order at A** (outbound, `customer` = site B, `transfer` = id): picked from A's racks, staged, loaded at a door like
   any order. A's stock falls only as pallets are loaded (as today); they leave A's `s.pallets` when the truck departs.
2. **Road leg**: the truck's departure time plus a road time between the sites. The road time is not invented: take
   the existing `DESTINATIONS` transit for that pair where it exists (Southfield → Riverside 40 game min, → Eastport 70)
   and add a table for the pairs that lack one, reviewed by Andrew.
3. **Delivery at B** (inbound, `supplier` = site A, same `transfer` id): created **when A's truck departs**, with the
   pallets on board (their ids, SKUs, units, lots and variants carried over, ids re-issued by B's counter), ETA =
   departure + road time, and the deadline from B's usual inbound allowance. B unloads, sorts and puts it away with its
   own forklifts. B's stock rises only as pallets reach storage (as today).

Stock is never in two places: from departure to B's gate the pallets exist only as the transfer record's manifest
(section 3); B's delivery truck carries them from its spawn.

### Ownership

A transfer may move only the stock of a client that has an active contract at **both** sites (the SKUs on both
contracts). Otherwise B would hold goods it has no client for, and the stock-cover targets (`cover hours`) and orders
at B would not read them. The minimal prototype restricts this further (section 7).

## 3. Records and saves

```ts
// a company record (one per network, saved beside the sites, not inside either site's GameState)
interface Transfer {
  id: string;            // TR-<n>, from a network counter (unique across sites)
  from: SiteId; to: SiteId;
  contractId: string;    // the client both sites serve
  lines: { sku: string; pallets: number }[];
  status: 'booked' | 'staging' | 'loaded' | 'onRoad' | 'arrived' | 'putAway' | 'cancelled' | 'failed';
  outShipment: string;   // A's shipment id
  inShipment: string | null; // B's, from departure
  manifest: PalletSnapshot[] | null; // the pallets as they left A (onRoad only)
  departedAt: number | null; arriveAt: number | null;
  cost: number;          // charged once, on departure (ledger line 'Transfer TR-n' at A)
  error?: string;
}
```

- **Where it is saved:** a `transfers` list at the save's top level, beside `state` (the site on screen) and `others`
  (the other open sites) in `{ version, savedAt, state, others, settings, selectedSite }`
  (`src/game/save/saveSystem.ts`, a save of several sites since v4). Optional on read (an old save has none: `[]`);
  the save version is bumped only for this field, with a migration step, a round-trip test and the 1.4.0–1.11.0
  fixtures still loading.
- **States to save and reload, each with a test:** booked; pallets being staged at A; loaded, not departed; on the road
  (only the manifest holds the pallets); B's truck at B's gate; B's door faulty with the truck waiting; half unloaded;
  put away (complete). At 1x and 8x; saved across midnight; saved at A's departure tick.
- **Exactly once:** the departure tick does three things atomically in one network step: remove the pallets from A,
  write the manifest, create B's delivery from it. A save is taken between ticks, so it holds either the "loaded at A"
  or the "on the road" state, never both. The ledger charge is made in the same step and recorded on the transfer, so a
  reload cannot charge twice.

## 4. Money and contracts

- **No double revenue.** A transfer is not a client order and not a client delivery: A earns no outbound handling pay
  and B no inbound pay for it; neither shipment counts in the client's on-time record or penalties. It costs the
  company a trip (a fee per pallet and a fixed trip cost, values for Andrew to set), charged once at A's departure.
- **What it buys:** stock at B before an order there would go short. The trade-off is shown before booking: A's own
  cover for those SKUs after the transfer, and its next orders that would then go short.
- **Off-peak agreements** (`systems/offPeak.ts`) move a client's deliveries out of the rush windows; a company transfer
  is not one of them and is not moved. **The Dock schedule** may move B's delivery like any booking (its deadline is a
  company target with no client penalty; whether a moved transfer pays the carrier fee is for Andrew).
- **Chilled, frozen and hazardous goods** move only to a site with the storage for them (cold room, hazard bays), as
  `storable(s, sku)` already decides for deliveries.
- **"Riverside Hub" orders** stay what they are (a customer label with no stock moving); renaming that destination is a
  separate content decision.

## 5. Interface (when approved)

- Stock page at A: "Send to another site" on a SKU of a client both sites serve, with the destination, pallets,
  cost, the earliest arrival (departure is when A can load it, so it depends on A's doors and forklifts) and A's own
  cover afterwards. Disabled with the reason when stock is short, the client is not served at B, B cannot store it, or
  the company cannot pay.
- Cancel: before loading, free; after departure, not possible (the truck is on the road).
- Trucks list, the Dock schedule and both sites' day reports show the transfer with its id and status.
- Alerts: the transfer delayed (A's doors busy, B's door faulty), arrived, put away.

## 6. Acceptance suite (before any release)

- Two sites simulating together (Southfield and Riverside), deterministic: same seed, same transfers, same result at
  1x and 8x, and after save/reload at every state in section 3.
- Conservation: total pallets and units across both sites plus manifests constant through every transfer; total cash
  equal to the runs without transfers minus exactly the transfer charges; no pallet id in two places (invariants run
  on both sites and on manifests).
- Refusals change nothing: stock unavailable, no shared client, no storage at B, not enough credit; each with a test.
- The 36-run suite unchanged when no transfer is booked (36/36 identical), and a policy player that balances stock
  between two sites run against the same seeds without it (on time, shipments, net, collapses, at both sites).

## 7. Two scopes, from the code

| | Minimal prototype | Full four-site system |
| --- | --- | --- |
| Sites | Southfield → Riverside only | any pair of open sites |
| Goods | one SKU class: ambient pallets (no cold, no hazard, no mail or parcels) of a client served at both | all, with storage checks |
| Trucks | the existing outbound and inbound truck flows, `wareflow` livery, no owned fleet (the trip cost stands for it) | an owned fleet with a count, availability and round trips (a new system) |
| New code | `Transfer` record and save field; a network step at A's departure; the booking command; a Stock-page action; alerts | the same, plus fleet, rebooking rules, network-wide planning UI |
| Risk | medium: the departure step crosses two sites in one tick; save migration | high: a fleet changes truck counts and timing at every site |
| Proof needed | section 6 on two sites | section 6 on all pairs, plus balance runs |

**Recommended first step, if Andrew approves building anything:** the minimal prototype behind a development switch,
proven by section 6 before any player sees it.

## 8. Not done, on purpose

No transfer buttons, no fake delivery trucks, no stock counter shared across sites, no networking, no new vehicles,
no new save type. The brief forbids each without approval, and none would be honest before the acceptance suite runs.
