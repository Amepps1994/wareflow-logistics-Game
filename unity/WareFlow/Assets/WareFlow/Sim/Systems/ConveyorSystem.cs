using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Conveyors;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// ConveyorSystem (the original `systems/conveyorSystem.ts`): the inbound conveyors. At a dock with a conveyor no
    /// forklift unloads: the dock crew lifts each cage or pallet off the docked truck onto the boom, and it rides the
    /// line to the sorting area, where a free sort lane is found for it before it turns over the lane; it drops down that
    /// lane's chute and a sorter scans it. The belt keeps a gap between consignments and two lines take turns where they
    /// join; with every sort lane full the line backs up to the door. At the parcel hub the chute bank is a loop sorter.
    /// It also finishes fitting a conveyor once its dock is clear. Runs after the dock system.
    /// </summary>
    public static class ConveyorSystem
    {
        static PalletOnConveyor B(Pallet p) => (PalletOnConveyor)p.loc;

        static bool OnBelt(Pallet p) => p.loc is PalletOnConveyor;

        /// <summary>How full the hub's loop sorter may get with consignments going round (a share of what its run and return leg hold at the belt's gap).</summary>
        const double LOOP_ROOM = 0.7;

        /// <summary>
        /// Places on the hub's loop sorter (its run from where the return leg comes on, and the leg, at the belt's gap) the
        /// line from the doors always leaves empty, whatever is on the loop and whether it has a chute to go to.
        /// </summary>
        const int RING_SPARE = 2;

        /// <summary>The reservation a consignment on the belt holds on the sort lane it is heading for.</summary>
        public static string BeltClaim(string palletId) => $"belt:{palletId}";

        /// <summary>Is this slot reservation a consignment's on the conveyor (not a forklift job's)?</summary>
        public static bool IsBeltClaim(string reservedBy) => !string.IsNullOrEmpty(reservedBy) && reservedBy.StartsWith("belt:", StringComparison.Ordinal);

        /// <summary>The site's conveyor line as it stands (null without a sorting area or a conveyor).</summary>
        public static ConveyorNet SiteConveyor(GameState s, SiteLayout L) => ConveyorNetOf(L, ConveyorDocks(s.docks));

        /// <summary>Does this dock have a conveyor (working, or being fitted)? Forklifts never work its lane.</summary>
        public static bool HasConveyor(Dock d) => d?.conveyor != null;

        /// <summary>Cages and pallets on the conveyors now.</summary>
        public static List<Pallet> OnConveyors(GameState s) => s.pallets.Values.Filter(OnBelt);

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            var L = ctx.L;
            if (s.tick % 15 == 3) FinishFitting(ctx);
            var net = SiteConveyor(s, L);
            var items = s.pallets.Values.Filter(OnBelt);
            if (net == null)
            {
                if (items.Count > 0) Strand(ctx, items);
                return;
            }
            Load(ctx, net, items);
            Move(ctx, net, items);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The dock crew lifts the load onto the boom
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>How fast the crew at a conveyor door unloads: a dock checker's pace there, or the driver alone.</summary>
        public static double CrewPace(GameState s, string dockId) => StaffSystem.CheckerAt(s, dockId) != null ? StaffSystem.DoorPace(s, dockId) : 1 / CONVEYOR.noCrew;

        static void Load(SimContext ctx, ConveyorNet net, List<Pallet> items)
        {
            var s = ctx.s;
            foreach (var dockId in net.docks)
            {
                var d = s.docks[dockId];
                if (d == null || d.status == DockStatus.offline) continue;
                var t = d.truckId != null ? s.trucks[d.truckId] : null;
                if (t == null || t.direction != TruckDirection.inbound || t.assignedDock != d.id || !Helpers.IsDockedStatus(t) || t.cargo.Count == 0) continue;
                if (s.time < (d.beltAt ?? 0)) continue;
                // the crew waits for the chock and the leveller (DockLock)
                if (!DockLock.Open(s, t)) continue;
                string feeder = net.feeder[dockId];
                // the end of the boom must be clear of the last one put on
                if (items.Any(p => B(p).seg == feeder && B(p).s < CONVEYOR.gap)) continue;
                // the next off is one with somewhere to go: goods only the cold room or the hazard cage takes stay on the
                // truck while that room has no position for them (Audit 10: before, they went down the chutes and stood
                // there scanned, until no chute was left for anything else and the line backed up to every door)
                int next = NextOff(ctx, t);
                if (next < 0) continue;
                string pid = t.cargo[next];
                t.cargo.RemoveAt(next);
                var pal = s.pallets[pid];
                if (pal == null) continue;
                pal.loc = new PalletOnConveyor { dockId = dockId, seg = feeder, s = 0, ps = 0, lane = null, held = 0 };
                pal.taskId = null;
                // off the reefer onto the belt: a frozen pallet's clock starts (ColdChain)
                ColdChain.Out(ctx, pal);
                items.Add(pal);
                t.lastProgressAt = s.time;
                var sh = s.shipments[t.shipmentId];
                if (sh?.type == ShipmentType.inbound) sh.picked++;
                // counted against its advice note by the dock checker at the door, or signed for unchecked (StockSystem)
                StockSystem.Received(ctx, pal, dockId);
                d.beltAt = s.time +CONVEYOR.unloadSeconds / CrewPace(s, dockId);
                var at = PointAt(net.segments[feeder], 0);
                ctx.fx.Add(new SoundEffect { id = SoundId.loadClunk, x = at.x, z = at.z });
            }
        }

        /// <summary>
        /// Positions the cold room or the hazard cage has for one more cage of goods kept there: those free, less the cages
        /// of such goods already off their trucks with no position booked yet (on the belt, in the chutes or at the repack
        /// bench; one going straight onto an order's truck needs none). Null for goods kept in the general racks or rows, and
        /// at a site with no such room (nothing is held for one).
        /// </summary>
        public static int? RoomAhead(SimContext ctx, StorageType storage)
        {
            if (storage != StorageType.cold && storage != StorageType.hazard) return null;
            var s = ctx.s;
            var L = ctx.L;
            var zone = storage == StorageType.cold ? SlotZone.cold : SlotZone.hazard;
            int capacity = 0;
            int free = 0;
            foreach (var id in L.rackSlotIds)
            {
                if (L.slots[id].zone != zone) continue;
                capacity++;
                if (Helpers.SlotFree(s, id)) free++;
            }
            if (capacity == 0) return null;
            int onTheWay = 0;
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (Data.Products.Product(p.sku).storage != storage) continue;
                if (p.loc is PalletOnConveyor) onTheWay++;
                else if (p.loc is PalletInSlot ps && L.slots[ps.slotId] is SlotDef def && (def.kind == SlotKind.sort || def.kind == SlotKind.repack))
                {
                    var k = !string.IsNullOrEmpty(p.taskId) ? s.tasks[p.taskId] : null;
                    if (k != null && (k.type == TaskType.pick || !string.IsNullOrEmpty(k.destSlot))) continue;
                    onTheWay++;
                }
            }
            return free - onTheWay;
        }

        /// <summary>
        /// Which of a docked delivery's load the crew lifts onto the boom next: the last one aboard, as always, unless its
        /// goods' cold room or hazard cage has no position for it (RoomAhead), when the next one back that has somewhere
        /// to go. -1 while nothing left aboard has (the rest stays on the truck, the cold chain unbroken, until there is room).
        /// </summary>
        public static int NextOff(SimContext ctx, Truck t)
        {
            var s = ctx.s;
            Dictionary<StorageType, int?> room = null;
            for (int k = t.cargo.Count - 1; k >= 0; k--)
            {
                var p = s.pallets[t.cargo[k]];
                if (p == null) return k;
                var storage = Data.Products.Product(p.sku).storage;
                if (storage != StorageType.cold && storage != StorageType.hazard) return k;
                room ??= new Dictionary<StorageType, int?>();
                if (!room.TryGetValue(storage, out var r)) room[storage] = r = RoomAhead(ctx, storage);
                if (r == null || r.Value > 0) return k;
            }
            return -1;
        }

        /// <summary>"The hazard cage" while a delivery at a conveyor door keeps the rest of its load aboard for want of room there (NextOff); null otherwise.</summary>
        public static string HeldFor(SimContext ctx, Truck t)
        {
            if (t.cargo.Count == 0 || NextOff(ctx, t) >= 0) return null;
            var p = ctx.s.pallets[t.cargo[t.cargo.Count - 1]];
            return p != null && Data.Products.Product(p.sku).storage == StorageType.cold ? "The cold room" : "The hazard cage";
        }

        // -------------------------------------------------------------------------------------------------------------
        // The belts run
        // -------------------------------------------------------------------------------------------------------------

        static List<Pallet> Get(Dictionary<string, List<Pallet>> bySeg, string id) => bySeg.TryGetValue(id, out var l) ? l : null;

        static void Move(SimContext ctx, ConveyorNet net, List<Pallet> items)
        {
            double dt = ctx.dt;
            double gap = CONVEYOR.gap;
            var bySeg = new Dictionary<string, List<Pallet>>();
            foreach (var p in items)
            {
                var loc = B(p);
                // a segment the line no longer has (a conveyor was fitted or taken out under it): on to the root
                if (!net.segments.ContainsKey(loc.seg))
                {
                    loc.seg = net.feeder.TryGetValue(loc.dockId, out var own) ? own : ROOT;
                    loc.s = 0;
                    loc.ps = 0;
                }
                var list = Get(bySeg, loc.seg);
                if (list != null) list.Add(p);
                else bySeg[loc.seg] = new List<Pallet> { p };
            }
            double step = CONVEYOR.speed * dt;
            // the hub's loop sorter: one at the end of the return leg waiting to come onto the run again, and how many are
            // going round (on the leg, or on the run with no chute yet) against the room it has
            bool loop = net.loopEntersAt != null;
            double entersAt = net.loopEntersAt ?? 0;
            var loopSeg = loop && net.segments.TryGetValue(LOOP, out var ls) ? ls : null;
            double rootLen = net.segments[ROOT].length;
            bool merging = false;
            bool roomOnLoop = false;
            bool ringFull = false;
            // where the line from the doors waits on a loop sorter: a hair short of the leg's gap either side of where it
            // comes on, so one waiting there never keeps one coming round from getting on
            double holdAt = entersAt - gap - 1e-6;
            if (loop && loopSeg != null)
            {
                var onLeg = Get(bySeg, LOOP) ?? new List<Pallet>();
                var onRun = Get(bySeg, ROOT) ?? new List<Pallet>();
                merging = onLeg.Any(p => B(p).s >= loopSeg.length - 1e-6);
                double places = Math.Floor((rootLen - entersAt + loopSeg.length) / gap);
                int going = onLeg.Count + onRun.Count(p => B(p).lane == null && B(p).s >= entersAt);
                roomOnLoop = going < Math.Floor(places * LOOP_ROOM);
                // The loop is a ring: the last on the run waits for room on the leg, the leg's head for a gap on the run where
                // it comes on. Filled bumper to bumper (cages with a chute ahead of them count as much as those going round)
                // nothing could move again, so the line from the doors holds its next consignment back, short of where the
                // leg comes on, while every place but RING_SPARE is taken (those already past that point included).
                int onRing = onLeg.Count + onRun.Count(p => B(p).s > entersAt - gap + 1e-6);
                ringFull = onRing >= places - RING_SPARE;
            }
            // each segment's consignments move up to the one ahead (downstream first, so it has already moved)
            foreach (var id in net.order)
            {
                var seg = net.segments[id];
                var list = Get(bySeg, id) ?? new List<Pallet>();
                list.StableSort((a, b) => B(b).s - B(a).s);
                double ahead = double.PositiveInfinity;
                var left = new List<Pallet>();
                foreach (var p in list)
                {
                    var loc = B(p);
                    loc.ps = loc.s;
                    double target = Math.Min(loc.s + step, Math.Min(ahead - gap, seg.length));
                    if (id == ROOT)
                    {
                        // (the loop sorter full: no more onto it for now)
                        if (ringFull && loc.s <= entersAt - gap + 1e-6) target = Math.Min(target, holdAt);
                        // over the sorting area it needs a lane to drop into, or it waits at the turn. At the hub it goes on round
                        // the loop sorter while the loop has room, and takes the first free chute it comes to; with no lane and no
                        // room it waits short of where the return leg comes on (waiting at the turn, inside the leg's gap, it kept
                        // the loop from moving at all until a lane came free, and the lane went to it rather than to one going round)
                        double decide = loop ? holdAt : net.decideAt;
                        if (loc.lane == null && target >= decide)
                        {
                            loc.lane = ClaimLane(ctx, net, p.id, loc.s >= net.decideAt ? loc.s : double.NegativeInfinity);
                            if (loc.lane == null && !(loop && (loc.s > decide + 1e-6 || roomOnLoop))) target = Math.Min(target, decide);
                        }
                        // the line from the doors gives way to a consignment coming round onto the run (the one already waiting at
                        // the edge of the leg's gap too)
                        if (loop && merging && loc.s <= entersAt - gap + 1e-6) target = Math.Min(target, holdAt);
                        double? chute = loc.lane != null && net.chutes.TryGetValue(loc.lane, out var c) ? c : (double?)null;
                        if (loc.lane != null && chute != null && target >= chute.Value)
                        {
                            if (DropInLane(ctx, p, loc.lane)) continue;
                            // its lane was taken after all: find another before going on
                            loc.lane = null;
                            target = Math.Min(target, chute.Value);
                        }
                    }
                    loc.s = Math.Max(loc.s, target);
                    ahead = loc.s;
                    left.Add(p);
                }
                bySeg[id] = left;
            }
            // where segments join, the consignment that has waited longest goes on once the next segment's start is clear
            foreach (var id in net.order)
            {
                var ins = net.inputs.TryGetValue(id, out var il) ? il : null;
                if (ins == null || ins.Count == 0) continue;
                var here = Get(bySeg, id) ?? new List<Pallet>();
                double tail = double.PositiveInfinity;
                foreach (var p in here) tail = Math.Min(tail, B(p).s);
                var waiting = new List<Pallet>();
                foreach (var inId in ins)
                {
                    var list = Get(bySeg, inId) ?? new List<Pallet>();
                    var head = list.At(0);
                    if (head != null && B(head).s >= net.segments[inId].length - 1e-6) waiting.Add(head);
                }
                if (waiting.Count == 0) continue;
                waiting.StableSort((a, b) => B(b).held - B(a).held);
                var go = tail >= gap ? waiting.Shift() : null;
                foreach (var p in waiting) B(p).held += ctx.dt;
                if (go == null) continue;
                var from = bySeg[B(go).seg];
                from.RemoveAt(from.IndexOf(go));
                var gl = B(go);
                gl.seg = id;
                gl.s = 0;
                gl.ps = 0;
                gl.held = 0;
                here.Add(go);
                bySeg[id] = here;
            }
            if (loop && loopSeg != null) GoRound(ctx, bySeg, entersAt, rootLen, loopSeg.length);
        }

        /// <summary>
        /// The hub's loop sorter: a consignment at the end of the run over the chutes with no chute goes onto the return
        /// leg once its start is clear, and one at the end of the leg comes onto the run again once the run is clear either
        /// side of where it joins (it has the right of way: the line from the doors waits for it).
        /// </summary>
        static void GoRound(SimContext ctx, Dictionary<string, List<Pallet>> bySeg, double entersAt, double rootLen, double loopLen)
        {
            double gap = CONVEYOR.gap;
            var run = Get(bySeg, ROOT) ?? new List<Pallet>();
            var leg = Get(bySeg, LOOP) ?? new List<Pallet>();
            var last = run.FindFirst(p => B(p).lane == null && B(p).s >= rootLen - 1e-6);
            double legMin = double.PositiveInfinity;
            foreach (var p in leg) legMin = Math.Min(legMin, B(p).s);
            if (last != null && legMin >= gap)
            {
                run.RemoveAt(run.IndexOf(last));
                var l = B(last);
                l.seg = LOOP;
                l.s = 0;
                l.ps = 0;
                l.held = 0;
                leg.Add(last);
            }
            var head = leg.FindFirst(p => B(p).s >= loopLen - 1e-6);
            if (head == null)
            {
                bySeg[ROOT] = run;
                bySeg[LOOP] = leg;
                return;
            }
            if (run.Any(p => Math.Abs(B(p).s - entersAt) < gap)) B(head).held += ctx.dt;
            else
            {
                leg.RemoveAt(leg.IndexOf(head));
                var h = B(head);
                h.seg = ROOT;
                h.s = entersAt;
                h.ps = entersAt;
                h.held = 0;
                run.Add(head);
            }
            bySeg[ROOT] = run;
            bySeg[LOOP] = leg;
        }

        /// <summary>
        /// The free sort lane for this consignment, reserved for it; null with every lane taken. Where the sorting area has
        /// more than one lane off the cross aisle, the one with the fewest cages waiting or on their way is chosen; within a
        /// lane, the chute that comes first along the line.
        /// </summary>
        static string ClaimLane(SimContext ctx, ConveyorNet net, string palletId, double after = double.NegativeInfinity)
        {
            var s = ctx.s;
            var L = ctx.L;
            var load = new Dictionary<string, int>();
            foreach (var id in L.sortSlotIds)
            {
                string zone = L.nodes[L.slots[id].node]?.zone ?? "sort";
                var st = s.slots[id];
                load[zone] = (load.TryGetValue(zone, out var n0) ? n0 : 0) + (st?.palletId != null || st?.reservedBy != null ? 1 : 0);
            }
            string best = null;
            double bestLoad = double.PositiveInfinity;
            double bs = double.PositiveInfinity;
            foreach (var id in L.sortSlotIds)
            {
                double chute = net.chutes.TryGetValue(id, out var c) ? c : double.PositiveInfinity;
                // (one going round can only take a chute still ahead of it)
                if (!Helpers.SlotFree(s, id) || chute <= after + 0.05) continue;
                string zone = L.nodes[L.slots[id].node]?.zone ?? "sort";
                int n = load.TryGetValue(zone, out var nz) ? nz : 0;
                if (n < bestLoad || (n == bestLoad && chute < bs))
                {
                    bestLoad = n;
                    bs = chute;
                    best = id;
                }
            }
            if (best != null) s.slots[best].reservedBy = BeltClaim(palletId);
            return best;
        }

        /// <summary>Down the chute into its sort lane, to wait there for a sorter. False when something else got there first.</summary>
        static bool DropInLane(SimContext ctx, Pallet p, string lane)
        {
            var s = ctx.s;
            var L = ctx.L;
            var st = s.slots[lane];
            if (st == null || st.palletId != null || (st.reservedBy != null && st.reservedBy != BeltClaim(p.id))) return false;
            st.reservedBy = null;
            st.palletId = p.id;
            p.loc = new PalletInSlot(lane);
            s.metrics.conveyedToday = (s.metrics.conveyedToday ?? 0) + 1;
            var def = L.slots[lane];
            if (def != null) ctx.fx.Add(new SoundEffect { id = SoundId.loadClunk, x = def.x, z = def.z });
            return true;
        }

        /// <summary>
        /// Consignments left on a conveyor the site no longer has: each goes into a free sort lane, or failing that a free
        /// staging lane, so nothing is lost on a belt that is not there.
        /// </summary>
        static void Strand(SimContext ctx, List<Pallet> items)
        {
            var s = ctx.s;
            var L = ctx.L;
            foreach (var p in items)
            {
                string free = null;
                foreach (var id in L.sortSlotIds) if (Helpers.SlotFree(s, id)) { free = id; break; }
                if (free == null)
                    foreach (var d in L.docks)
                    {
                        foreach (var id in d.stageSlots) if (Helpers.SlotFree(s, id)) { free = id; break; }
                        if (free != null) break;
                    }
                if (free == null) return;
                if (p.loc is PalletOnConveyor pc && pc.lane != null && s.slots[pc.lane]?.reservedBy == BeltClaim(p.id)) s.slots[pc.lane].reservedBy = null;
                s.slots[free].palletId = p.id;
                p.loc = new PalletInSlot(free);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Fitting
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Where a site's next conveyor goes: the dock without one nearest the sorting area (the shortest line), as long as
        /// another dock is left for the forklifts to load orders at. Null when none is.
        /// </summary>
        public static Dock ConveyorDockFor(GameState s)
        {
            // a hub's conveyors are its inbound doors in the north wall: none is fitted to a loading door
            if (Warehouse.IsHub(s)) return null;
            var free = s.docks.Values.Filter(d => d.conveyor == null);
            if (free.Count < 2) return null;
            double X(Dock d) => d.number - 1 >= 0 && d.number - 1 < DOCK_XS.Length ? DOCK_XS[d.number - 1] : 0;
            free.StableSort((a, b) =>
            {
                double c = Math.Abs(X(a) - CONVEYOR.rootX) - Math.Abs(X(b) - CONVEYOR.rootX);
                return c != 0 ? c : b.number - a.number;
            });
            return free.At(0);
        }

        /// <summary>
        /// A site that opens with its conveyors already in (a new career, a newly opened site): `count` docks nearest the
        /// sorting area get one, working at once, and the others load orders.
        /// </summary>
        public static void OpenWithConveyors(GameState s, int count)
        {
            if (Warehouse.IsHub(s)) return;
            for (int i = 0; i < count; i++)
            {
                var d = ConveyorDockFor(s);
                if (d == null) break;
                d.conveyor = DockConveyor.fitted;
                d.mode = DockMode.inbound;
                d.beltAt = s.time;
            }
            foreach (var d in s.docks.ValuesInPlace) if (d.conveyor == null && d.mode == DockMode.any) d.mode = DockMode.outbound;
        }

        /// <summary>Is a dock clear for the fitters: no truck at it or booked for it, nothing staged in its lanes, no forklift work there?</summary>
        public static bool DockClear(SimContext ctx, Dock d)
        {
            var s = ctx.s;
            var L = ctx.L;
            if (d.truckId != null || d.queue.Count > 0) return false;
            var def = L.docks.FindFirst(k => k.id == d.id);
            if (def != null && def.stageSlots.Any(id => s.slots[id]?.palletId != null || s.slots[id]?.reservedBy != null)) return false;
            if (s.tasks.Some(k => k.dockId == d.id || (k.destSlot != null && def != null && def.stageSlots.Contains(k.destSlot)))) return false;
            return !s.shipments.Some(sh => sh.type == ShipmentType.outbound && sh.plannedDock == d.id &&
                (sh.status == ShipmentStatus.orderConfirmed || sh.status == ShipmentStatus.picked || sh.status == ShipmentStatus.loading));
        }

        /// <summary>Start fitting a conveyor to a dock: no new trucks or orders go there, and orders planned there that have nothing staged yet move to another door.</summary>
        public static void StartFitting(SimContext ctx, Dock d, Func<string, string> choose)
        {
            var s = ctx.s;
            var L = ctx.L;
            d.conveyor = DockConveyor.fitting;
            var def = L.docks.FindFirst(k => k.id == d.id);
            foreach (var sh in s.shipments.Values)
            {
                if (sh.type != ShipmentType.outbound || sh.plannedDock != d.id || sh.truckId == d.truckId) continue;
                if (sh.status != ShipmentStatus.orderConfirmed && sh.status != ShipmentStatus.picked) continue;
                bool staged = sh.palletIds.Any(id =>
                {
                    var p = s.pallets[id];
                    return p?.loc is PalletInSlot ps && def != null && def.stageSlots.Contains(ps.slotId);
                });
                bool busy = s.tasks.Some(k => k.shipmentId == sh.id && k.status == TaskStatus.active);
                if (staged || busy) continue;
                // picks still to come go to the new door's staging lane
                sh.plannedDock = choose(sh.id);
            }
        }

        static void FinishFitting(SimContext ctx)
        {
            var s = ctx.s;
            if (!ctx.L.sortingArea) return;
            foreach (var d in s.docks.Values) if (d.conveyor == DockConveyor.fitting && DockClear(ctx, d)) ConveyorIn(ctx, d);
        }

        /// <summary>The conveyor at a dock is in and working; the first one turns the site's other "any" docks over to outbound.</summary>
        public static void ConveyorIn(SimContext ctx, Dock d)
        {
            var s = ctx.s;
            bool first = !s.docks.Some(o => o.conveyor == DockConveyor.fitted);
            d.conveyor = DockConveyor.fitted;
            d.mode = DockMode.inbound;
            d.beltAt = s.time;
            // deliveries go to the conveyor now; the other doors load orders (the player can open any of them to both again)
            var turned = new List<int>();
            if (first)
            {
                foreach (var o in s.docks.ValuesInPlace)
                {
                    if (o == d || o.conveyor != null || o.mode != DockMode.any) continue;
                    o.mode = DockMode.outbound;
                    turned.Add(o.number);
                }
                turned.StableSort((a, b) => a - b);
            }
            string others = turned.Count > 0
                ? $" {(turned.Count == 1 ? "Dock" : "Docks")} {string.Join(", ", turned)} now {(turned.Count == 1 ? "takes" : "take")} outbound trucks only: set a dock to \"Inbound & outbound\" in its panel to let it take deliveries by forklift again."
                : "";
            Helpers.Notify(ctx, NotificationSeverity.success, $"Conveyor working at {DockName(d)}",
                $"Deliveries at {DockName(d)} ride the conveyor to the sorting area: the dock crew lifts each cage or pallet onto it, and no forklift is needed at the door.{others}",
                new EntityRef(EntityKind.dock, d.id));
        }

        /// <summary>"3 cages and pallets on the conveyors" for the dock panel and the Performance tab.</summary>
        public static string BeltLoadText(int n) => n > 0 ? $"{Format.Plural(n, "consignment")} on the line" : "Running empty";
    }
}
