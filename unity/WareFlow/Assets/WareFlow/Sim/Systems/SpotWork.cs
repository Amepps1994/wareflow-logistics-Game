using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Config.Peak;
using static WareFlow.Sim.Config.Vehicles;
using static WareFlow.Sim.Data.Carriers;

namespace WareFlow.Sim.Systems
{
    /// <summary>What the work booked here says of an urgent order or an add-on taken now (SpotWork.Fit). Sim times are absolute.</summary>
    public sealed class SpotFit
    {
        /// <summary>The client orders here running late now, still at the site (not those already on the road).</summary>
        public int late;
        /// <summary>When the job's going load must be loaded by, and when the door timeline has its truck done at a door.</summary>
        public double leaveBy;
        public double doorDone;
        /// <summary>Forklift moves due by then (the job's own with them), what the crew on now moves in an hour, and when they would be done.</summary>
        public double moves;
        public double movesPerHour;
        public double workDone;
    }

    /// <summary>
    /// Spot work (round 8, Config.SPOT). With it switched on (the Contracts tab), a site is offered a one-off job every so
    /// often: whether one comes in a slot of SPOT.slotMinutes, which kind, and every figure in it are hashed from the
    /// site's seed and the slot, never drawn from the game's random stream. Four kinds: a running client's urgent extra
    /// order (express, from the stock here), a few pallets more on a client's order before its truck docks, an outside
    /// firm's through load (in, and out again the same day) and its storage (kept a day or two). A job taken books its
    /// trucks at their times (the going truck of a through load or of storage SPOT.leadMinutes before it is due), and its
    /// shipments then pay, and cost when late or short, as any other work does. The stock an outside firm's job brings is
    /// a product no client here keeps, so no other order takes it, and the leftover collections leave it alone while the
    /// job runs (ContractSystem.CollectLeftovers). A site that never switches it on has nothing here: no book, no offers.
    /// </summary>
    public static class SpotWork
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        static readonly SpotKind[] KINDS = { SpotKind.urgent, SpotKind.addOn, SpotKind.through, SpotKind.storage };

        /// <summary>The slot a sim time falls in (SPOT.slotMinutes each).</summary>
        public static int SlotOf(double time) => (int)Math.Floor(Format.GameMinutes(time) / SPOT.slotMinutes);

        static double SlotStart(int slot) => slot * SPOT.slotMinutes * MIN;

        /// <summary>A number in [0, 1) hashed from the site's seed, its id, the slot and a salt: the same every time.</summary>
        public static double Roll(GameState s, int slot, int salt)
        {
            unchecked
            {
                int h = s.seed ^ 0x3c6ef372;
                foreach (char ch in s.siteId ?? "") h = h * 31 + ch;
                return WarningSystem.Roll(h, slot, salt);
            }
        }

        static int Between(double roll, int lo, int hi) => lo + Math.Min(hi - lo, (int)Math.Floor(roll * (hi - lo + 1)));

        static double Between(double roll, double lo, double hi) => lo + roll * (hi - lo);

        /// <summary>Is this o'clock in the night, when spot work pays SPOT.nightPay?</summary>
        public static bool Night(double time)
        {
            double h = Format.HourOf(time);
            return h >= SPOT.nightFrom || h < SPOT.nightTo;
        }

        static double NightPay(double time) => Night(time) ? SPOT.nightPay : 1;

        /// <summary>Can the site take spot work: one with racks to keep goods in (every site the game builds has them).</summary>
        public static bool Available(GameState s) => Layout.Site.GetLayout(s).rackSlotIds.Count > 0;

        /// <summary>Is spot work on at the site?</summary>
        public static bool On(GameState s) => s.spot?.on == true;

        /// <summary>Switch spot work on or off. Off, the offers go; the jobs taken carry on. Returns why not, or null.</summary>
        public static string Set(GameState s, bool on)
        {
            if (on && !Available(s)) return "The site has no racks to take spot work into.";
            var b = s.spot;
            if (b == null)
            {
                if (!on) return null;
                b = s.spot = new SpotBook { day = s.day };
                b.slot = SlotOf(s.time) - 1;
            }
            if (on && !b.on) b.slot = Math.Max(b.slot, SlotOf(s.time) - 1);
            b.on = on;
            if (!on) b.offers.Clear();
            return null;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The system
        // -------------------------------------------------------------------------------------------------------------

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            var b = s.spot;
            if (b == null || s.tick % 30 != 13) return;
            if (b.day != s.day)
            {
                b.day = s.day;
                b.takenToday = 0;
                b.earnedToday = 0;
            }
            // offers close at their time, or once what they ask can no longer be done (one the work booked here would make
            // late stays: it may be taken once the work is through)
            b.offers.RemoveAll(o => s.time >= o.closesAt || Unworkable(s, ctx.L, o) != null);
            if (b.on && !s.tutorial.active)
            {
                int k = SlotOf(s.time);
                if (k > b.slot && s.time >= SlotStart(k) + Roll(s, k, 9) * SPOT.slotMinutes * 0.5 * MIN)
                {
                    b.slot = k;
                    if (b.offers.Count < SPOT.maxOpen && Roll(s, k, 1) < SPOT.offerChance)
                    {
                        var o = MakeOffer(ctx, k);
                        if (o != null)
                        {
                            b.offers.Add(o);
                            Helpers.Record(ctx, NotificationSeverity.info, $"Spot work: {Title(o)}", $"{Summary(o)} Pays {Format.FmtMoney(o.pay)}. Open until {Format.ClockString(o.closesAt)}.", null, NotificationLink.contracts);
                        }
                    }
                }
            }
            foreach (var j in b.jobs)
            {
                if (j.doneAt != null) continue;
                if ((j.kind == SpotKind.through || j.kind == SpotKind.storage) && j.outId == null && s.time >= j.outAt - SPOT.leadMinutes * MIN) BookOut(ctx, j);
                Finish(ctx, b, j);
            }
            // the last few finished stay listed
            int done = 0;
            for (int i = b.jobs.Count - 1; i >= 0; i--)
                if (b.jobs[i].doneAt != null && ++done > SPOT.keepDone) b.jobs.RemoveAt(i);
        }

        /// <summary>The products of the outside firms' jobs still running here: the leftover collections leave them be.</summary>
        public static HashSet<string> HeldSkus(GameState s)
        {
            var o = new HashSet<string>();
            if (s.spot == null) return o;
            foreach (var j in s.spot.jobs)
                if (j.doneAt == null && (j.kind == SpotKind.through || j.kind == SpotKind.storage)) o.Add(j.sku);
            return o;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Offers
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// An offer of this kind now, put on the board whatever the slot's hash says (developer tools, the batch pictures and
        /// the tests); null when none of that kind can be made now. Spot work is switched on for it.
        /// </summary>
        public static SpotOffer ForceOffer(SimContext ctx, SpotKind kind)
        {
            var s = ctx.s;
            Set(s, true);
            int k = SlotOf(s.time);
            var o = kind == SpotKind.urgent ? Urgent(ctx, k) : kind == SpotKind.addOn ? AddOn(ctx, k) : Outside(ctx, k, kind);
            if (o == null) return null;
            // its own id, so it never meets the slot's own offer
            o.id = $"SPOT-{k}-{(int)kind}";
            s.spot.offers.RemoveAll(x => x.id == o.id);
            s.spot.offers.Add(o);
            return o;
        }

        /// <summary>The offer of slot `k`: its kind hashed (the next kind that can be made now, if that one cannot), or none.</summary>
        static SpotOffer MakeOffer(SimContext ctx, int k)
        {
            var s = ctx.s;
            double r = Roll(s, k, 2);
            int first = KINDS.Length - 1;
            double acc = 0;
            for (int i = 0; i < KINDS.Length; i++)
            {
                acc += SPOT.kindWeights[i];
                if (r < acc)
                {
                    first = i;
                    break;
                }
            }
            for (int n = 0; n < KINDS.Length; n++)
            {
                var kind = KINDS[(first + n) % KINDS.Length];
                var o = kind == SpotKind.urgent ? Urgent(ctx, k) : kind == SpotKind.addOn ? AddOn(ctx, k) : Outside(ctx, k, kind);
                if (o != null) return o;
            }
            return null;
        }

        /// <summary>Free pallets of a product in storage: in the racks, less those reserved for orders.</summary>
        static int Free(OrderedMap<InventoryEntry> inv, string sku)
        {
            var e = inv[sku];
            return e != null ? Math.Max(0, e.pallets - e.reserved) : 0;
        }

        /// <summary>The running clients here, in their order on the books.</summary>
        static List<Contract> Clients(GameState s) => s.contracts.active.Values.Filter(c => c.status == ContractStatus.active);

        /// <summary>A destination of the client's (or anywhere, for an outside firm), never this site's own town; hashed.</summary>
        static Destination DestinationFor(GameState s, List<string> places, double roll)
        {
            var own = Sites.SiteDef(s.siteId);
            bool NotHere(Destination d) => d.place != own.@short && d.customer != own.name && d.place != own.name;
            var listed = places != null ? DESTINATIONS.Filter(d => places.Contains(d.place) && NotHere(d)) : new List<Destination>();
            var pool = listed.Count > 0 ? listed : DESTINATIONS.Filter(NotHere);
            return pool[Math.Min(pool.Count - 1, (int)Math.Floor(roll * pool.Count))];
        }

        static SpotOffer Urgent(SimContext ctx, int k)
        {
            var s = ctx.s;
            var inv = Helpers.ComputeInventory(s, ctx.L);
            var cands = new List<(Contract c, string sku)>();
            foreach (var c in Clients(s))
                foreach (var sku in c.skus)
                    if (Products.FreightOf(sku) == Freight.goods && Free(inv, sku) >= SPOT.urgentPallets[0]) cands.Add((c, sku));
            if (cands.Count == 0) return null;
            var (pc, psku) = cands[Math.Min(cands.Count - 1, (int)Math.Floor(Roll(s, k, 3) * cands.Count))];
            int pallets = Math.Min(Free(inv, psku), Between(Roll(s, k, 4), SPOT.urgentPallets[0], SPOT.urgentPallets[1]));
            double due = s.time + Between(Roll(s, k, 5), SPOT.urgentDueMinutes[0], SPOT.urgentDueMinutes[1]) * MIN;
            var dest = DestinationFor(s, pc.destinations, Roll(s, k, 6));
            var b = ScheduleSystem.ContractBooking(pc);
            double pay = JsMath.Round(pallets * b.rateOut * ECONOMY.expressMult * ResearchSystem.PriorityPayFactor(s, Priority.express) * PeakPay(s.day) * SPOT.urgentPay * NightPay(due));
            return new SpotOffer
            {
                id = $"SPOT-{k}",
                kind = SpotKind.urgent,
                customer = pc.client,
                contractId = pc.id,
                destination = dest.place,
                sku = psku,
                pallets = pallets,
                payOut = pay,
                pay = pay,
                opensAt = s.time,
                closesAt = due - SPOT.urgentCloseBefore * MIN,
                inAt = due,
                outAt = due,
                night = Night(due),
            };
        }

        /// <summary>Can a client's order still take more pallets: one of its own orders with nothing aboard yet, its leave-by time far enough off, with room on its truck.</summary>
        public static string AddOnRefusal(GameState s, Shipment sh, int pallets = 1)
        {
            if (sh == null) return "The order has gone.";
            if (sh.type != ShipmentType.outbound || sh.collection || sh.spot != null || string.IsNullOrEmpty(sh.contractId)) return "Only a client's own order can take more.";
            if (sh.status != ShipmentStatus.orderConfirmed && sh.status != ShipmentStatus.picked) return $"{sh.id} is loading: too late to add to it.";
            if (sh.priority == Priority.rush) return $"{sh.id} is a rush order: nothing more goes on it.";
            var t = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
            if (t == null) return $"{sh.id} has no truck.";
            // nothing aboard yet: its truck on its way, in the yard or at its door waiting for its load
            if (sh.loaded > 0 || t.status == TruckStatus.loading || t.status == TruckStatus.leaving || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed)
                return $"{sh.id} is loading: too late to add to it.";
            if (Helpers.LeaveBy(sh) - s.time < SPOT.addOnLeaveMinutes * MIN) return $"{sh.id} leaves too soon to take more.";
            if (sh.totalPallets + pallets > t.capacity) return $"{sh.id}'s truck has no room for {Format.Plural(pallets, "more pallet")}.";
            return null;
        }

        static SpotOffer AddOn(SimContext ctx, int k)
        {
            var s = ctx.s;
            var inv = Helpers.ComputeInventory(s, ctx.L);
            Shipment best = null;
            string bestSku = null;
            double bestRoll = 2;
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (AddOnRefusal(s, sh) != null) continue;
                // time for the offer to stay open its while and still be in time
                if (Helpers.LeaveBy(sh) - s.time < (SPOT.addOnLeaveMinutes + 10) * MIN) continue;
                var c = s.contracts.active[sh.contractId];
                if (c == null || c.status != ContractStatus.active) continue;
                // a product already on the order first, else another of the client's in stock
                string sku = null;
                foreach (var l in sh.lines) if (sku == null && Free(inv, l.sku) >= 1 && Products.FreightOf(l.sku) == Freight.goods) sku = l.sku;
                if (sku == null) foreach (var k2 in c.skus) if (sku == null && Free(inv, k2) >= 1 && Products.FreightOf(k2) == Freight.goods) sku = k2;
                if (sku == null) continue;
                double r = Hash(s, k, sh.id);
                if (r < bestRoll)
                {
                    bestRoll = r;
                    best = sh;
                    bestSku = sku;
                }
            }
            if (best == null) return null;
            var t = s.trucks[best.truckId];
            int pallets = Math.Min(Math.Min(Free(inv, bestSku), t.capacity - best.totalPallets), Between(Roll(s, k, 4), SPOT.addOnPallets[0], SPOT.addOnPallets[1]));
            if (pallets < 1) return null;
            var b = ScheduleSystem.ContractBooking(s.contracts.active[best.contractId]);
            double prio = best.priority == Priority.express ? ECONOMY.expressMult * ResearchSystem.PriorityPayFactor(s, Priority.express) : 1;
            double leave = Helpers.LeaveBy(best);
            double pay = JsMath.Round(pallets * b.rateOut * prio * PeakPay(s.day) * SPOT.addOnPay * NightPay(leave));
            return new SpotOffer
            {
                id = $"SPOT-{k}",
                kind = SpotKind.addOn,
                customer = best.customer,
                contractId = best.contractId,
                destination = best.destination,
                sku = bestSku,
                pallets = pallets,
                shipmentId = best.id,
                payOut = pay,
                pay = pay,
                opensAt = s.time,
                closesAt = Math.Min(s.time + SPOT.addOnOpenMinutes * MIN, leave - SPOT.addOnLeaveMinutes * MIN),
                inAt = leave,
                outAt = leave,
                night = Night(leave),
            };
        }

        static double Hash(GameState s, int k, string id)
        {
            unchecked
            {
                int h = s.seed ^ 0x2545f491;
                foreach (char ch in id ?? "") h = h * 31 + ch;
                return WarningSystem.Roll(h, k, 17);
            }
        }

        /// <summary>
        /// Rack positions free for `sku` (empty and of its kind), less the pallets on their way in to positions of that kind
        /// (deliveries not yet put away): what an outside firm's load could have.
        /// </summary>
        public static int Room(GameState s, SiteLayout L, string sku)
        {
            int free = 0;
            foreach (var id in L.rackSlotIds) if (Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], sku)) free++;
            var st = Products.Product(sku).storage;
            int coming = 0;
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (sh.type != ShipmentType.inbound || sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) continue;
                int left = Math.Max(0, sh.totalPallets - sh.loaded);
                int same = 0;
                foreach (var l in sh.lines) if (Products.Product(l.sku).storage == st) same += l.pallets;
                coming += Math.Min(left, same);
            }
            return free - coming;
        }

        /// <summary>The biggest load a truck the site takes carries.</summary>
        static int BiggestLoad(GameState s)
        {
            int most = 0;
            foreach (var k in Warehouse.SiteTrucks(s)) most = Math.Max(most, TRUCK_SPECS[k].capacity[1]);
            return most;
        }

        /// <summary>The smallest truck the site takes that carries `pallets` (else its biggest).</summary>
        static TruckKind TruckFor(GameState s, int pallets)
        {
            TruckKind? best = null;
            TruckKind biggest = TruckKind.van;
            int most = -1;
            foreach (var k in Warehouse.SiteTrucks(s))
            {
                int cap = TRUCK_SPECS[k].capacity[1];
                if (cap > most)
                {
                    most = cap;
                    biggest = k;
                }
                if (cap >= pallets && (best == null || cap < TRUCK_SPECS[best.Value].capacity[1])) best = k;
            }
            return best ?? biggest;
        }

        /// <summary>The goods an outside firm's load can be here: storable, kept by no client here, no running job and no open offer.</summary>
        public static List<string> OutsideProducts(GameState s)
        {
            var held = HeldSkus(s);
            // nor one an open offer already names: two firms' loads of it would share its pallets
            if (s.spot != null) foreach (var x in s.spot.offers) if (x.kind == SpotKind.through || x.kind == SpotKind.storage) held.Add(x.sku);
            var o = new List<string>();
            foreach (var sku in SPOT.products)
            {
                var pr = Products.Product(sku);
                if (s.activeSkus.Contains(sku) || held.Contains(sku)) continue;
                if (pr.storage == StorageType.cold && !Sites.EffectiveFixtures(s).coldRoom) continue;
                if (pr.storage == StorageType.hazard) continue;
                o.Add(sku);
            }
            return o;
        }

        /// <summary>An outside firm's through load or storage: its product, pallets, times and pay; null when the racks have no room for one.</summary>
        static SpotOffer Outside(SimContext ctx, int k, SpotKind kind)
        {
            var s = ctx.s;
            var skus = OutsideProducts(s);
            if (skus.Count == 0) return null;
            string sku = skus[Math.Min(skus.Count - 1, (int)Math.Floor(Roll(s, k, 3) * skus.Count))];
            var range = kind == SpotKind.through ? SPOT.throughPallets : SPOT.storagePallets;
            int pallets = Between(Roll(s, k, 4), range[0], range[1]);
            // (a site that takes only vans has loads of a van's size)
            int most = BiggestLoad(s);
            pallets = Math.Min(pallets, Math.Min(most, Room(s, ctx.L, sku) - SPOT.roomMargin));
            if (pallets < Math.Min(range[0], most)) return null;
            double inAt = s.time + Between(Roll(s, k, 5), SPOT.throughInMinutes[0], SPOT.throughInMinutes[1]) * MIN;
            double outAt;
            int days = 0;
            if (kind == SpotKind.through) outAt = inAt + Between(Roll(s, k, 6), SPOT.throughStayMinutes[0], SPOT.throughStayMinutes[1]) * MIN;
            else
            {
                days = Between(Roll(s, k, 6), SPOT.storageDays[0], SPOT.storageDays[1]);
                double hour = Between(Roll(s, k, 7), SPOT.storageCollectHours[0], SPOT.storageCollectHours[1]);
                outAt = WarningSystem.TimeAt(Format.DayOf(inAt) + days, JsMath.Round(hour * 4) / 4);
            }
            var dest = DestinationFor(s, null, Roll(s, k, 8));
            var pr = Products.Product(sku);
            var sup = SUPPLIERS.TryGetValue(pr.category, out var list) && list.Length > 0 ? list : new[] { "Generic Supply" };
            string origin = sup[Math.Min(sup.Length - 1, (int)Math.Floor(Roll(s, k, 10) * sup.Length))];
            var spot = ScheduleSystem.SpotBooking(s);
            double factor = kind == SpotKind.through ? SPOT.throughPay : SPOT.storagePay;
            double payIn = JsMath.Round(pallets * spot.rateIn * factor * PeakPay(Format.DayOf(inAt)) * NightPay(inAt));
            double payOut = JsMath.Round(pallets * spot.rateOut * factor * PeakPay(Format.DayOf(outAt)) * NightPay(outAt) + (kind == SpotKind.storage ? pallets * SPOT.storagePerPalletDay * days : 0));
            return new SpotOffer
            {
                id = $"SPOT-{k}",
                kind = kind,
                customer = dest.customer,
                destination = dest.place,
                origin = origin,
                sku = sku,
                pallets = pallets,
                payIn = payIn,
                payOut = payOut,
                pay = payIn + payOut,
                opensAt = s.time,
                closesAt = Math.Min(s.time + SPOT.openMinutes * MIN, inAt - 20 * MIN),
                inAt = inAt,
                outAt = outAt,
                days = days,
                night = Night(inAt) || Night(outAt),
            };
        }

        // -------------------------------------------------------------------------------------------------------------
        // In time? (audit 2.10)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// How the work booked here meets an urgent order or an add-on taken now: the client orders already running late,
        /// when the door timeline (DoorTimeline, the Dock schedule's forecast) has the job's truck done at a door against its
        /// leave-by time, and the forklift moves due by then against what the crew on now moves in an hour (the capacity
        /// forecast's model: WORKLOAD.movesPerHour). Null for the other kinds. Pure.
        /// </summary>
        public static SpotFit Fit(GameState s, SiteLayout L, SpotOffer o)
        {
            if (o == null || (o.kind != SpotKind.urgent && o.kind != SpotKind.addOn)) return null;
            var f = new SpotFit();
            foreach (var sh in s.shipments.ValuesInPlace)
                if (sh.type == ShipmentType.outbound && !sh.collection && sh.overflow == null && !Describe.OnItsWay(s, sh) && Describe.RunningLate(s, sh)) f.late++;
            var k = DoorTimeline.TIMELINE.doorScale;
            double outScale = DockQueue.DOOR_QUEUE.outScale;
            if (o.kind == SpotKind.urgent)
            {
                // the order BookUrgent would book: its truck due at the job's time, express
                var c = s.contracts.active[o.contractId];
                if (c == null) return null;
                var b = ScheduleSystem.ContractBooking(c);
                double eta = Math.Max(s.time, o.inAt);
                double window = b.loadWindow * STANDARD.expressWindow + ScheduleSystem.LoadAllowance(o.pallets);
                f.leaveBy = eta + Format.SimSecondsFromGameMinutes(window) + DockLock.BookedIn + DockLock.BookedOut - EXIT_ALLOWANCE;
                var tl = DoorTimeline.Play(s, null, null, new List<TimelineExtra> { new TimelineExtra { id = "spot", direction = TruckDirection.outbound, arrive = eta, pallets = o.pallets } });
                var e = tl.Of("spot");
                f.doorDone = e == null || !Js.Finite(e.start) ? double.PositiveInfinity : e.start + (WORKLOAD.dockBase + o.pallets * WORKLOAD.dockPerPallet) * outScale * k * MIN;
            }
            else
            {
                var sh = s.shipments[o.shipmentId];
                var t = sh != null && !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
                if (t == null) return null;
                f.leaveBy = Helpers.LeaveBy(sh);
                var e = DoorTimeline.Play(s).Of(t.id);
                double start = e == null ? s.time : e.start;
                f.doorDone = !Js.Finite(start) ? double.PositiveInfinity : start + (Appointments.DoorMinutes(s, t) + o.pallets * WORKLOAD.dockPerPallet * outScale) * k * MIN;
            }
            // the forklifts: picks and loads of the orders due by then, the deliveries at the doors, and the job's own
            double moves = 2.0 * o.pallets;
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled || sh.status == ShipmentStatus.inTransit) continue;
                if (sh.type == ShipmentType.outbound)
                {
                    if (sh.collection || !sh.released || Helpers.LeaveBy(sh) > f.leaveBy) continue;
                    moves += Math.Max(0, sh.totalPallets - sh.picked - sh.@short) + Math.Max(0, sh.totalPallets - sh.loaded - sh.@short);
                }
                else
                {
                    var t = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
                    if (t != null && Helpers.IsDockedStatus(t)) moves += 2.0 * t.cargo.Count;
                }
            }
            var sup = CapacityForecast.SupplyOf(s);
            int crew = sup.crew[Config.Staff.ShiftAt(s.time)];
            f.movesPerHour = crew > 0 ? WORKLOAD.movesPerHour * JsMath.Pow(crew, WORKLOAD.fleetExponent) * sup.speed : 0;
            f.moves = moves;
            f.workDone = f.movesPerHour > 0 ? s.time + moves / f.movesPerHour * 60 * MIN : double.PositiveInfinity;
            return f;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Taking and turning down
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Why an offer could not be taken now; null when it could.</summary>
        public static string Refusal(SimContext ctx, SpotOffer o) => Refusal(ctx.s, ctx.L, o);

        /// <summary>
        /// Why an offer could not be taken now; null when it could: what it asks can no longer be done (Unworkable), or,
        /// for an urgent order or an add-on, the work booked here says it would not be done in time (InTimeRefusal).
        /// </summary>
        public static string Refusal(GameState s, SiteLayout L, SpotOffer o) => Unworkable(s, L, o) ?? InTimeRefusal(s, L, o);

        /// <summary>
        /// Why an urgent order or an add-on taken now would not be done in time, from the work booked here (Fit); null when
        /// it would, and for the other kinds: SPOT.lateOrders client orders here running late already, the Dock schedule's
        /// forecast with its truck not done at a door by its leave-by, or the forklifts' work due by then ending less than
        /// SPOT.workMargin before it. Before (2.9.0) only the free stock was looked at, and a player who took every offer
        /// missed about half of them, late orders costing reputation as any do. The offer stays on the board: once the work
        /// is through it may be taken.
        /// </summary>
        public static string InTimeRefusal(GameState s, SiteLayout L, SpotOffer o)
        {
            var f = Fit(s, L, o);
            if (f == null) return null;
            string what = o.kind == SpotKind.urgent ? "an urgent order" : "more on the order";
            if (f.late >= SPOT.lateOrders) return $"{Js.S(f.late)} orders here are running late already: {what} taken now would be late too.";
            if (f.doorDone > f.leaveBy) return $"The doors are booked up: its truck would not be loaded by {Format.ClockString(f.leaveBy)} (the Dock schedule's forecast).";
            if (f.workDone > f.leaveBy - Format.SimSecondsFromGameMinutes(SPOT.workMargin)) return $"The forklifts have about {Format.FmtDuration(Math.Max(1, JsMath.Round(Format.GameMinutes(f.workDone - s.time))))} of work due by {Format.ClockString(f.leaveBy)}: {what} would not be loaded in time.";
            return null;
        }

        /// <summary>Why what an offer asks can no longer be done (its client gone, its stock or room taken, its order loading); null when it can.</summary>
        public static string Unworkable(GameState s, SiteLayout L, SpotOffer o)
        {
            if (o == null) return "That offer has gone.";
            if (s.time >= o.closesAt) return "That offer has closed.";
            switch (o.kind)
            {
                case SpotKind.urgent:
                {
                    var c = s.contracts.active[o.contractId];
                    if (c == null || c.status != ContractStatus.active) return $"{o.customer} is no longer a client here.";
                    var inv = Helpers.ComputeInventory(s, L);
                    int free = Free(inv, o.sku);
                    if (free < o.pallets) return $"Only {Format.Plural(free, "pallet")} of {Products.Product(o.sku).name} free now.";
                    return null;
                }
                case SpotKind.addOn:
                {
                    var sh = s.shipments[o.shipmentId];
                    string why = AddOnRefusal(s, sh, o.pallets);
                    if (why != null) return why;
                    var inv = Helpers.ComputeInventory(s, L);
                    int free = Free(inv, o.sku);
                    if (free < o.pallets) return $"Only {Format.Plural(free, "pallet")} of {Products.Product(o.sku).name} free now.";
                    return null;
                }
                default:
                {
                    if (s.activeSkus.Contains(o.sku)) return $"A client here keeps {Products.Product(o.sku).name} now.";
                    int room = Room(s, L, o.sku) - SPOT.roomMargin;
                    if (room < o.pallets) return $"The racks have room for {Format.Plural(Math.Max(0, room), "more pallet")} of {Products.Product(o.sku).name}, not {o.pallets}.";
                    return null;
                }
            }
        }

        /// <summary>Take an open offer: book its work. Returns why not, or null.</summary>
        public static string Accept(SimContext ctx, string offerId)
        {
            var s = ctx.s;
            var b = s.spot;
            var o = b?.offers.Find(x => x.id == offerId);
            string why = Refusal(ctx, o);
            if (why != null) return why;
            var j = new SpotJob
            {
                id = o.id,
                kind = o.kind,
                customer = o.customer,
                contractId = o.contractId,
                destination = o.destination,
                origin = o.origin,
                sku = o.sku,
                pallets = o.pallets,
                payIn = o.payIn,
                payOut = o.payOut,
                pay = o.pay,
                inAt = o.inAt,
                outAt = o.outAt,
                takenAt = s.time,
            };
            switch (o.kind)
            {
                case SpotKind.urgent:
                    j.outId = BookUrgent(ctx, j);
                    break;
                case SpotKind.addOn:
                    j.outId = o.shipmentId;
                    AddTo(ctx, s.shipments[o.shipmentId], j);
                    break;
                default:
                    j.inId = BookIn(ctx, j);
                    break;
            }
            b.offers.Remove(o);
            b.jobs.Add(j);
            if (b.day != s.day)
            {
                b.day = s.day;
                b.takenToday = 0;
                b.earnedToday = 0;
            }
            b.taken++;
            b.takenToday++;
            Helpers.Record(ctx, NotificationSeverity.success, $"Spot work taken: {Title(o)}", $"{Summary(o)} Pays {Format.FmtMoney(o.pay)} as the work is done.", new EntityRef(EntityKind.shipment, j.outId ?? j.inId));
            return null;
        }

        /// <summary>Turn an offer down: it goes. Returns why not, or null.</summary>
        public static string Decline(GameState s, string offerId)
        {
            var o = s.spot?.offers.Find(x => x.id == offerId);
            if (o == null) return "That offer has gone.";
            s.spot.offers.Remove(o);
            return null;
        }

        /// <summary>A short title: "Urgent order for Northgate Retail".</summary>
        public static string Title(SpotOffer o) => Title(o.kind, o.customer);

        public static string Title(SpotKind kind, string customer) =>
            kind == SpotKind.urgent ? $"urgent order for {customer}" :
            kind == SpotKind.addOn ? $"more on {customer}'s order" :
            kind == SpotKind.through ? $"through load for {customer}" : $"storage for {customer}";

        /// <summary>What the job is, in a sentence or two.</summary>
        public static string Summary(SpotOffer o)
        {
            string goods = $"{Format.Plural(o.pallets, "pallet")} of {Products.Product(o.sku).name}";
            switch (o.kind)
            {
                case SpotKind.urgent: return $"{goods} from stock, express to {o.destination}: truck due {Format.ClockString(o.inAt)}.";
                case SpotKind.addOn: return $"{goods} more on {o.shipmentId} before it leaves by {Format.ClockString(o.outAt)}.";
                case SpotKind.through: return $"{goods} in from {o.origin} at {Format.ClockString(o.inAt)}, out to {o.destination} at {Format.ClockString(o.outAt)}.";
                default: return $"{goods} in from {o.origin} at {Format.ClockString(o.inAt)}, kept {Format.Plural(o.days, "day")}, collected for {o.destination} on day {Format.DayOf(o.outAt)} at {Format.ClockString(o.outAt)}.";
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Booking (shipments and trucks made here, with the game's random stream left as it was)
        // -------------------------------------------------------------------------------------------------------------

        static double JobRoll(GameState s, string id, int salt)
        {
            unchecked
            {
                int h = s.seed ^ (salt * (int)0x9e3779b1u) ^ 0x1f83d9ab;
                foreach (char ch in id ?? "") h = h * 31 + ch;
                return WarningSystem.Roll(h, 8, salt);
            }
        }

        static string Plate(GameState s, string id)
        {
            const string L = "ABCDEFGHJKLMNPRSTUVWXYZ";
            char C(int salt) => L[(int)Math.Floor(JobRoll(s, id, salt) * L.Length)];
            return $"{C(11)}{C(12)}{C(13)}-{1000 + (int)Math.Floor(JobRoll(s, id, 14) * 9000)}";
        }

        static Carrier CarrierFor(GameState s, string id, bool inbound)
        {
            if (!inbound && JobRoll(s, id, 21) < 0.45) return Carriers.Carrier("wareflow");
            var pool = CARRIERS.Filter(c => c.id != "wareflow");
            return pool[Math.Min(pool.Count - 1, (int)Math.Floor(JobRoll(s, id, 22) * pool.Count))];
        }

        static Truck MakeTruck(GameState s, Shipment sh, string key, TruckKind kind, TruckDirection dir, double eta, string origin, string destination)
        {
            int side = JobRoll(s, key, 1) < 0.5 ? -1 : 1;
            var t = Factories.CreateTruck(s, new TruckInit
            {
                carrierId = sh.carrierId,
                driver = DRIVERS[(int)Math.Floor(JobRoll(s, key, 2) * DRIVERS.Length)],
                plate = Plate(s, key),
                kind = kind,
                direction = dir,
                shipmentId = sh.id,
                origin = origin,
                destination = destination,
                eta = eta,
                spawnAt = Math.Max(s.time, eta - (side < 0 ? ScheduleSystem.ROAD_TRAVEL_west : ScheduleSystem.ROAD_TRAVEL_east)),
                deadline = sh.deadline,
                fromSide = side,
                exitSide = JobRoll(s, key, 3) < 0.5 ? -1 : 1,
                pts = new List<Vec2> { new Vec2(0, 0) },
            });
            t.capacity = Math.Max(TRUCK_SPECS[kind].capacity[1], sh.totalPallets);
            t.condition = 70 + Math.Floor(JobRoll(s, key, 4) * 30);
            t.livery = JobRoll(s, key, 5);
            sh.truckId = t.id;
            return t;
        }

        /// <summary>A client's urgent order: an express order of the job's pallets, its truck due at the job's time.</summary>
        static string BookUrgent(SimContext ctx, SpotJob j)
        {
            var s = ctx.s;
            int saved = s.rng;
            var c = s.contracts.active[j.contractId];
            var b = ScheduleSystem.ContractBooking(c);
            var dest = DESTINATIONS.FindFirst(d => d.place == j.destination);
            double transit = Format.SimSecondsFromGameMinutes(dest?.transit ?? 50);
            double eta = Math.Max(s.time, j.outAt);
            double window = b.loadWindow * STANDARD.expressWindow + ScheduleSystem.LoadAllowance(j.pallets);
            double deadline = eta + Format.SimSecondsFromGameMinutes(window) + transit + DockLock.BookedIn + DockLock.BookedOut;
            var sh = Factories.CreateShipment(s, new ShipmentInit
            {
                type = ShipmentType.outbound,
                carrierId = CarrierFor(s, j.id, false).id,
                customer = c.client,
                origin = s.siteName,
                destination = j.destination,
                lines = new List<ShipmentLine> { new ShipmentLine(j.sku, j.pallets) },
                eta = eta,
                deadline = deadline,
                priority = Priority.express,
                revenue = j.payOut,
                penalty = JsMath.Round(j.payOut * ECONOMY.latePenaltyShare * DIFFICULTY.Of(s.progress).penalties),
                transitTime = transit,
            });
            sh.contractId = c.id;
            sh.spot = j.id;
            MakeTruck(s, sh, j.id + "/out", TruckFor(s, j.pallets), TruckDirection.outbound, eta, s.siteName, j.destination);
            s.rng = saved;
            ShipmentSystem.ReleaseOutbound(ctx, sh);
            return sh.id;
        }

        /// <summary>An add-on: the job's pallets go on the client's order, which is paid the more and allocated again.</summary>
        static void AddTo(SimContext ctx, Shipment sh, SpotJob j)
        {
            var s = ctx.s;
            var line = sh.lines.FindFirst(l => l.sku == j.sku);
            if (line != null) line.pallets += j.pallets;
            else sh.lines.Add(new ShipmentLine(j.sku, j.pallets));
            sh.totalPallets += j.pallets;
            // picked already: it has picking to do again
            if (sh.status == ShipmentStatus.picked)
            {
                sh.status = ShipmentStatus.orderConfirmed;
                sh.steps.picked = null;
            }
            sh.revenue += j.payOut;
            sh.penalty += JsMath.Round(j.payOut * ECONOMY.latePenaltyShare * DIFFICULTY.Of(s.progress).penalties);
            ShipmentSystem.Allocate(ctx, sh);
        }

        /// <summary>An outside firm's load coming in: a delivery of the job's pallets due at its time.</summary>
        static string BookIn(SimContext ctx, SpotJob j)
        {
            var s = ctx.s;
            int saved = s.rng;
            var spot = ScheduleSystem.SpotBooking(s);
            double eta = Math.Max(s.time + 15 * MIN, j.inAt);
            double deadline = eta + Format.SimSecondsFromGameMinutes(spot.unloadWindow + ScheduleSystem.LoadAllowance(j.pallets)) + DockLock.BookedIn;
            var sh = Factories.CreateShipment(s, new ShipmentInit
            {
                type = ShipmentType.inbound,
                carrierId = CarrierFor(s, j.id, true).id,
                customer = j.customer,
                origin = j.origin,
                destination = s.siteName,
                lines = new List<ShipmentLine> { new ShipmentLine(j.sku, j.pallets) },
                eta = eta,
                deadline = deadline,
                priority = Priority.standard,
                revenue = j.payIn,
                penalty = JsMath.Round(j.payIn * 0.35 * DIFFICULTY.Of(s.progress).penalties),
                transitTime = 0,
            });
            sh.spot = j.id;
            // the firm's own paperwork came with the job: the delivery is expected at the gate
            sh.steps.confirmed = s.time;
            sh.steps.recorded = s.time;
            sh.steps.transit = s.time;
            var t = MakeTruck(s, sh, j.id + "/in", TruckFor(s, j.pallets), TruckDirection.inbound, eta, j.origin, s.siteName);
            var made = new List<Pallet>();
            for (int i = 0; i < j.pallets; i++)
            {
                var p = Factories.CreatePallet(s, j.sku, new PalletOnTruck(t.id));
                p.shipmentId = sh.id;
                t.cargo.Add(p.id);
                sh.palletIds.Add(p.id);
                made.Add(p);
            }
            t.capacity = Math.Max(t.capacity, t.cargo.Count);
            s.rng = saved;
            foreach (var p in made) p.variant = JobRoll(s, p.id, 6);
            return sh.id;
        }

        /// <summary>An outside firm's load going: an order for the job's pallets to its customer, due at its time.</summary>
        static void BookOut(SimContext ctx, SpotJob j)
        {
            var s = ctx.s;
            int saved = s.rng;
            var spot = ScheduleSystem.SpotBooking(s);
            var dest = DESTINATIONS.FindFirst(d => d.place == j.destination);
            double transit = Format.SimSecondsFromGameMinutes(dest?.transit ?? 50);
            double eta = Math.Max(s.time, j.outAt);
            double deadline = eta + Format.SimSecondsFromGameMinutes(spot.loadWindow + ScheduleSystem.LoadAllowance(j.pallets)) + transit + DockLock.BookedIn + DockLock.BookedOut;
            var sh = Factories.CreateShipment(s, new ShipmentInit
            {
                type = ShipmentType.outbound,
                carrierId = CarrierFor(s, j.id, false).id,
                customer = j.customer,
                origin = s.siteName,
                destination = j.destination,
                lines = new List<ShipmentLine> { new ShipmentLine(j.sku, j.pallets) },
                eta = eta,
                deadline = deadline,
                priority = Priority.standard,
                revenue = j.payOut,
                penalty = JsMath.Round(j.payOut * ECONOMY.latePenaltyShare * DIFFICULTY.Of(s.progress).penalties),
                transitTime = transit,
            });
            sh.spot = j.id;
            MakeTruck(s, sh, j.id + "/out", TruckFor(s, j.pallets), TruckDirection.outbound, eta, s.siteName, j.destination);
            s.rng = saved;
            j.outId = sh.id;
            ShipmentSystem.ReleaseOutbound(ctx, sh);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Finishing
        // -------------------------------------------------------------------------------------------------------------

        static bool Over(Shipment sh) => sh == null || sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled;

        /// <summary>A shipment that went late, short or not at all.</summary>
        static bool Missed(Shipment sh) =>
            sh == null || sh.late || sh.status == ShipmentStatus.cancelled ||
            (sh.status == ShipmentStatus.delivered && (sh.type == ShipmentType.outbound ? sh.loaded : sh.picked) < sh.totalPallets);

        /// <summary>
        /// Settle a job's shipments as they finish: its arriving load once it is unloaded or sent away (kept on the job, as a
        /// stored load's delivery leaves the books long before its collection), then the job once its going load is done:
        /// what it earned (paid less penalties and claims), and whether any of it went late or short.
        /// </summary>
        static void Finish(SimContext ctx, SpotBook b, SpotJob j)
        {
            var s = ctx.s;
            bool outside = j.kind == SpotKind.through || j.kind == SpotKind.storage;
            if (outside && j.inEarned == null)
            {
                var shIn = j.inId != null ? s.shipments[j.inId] : null;
                if (shIn != null && !Over(shIn)) return;
                j.inEarned = shIn != null ? shIn.revenueEarned - shIn.penaltyCharged : 0;
                if (Missed(shIn)) j.missed = true;
                // a delivery sent away or never unloaded: nothing will go out, and the going truck is not booked
                if ((shIn == null || shIn.status == ShipmentStatus.cancelled) && j.outId == null)
                {
                    Close(ctx, b, j, j.inEarned.Value);
                    return;
                }
            }
            if (j.outId == null) return;
            var shOut = s.shipments[j.outId];
            if (shOut != null && !Over(shOut)) return;
            double earned;
            if (j.kind == SpotKind.addOn)
            {
                // its share of what the order brought in, as the order went
                if (shOut == null || shOut.status == ShipmentStatus.cancelled) earned = 0;
                else
                {
                    double fraction = shOut.totalPallets > 0 ? (double)shOut.loaded / shOut.totalPallets : 1;
                    earned = j.payOut * fraction * (shOut.late ? 1 - ECONOMY.latePenaltyShare : 1);
                }
            }
            else earned = (j.inEarned ?? 0) + (shOut != null ? shOut.revenueEarned - shOut.penaltyCharged : 0);
            if (Missed(shOut)) j.missed = true;
            Close(ctx, b, j, earned);
        }

        static void Close(SimContext ctx, SpotBook b, SpotJob j, double earned)
        {
            j.doneAt = ctx.s.time;
            j.earned = JsMath.Round(earned);
            bool missed = j.missed == true;
            b.done++;
            if (missed) b.missed++;
            b.earned += j.earned.Value;
            b.earnedToday += j.earned.Value;
            if (missed)
                Helpers.Notify(ctx, NotificationSeverity.warning, $"Spot work missed: {Title(j.kind, j.customer)}", $"It went late or short: {Format.FmtMoney(j.earned.Value)} of the {Format.FmtMoney(j.pay)} it could have paid.", null, false, NotificationLink.contracts);
            else Helpers.Record(ctx, NotificationSeverity.success, $"Spot work done: {Title(j.kind, j.customer)}", $"On time and in full: {Format.FmtMoney(j.earned.Value)}.", null, NotificationLink.contracts);
        }
    }
}