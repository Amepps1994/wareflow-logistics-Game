using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim
{
    /// <summary>World position of a pallet for rendering and camera focus.</summary>
    public struct WorldPos
    {
        public double x, y, z, heading;
        public bool visible;
    }

    public struct StorageCount
    {
        public int used, capacity, reserved;
    }

    /// <summary>Shared simulation helpers (the original `simulation/helpers.ts`): inventory views, slot search, money and notifications.</summary>
    public static class Helpers
    {
        public static TruckSpec SpecOf(Truck t) => Vehicles.TRUCK_SPECS[t.kind];

        /// <summary>
        /// Is the truck driving backwards: reversing onto a door, or backing up along its own route to let another truck
        /// by (YardRightOfWay)? What the game shows and plays for a reversing truck (lamps, alarm, the driver's mirrors)
        /// goes by this.
        /// </summary>
        public static bool IsReversing(Truck t) => t.motion != null && (t.motion.reverse || t.backTo != null);

        // -------------------------------------------------------------------------------------------------------------
        // Inventory
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Inventory derived from where pallets physically are. Stock on hand only counts pallets sitting in rack
        /// storage, so numbers change exactly when a forklift drops a pallet into (or lifts one out of) a rack slot.
        /// </summary>
        public static OrderedMap<InventoryEntry> ComputeInventory(GameState s, SiteLayout L)
        {
            var inv = new OrderedMap<InventoryEntry>();
            InventoryEntry Entry(string sku)
            {
                var e = inv[sku];
                if (e == null) inv[sku] = e = new InventoryEntry { sku = sku };
                return e;
            }
            foreach (var p in Products.PRODUCTS) if (s.activeSkus.Contains(p.sku)) Entry(p.sku);
            foreach (var p in s.pallets.ValuesInPlace)
            {
                var e = Entry(p.sku);
                if (p.loc is PalletInSlot ps)
                {
                    var def = L.slots[ps.slotId];
                    if (def?.kind == SlotKind.rack)
                    {
                        e.quantity += p.recordedUnits;
                        e.physical += p.units;
                        e.pallets += 1;
                        if (p.shipmentId != null && s.shipments[p.shipmentId]?.type == ShipmentType.outbound) e.reserved += 1;
                    }
                    else if (def != null && (def.kind == SlotKind.stage || def.kind == SlotKind.sort || def.kind == SlotKind.repack || def.kind == SlotKind.hold))
                    {
                        // by a dock door, in a sort lane, at the repack bench or in the holding strip: on its way out, or still to be put away
                        var sh = p.shipmentId != null ? s.shipments[p.shipmentId] : null;
                        if (sh?.type == ShipmentType.outbound) e.staged += p.recordedUnits;
                        else e.incoming += p.recordedUnits;
                    }
                }
                else if (p.loc is PalletOnTruck pt)
                {
                    var t = s.trucks[pt.truckId];
                    if (t?.direction == TruckDirection.inbound) e.incoming += p.recordedUnits;
                }
                else if (p.loc is PalletOnConveyor)
                {
                    // off its truck, on its way to the sorting area
                    e.incoming += p.recordedUnits;
                }
                else if (p.loc is PalletOnForklift && InRackMove(s, L, p))
                {
                    e.quantity += p.recordedUnits;
                    e.physical += p.units;
                    e.pallets += 1;
                }
                else if (p.loc is PalletOnForklift || p.loc is PalletWithStaff)
                {
                    var sh = p.shipmentId != null ? s.shipments[p.shipmentId] : null;
                    if (sh?.type == ShipmentType.outbound) e.staged += p.recordedUnits;
                    else e.incoming += p.recordedUnits;
                }
            }
            return inv;
        }

        /// <summary>
        /// The inbound shipment already booked with a product aboard, if any: on its way or at the site, not yet
        /// delivered or turned away. A reorder while one exists is a fee for a second truck.
        /// </summary>
        public static Shipment InboundFor(GameState s, string sku) =>
            s.shipments.Find(sh => sh.type == ShipmentType.inbound && sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled && sh.lines.Any(l => l.sku == sku));

        /// <summary>
        /// When a shipment's work at this site must be done. An outbound deadline is delivery at the customer, so its
        /// truck must pull out of the dock the road trip and the drive out of the yard (EXIT_ALLOWANCE) sooner; its loading
        /// must be done the time to let it go from its door sooner still (DockLock.PLANNED_LOCK_OUT).
        /// </summary>
        public static double LeaveBy(Shipment sh) => sh.type == ShipmentType.outbound ? sh.deadline - sh.transitTime - EXIT_ALLOWANCE : sh.deadline;

        public static double StockOnHand(GameState s, SiteLayout L)
        {
            double total = 0;
            foreach (var p in s.pallets.ValuesInPlace)
                if ((p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack) || InRackMove(s, L, p)) total += p.recordedUnits;
            return total;
        }

        /// <summary>
        /// A pallet on its way from one rack slot to another (a re-slot or a player's move) is still stock: counting it
        /// out while it rides the forks would make stock on hand dip and recover for no reason.
        /// </summary>
        public static bool InRackMove(GameState s, SiteLayout L, Pallet p)
        {
            if (!(p.loc is PalletOnForklift) || p.shipmentId != null || p.taskId == null) return false;
            var task = s.tasks[p.taskId];
            return task != null && task.type == TaskType.move && task.from is EndpointSlot es && L.slots[es.slotId]?.kind == SlotKind.rack;
        }

        /// <summary>Rack positions of one zone: the general racks by default, or the cold room or hazard cage (capacity 0 where the site has none).</summary>
        public static StorageCount StorageCounts(GameState s, SiteLayout L, SlotZone zone = SlotZone.general)
        {
            var c = new StorageCount();
            foreach (var id in L.rackSlotIds)
            {
                var def = L.slots[id];
                if (def.zone != zone) continue;
                c.capacity++;
                var st = s.slots[id];
                if (st?.palletId != null) c.used++;
                // (out of use for damaged racking counts as taken: Racking)
                else if (st?.reservedBy != null || st?.isOut == true) c.reserved++;
            }
            return c;
        }

        /// <summary>Accuracy of system records vs physical stock (100 = perfect).</summary>
        public static double InventoryAccuracy(GameState s)
        {
            double rec = 0;
            double diff = 0;
            foreach (var p in s.pallets.ValuesInPlace)
            {
                rec += p.recordedUnits;
                diff += Math.Abs(p.recordedUnits - p.units);
            }
            return rec > 0 ? Math.Max(0, 100 - (diff / rec) * 100 * 4) : 100;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Slot search
        // -------------------------------------------------------------------------------------------------------------

        public static bool SlotFree(GameState s, string id)
        {
            var st = s.slots[id];
            // (a rack position whose racking is damaged is out of use until it is repaired: Racking)
            return st != null && st.palletId == null && st.reservedBy == null && st.isOut != true;
        }

        public static bool SlotAccepts(SlotDef def, string sku)
        {
            var st = Products.Product(sku).storage;
            if (def.kind != SlotKind.rack) return true;
            switch (st)
            {
                case StorageType.cold: return def.zone == SlotZone.cold;
                case StorageType.hazard: return def.zone == SlotZone.hazard;
                case StorageType.fragile: return def.zone == SlotZone.general && def.level <= 1;
                case StorageType.oversize: return def.zone == SlotZone.general && def.level == 0;
                default: return def.zone == SlotZone.general;
            }
        }

        /// <summary>Best free storage slot for a pallet, preferring low levels close to `near`.</summary>
        public static string FindStorageSlot(SimContext ctx, string sku, double nearX, double nearZ)
        {
            var s = ctx.s;
            var L = ctx.L;
            string best = null;
            double bestScore = double.PositiveInfinity;
            foreach (var id in L.rackSlotIds)
            {
                if (!SlotFree(s, id)) continue;
                var def = L.slots[id];
                if (!SlotAccepts(def, sku)) continue;
                double d = Math.Abs(def.x - nearX) + Math.Abs(def.z - nearZ);
                // keep heavy & fast movers low: each level up costs like 5 m of travel
                double score = d + def.level * 5 + (ctx.mods.smart ? 0 : def.bay * 0.3);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = id;
                }
            }
            return best;
        }

        /// <summary>Free staging slot at a dock (or the neighbouring docks when it is full); never at a conveyor dock, whose lane the conveyor fills.</summary>
        public static string FindStageSlot(SimContext ctx, string dockId)
        {
            var s = ctx.s;
            var L = ctx.L;
            double dx = Site.DockX(dockId);
            var order = L.docks.Sorted((a, b) => Math.Abs(a.x - dx) - Math.Abs(b.x - dx));
            foreach (var d in order)
            {
                if (s.docks[d.id]?.conveyor != null) continue;
                foreach (var sid in d.stageSlots) if (SlotFree(s, sid)) return sid;
            }
            return null;
        }

        /// <summary>A free position in the hub's holding strip, nearest the door at `nearX` (null without a strip, or with every position taken).</summary>
        public static string FindHoldSlot(SimContext ctx, double nearX)
        {
            var s = ctx.s;
            var L = ctx.L;
            string best = null;
            double bd = double.PositiveInfinity;
            foreach (var id in L.holdSlotIds)
            {
                if (!SlotFree(s, id)) continue;
                double d = Math.Abs(L.slots[id].x - nearX);
                if (d < bd)
                {
                    bd = d;
                    best = id;
                }
            }
            return best;
        }

        public static int FreeStageSlots(GameState s, SiteLayout L, string dockId)
        {
            var d = L.docks.FindFirst(x => x.id == dockId);
            return d != null ? d.stageSlots.Count(id => SlotFree(s, id)) : 0;
        }

        /// <summary>The free sort lane nearest a dock door's x (the sorting area; null without one or with every lane taken).</summary>
        public static string FindSortSlot(SimContext ctx, double nearX)
        {
            var s = ctx.s;
            var L = ctx.L;
            string best = null;
            double bd = double.PositiveInfinity;
            foreach (var id in L.sortSlotIds)
            {
                if (!SlotFree(s, id)) continue;
                double d = Math.Abs(L.slots[id].x - nearX);
                if (d < bd)
                {
                    bd = d;
                    best = id;
                }
            }
            return best;
        }

        /// <summary>Pallets waiting in the sort lanes, and how many of them are still to be scanned.</summary>
        public static (int waiting, int unsorted) SortLaneCounts(GameState s, SiteLayout L)
        {
            int waiting = 0;
            int unsorted = 0;
            foreach (var id in L.sortSlotIds)
            {
                var pid = s.slots[id]?.palletId;
                var p = pid != null ? s.pallets[pid] : null;
                if (p == null) continue;
                waiting++;
                if (p.sorted != true) unsorted++;
            }
            return (waiting, unsorted);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Positions
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>How far ahead of a member of staff the cage they push rolls (m), and the pitch of the cages of a train.</summary>
        public const double PUSH_REACH = 0.95;
        public const double PUSH_PITCH = 1.1;

        /// <summary>World position of a pallet for rendering and camera focus.</summary>
        public static WorldPos PalletWorldPos(GameState s, SiteLayout L, Pallet p, double alpha = 1)
        {
            switch (p.loc)
            {
                case PalletInSlot ps:
                {
                    var def = L.slots[ps.slotId];
                    if (def != null)
                    {
                        double heading = def.kind == SlotKind.stage || def.kind == SlotKind.hold ? 0 : def.heading;
                        return new WorldPos { x = def.x, y = def.y, z = def.z, heading = heading, visible = true };
                    }
                    break;
                }
                case PalletOnForklift pf:
                {
                    var f = s.forklifts[pf.forkliftId];
                    if (f != null)
                    {
                        double x = f.prevX + (f.x - f.prevX) * alpha;
                        double z = f.prevZ + (f.z - f.prevZ) * alpha;
                        double h = f.prevHeading + AngleShort(f.prevHeading, f.heading) * alpha;
                        double fork = f.prevFork + (f.fork - f.prevFork) * alpha;
                        return new WorldPos { x = x + JsMath.Cos(h) * FORKLIFT.reach, y = Site.FLOOR_Y + fork, z = z + JsMath.Sin(h) * FORKLIFT.reach, heading = h, visible = true };
                    }
                    break;
                }
                case PalletWithStaff pw:
                {
                    // pushed along in front of a member of staff, in a train: the lead cage first, the rest behind it
                    var m = s.staff?[pw.memberId];
                    if (m != null)
                    {
                        double x = m.prevX + (m.x - m.prevX) * alpha;
                        double z = m.prevZ + (m.z - m.prevZ) * alpha;
                        double h = m.prevHeading + AngleShort(m.prevHeading, m.heading) * alpha;
                        int k = m.pushing == p.id ? 0 : 1 + (m.train?.FindIndexOf(t => t.id == p.id) ?? 0);
                        var at = AheadOnPath(x, z, h, m.path, PUSH_REACH + k * PUSH_PITCH);
                        return new WorldPos { x = at.x, y = Site.FLOOR_Y, z = at.z, heading = at.heading, visible = true };
                    }
                    break;
                }
                case PalletOnConveyor pc:
                {
                    // drawn by the conveyor layer as the sacks, parcels or cartons it is made of; here, where it is for the camera
                    var net = Conveyors.ConveyorNetOf(L, Conveyors.ConveyorDocks(s.docks));
                    if (net != null && net.segments.TryGetValue(pc.seg, out var seg))
                    {
                        var at = Conveyors.PointAt(seg, pc.ps + (pc.s - pc.ps) * alpha);
                        return new WorldPos { x = at.x, y = at.y, z = at.z, heading = at.yaw, visible = false };
                    }
                    break;
                }
                case PalletOnTruck pt:
                {
                    var t = s.trucks[pt.truckId];
                    if (t?.assignedDock != null && (t.status == TruckStatus.unloading || t.status == TruckStatus.loading || t.status == TruckStatus.waiting))
                    {
                        var pos = Site.TruckPalletPos(t.assignedDock);
                        return new WorldPos { x = pos.x, y = Site.FLOOR_Y, z = pos.z, heading = Math.PI / 2, visible = false };
                    }
                    if (t != null) return new WorldPos { x = t.pts[0].x, y = 1.2, z = t.pts[0].z, heading = 0, visible = false };
                    break;
                }
            }
            return new WorldPos();
        }

        /// <summary>
        /// The point `reach` metres ahead of someone at (x, z) facing `h`, along the way they are walking (`path`, the
        /// points still ahead), so a train of cages pushed in front follows the walkway round a corner.
        /// </summary>
        static (double x, double z, double heading) AheadOnPath(double x, double z, double h, List<Vec2> path, double reach)
        {
            double px = x;
            double pz = z;
            double left = reach;
            double heading = h;
            foreach (var q in path)
            {
                double dx = q.x - px;
                double dz = q.z - pz;
                double len = MathUtil.Hypot(dx, dz);
                if (len < 1e-6) continue;
                heading = JsMath.Atan2(dz, dx);
                if (len >= left) return (px + (dx / len) * left, pz + (dz / len) * left, heading);
                left -= len;
                px = q.x;
                pz = q.z;
            }
            return (px + JsMath.Cos(heading) * left, pz + JsMath.Sin(heading) * left, heading);
        }

        static double AngleShort(double a, double b)
        {
            double d = (b - a) % (Math.PI * 2);
            if (d > Math.PI) d -= Math.PI * 2;
            if (d < -Math.PI) d += Math.PI * 2;
            return d;
        }

        /// <summary>Midpoint of a truck's body (for camera focus, labels).</summary>
        public static Vec2 TruckCenter(Truck t, double alpha = 1)
        {
            int n = t.pts.Count;
            double x = 0;
            double z = 0;
            for (int i = 0; i < n; i++)
            {
                var a = i < t.prevPts.Count ? t.prevPts[i] : t.pts[i];
                var b = t.pts[i];
                x += a.x + (b.x - a.x) * alpha;
                z += a.z + (b.z - a.z) * alpha;
            }
            return new Vec2(x / n, z / n);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Money & notifications
        // -------------------------------------------------------------------------------------------------------------

        public static void AddLedger(SimContext ctx, LedgerKind kind, double amount, string label)
        {
            var e = ctx.s.economy;
            e.ledger.Add(new LedgerEntry { t = ctx.s.time, kind = kind, amount = amount, label = label });
            if (e.ledger.Count > 80) e.ledger.RemoveRange(0, e.ledger.Count - 80);
        }

        /// <summary>
        /// Book revenue; with `at`, a +$ floats up there (followed by `note`, such as the XP the shipment earned). In a career
        /// that keeps the real books (Config/Business) it goes on `client`'s invoice, as `line`, and the cash comes when the
        /// client pays (BusinessSystem).
        /// </summary>
        public static void Earn(SimContext ctx, double amount, string label, Vec2? at = null, string note = "", string client = null, BizLine line = BizLine.handling, int pallets = 0)
        {
            if (amount <= 0) return;
            var e = ctx.s.economy;
            if (Business.On(ctx.s)) BusinessSystem.Bill(ctx.s, client, amount, line, pallets);
            else e.cash += amount;
            e.revenueToday += amount;
            e.revenueTotal += amount;
            AddLedger(ctx, LedgerKind.revenue, amount, label);
            if (at != null) ctx.fx.Add(new FloatEffect { x = at.Value.x, y = 5, z = at.Value.z, text = $"+${Format.FmtInt(amount)}{note}", tone = FloatTone.good });
            ctx.fx.Add(new SoundEffect { id = SoundId.cash });
        }

        /// <summary>
        /// Charge a penalty, claim or detention invoice. With accountants in the office a share of it is disputed and
        /// never paid (officeEffects.dispute). In a career that keeps the real books (Config/Business) what a `client`
        /// charges comes off its invoice instead of out of the cash: `claims` of it as damage claims, the rest as service
        /// credits (capped when the invoice is issued); a carrier's detention, with no client, is paid as before.
        /// </summary>
        public static void Penalize(SimContext ctx, double amount, string label, Vec2? at = null, string client = null, double claims = 0)
        {
            if (amount <= 0) return;
            var s = ctx.s;
            double share = OfficeEffects.Of(s).dispute;
            double before = amount;
            if (share > 0 && s.office != null)
            {
                double disputed = MathUtil.Round(amount * share);
                s.office.disputedToday += disputed;
                amount -= disputed;
                if (amount <= 0) return;
            }
            var e = s.economy;
            if (client != null && Business.On(s))
            {
                double claimed = Math.Min(amount, claims * amount / before);
                BusinessSystem.Credit(s, client, amount - claimed, claimed);
            }
            else e.cash -= amount;
            e.penaltiesToday += amount;
            e.penaltiesTotal += amount;
            AddLedger(ctx, LedgerKind.penalty, -amount, label);
            if (at != null) ctx.fx.Add(new FloatEffect { x = at.Value.x, y = 5, z = at.Value.z, text = $"−${Format.FmtInt(amount)}", tone = FloatTone.bad });
        }

        /// <summary>Credit still available before the bank freezes the account (the run ends below CreditLimit).</summary>
        public static double CreditLeft(GameState s) => s.economy.cash - CreditLimit(s);

        /// <summary>
        /// Where the bank freezes the account: CREDIT_LIMIT, and in a career that keeps the real books lower by the invoice
        /// finance the bank advances on the open invoices not yet overdue (Config/Business BANK). Worked out once a tick.
        /// </summary>
        public static double CreditLimit(GameState s)
        {
            var b = s?.progress?.business;
            if (b == null) return CREDIT_LIMIT;
            if (b.limitTick == s.tick) return b.limit;
            double backed = 0;
            foreach (var inv in b.invoices)
                if (inv.status == InvoiceStatus.open && inv.dueAt != null && s.time <= inv.dueAt.Value) backed += Math.Max(0, inv.Net);
            b.limitTick = s.tick;
            b.limit = CREDIT_LIMIT - Math.Floor(backed * Business.BANK.advance);
            return b.limit;
        }

        public static void Spend(SimContext ctx, double amount, string label, LedgerKind kind = LedgerKind.cost)
        {
            var e = ctx.s.economy;
            // an investment, for the real books' monthly accounts (written off over a year)
            if (kind == LedgerKind.purchase && amount > 0) BusinessSystem.Capex(ctx.s, amount);
            e.cash -= amount;
            if (kind == LedgerKind.cost || kind == LedgerKind.fee)
            {
                e.costsToday += amount;
                e.costsTotal += amount;
            }
            // a fee is a cost of the day too (net and the day report are unchanged); Finances shows it apart from the running costs
            if (kind == LedgerKind.fee)
            {
                e.feesToday += amount;
                e.feesTotal += amount;
            }
            AddLedger(ctx, kind, -amount, label);
        }

        /// <summary>Notices the bell keeps per site.</summary>
        public const int NOTIFICATION_CAP = 60;

        /// <summary>File a notice in the bell, newest first. Past the cap the oldest read notice goes first.</summary>
        static void FileNotice(GameState s, GameNotification n)
        {
            var list = s.notifications;
            list.Insert(0, n);
            if (list.Count <= NOTIFICATION_CAP) return;
            int i = list.Count - 1;
            while (i >= 0 && !list[i].read) i--;
            list.RemoveAt(i >= 0 ? i : list.Count - 1);
        }

        public static void Notify(SimContext ctx, NotificationSeverity severity, string title, string body = "", EntityRef entity = null, bool toast = true, NotificationLink? link = null)
        {
            var s = ctx.s;
            FileNotice(s, new GameNotification { id = Factories.NextNotificationId(s), t = s.time, severity = severity, title = title, body = body, entity = entity, link = link, read = false });
            if (toast) ctx.fx.Add(new ToastEffect { severity = severity, title = title, body = body, entity = entity, link = link });
            if (severity == NotificationSeverity.warning || severity == NotificationSeverity.critical) ctx.fx.Add(new SoundEffect { id = SoundId.warning });
            else if (severity == NotificationSeverity.success) ctx.fx.Add(new SoundEffect { id = SoundId.chime });
        }

        /// <summary>
        /// A routine record: in the bell for the history (with its link to what it is about), but filed as read, with no
        /// toast and no chime, so the bell's count only shows what needs the player.
        /// </summary>
        public static void Record(SimContext ctx, NotificationSeverity severity, string title, string body = "", EntityRef entity = null, NotificationLink? link = null)
        {
            var s = ctx.s;
            FileNotice(s, new GameNotification { id = Factories.NextNotificationId(s), t = s.time, severity = severity, title = title, body = body, entity = entity, link = link, read = true });
        }

        /// <summary>
        /// Change reputation (kept within 0–100), booking what it really moved to today's split by cause when one is given.
        /// A loss to the service going wrong on its own is held to what is left of this site's hourly cap (CapLoss).
        /// </summary>
        public static void AdjustReputation(GameState s, double delta, ReputationCause? cause = null)
        {
            // the career's difficulty: every loss a little more or less (exactly as it is on Standard)
            if (delta < 0) delta *= DIFFICULTY.Of(s.progress).reputationLoss;
            if (delta < 0 && cause != null && CappedReputationCause(cause.Value)) delta = CapLoss(s, delta);
            double before = s.reputation;
            s.reputation = Math.Max(0, Math.Min(100, s.reputation + delta));
            if (cause == null || s.reputation == before) return;
            var by = s.metrics.repToday ??= new Dictionary<ReputationCause, double>();
            by[cause.Value] = by.Get(cause.Value) + (s.reputation - before);
        }

        /// <summary>The game hour a sim time falls in, counted from the start of the network clock.</summary>
        public static int GameHourOf(double time) => (int)Math.Floor(time / (SIM_SECONDS_PER_GAME_MINUTE * 60));

        /// <summary>
        /// A capped loss (negative) held to what is left of this site's REPUTATION.hourCap for the current game hour: the
        /// part it takes is counted against the hour, and the part held back is added to today's spared reputation.
        /// </summary>
        public static double CapLoss(GameState s, double delta)
        {
            int hour = GameHourOf(s.time);
            var h = s.repHour;
            if (h == null || h.hour != hour) h = s.repHour = new ReputationHour { hour = hour, lost = 0 };
            double room = Math.Max(0, REPUTATION.hourCap - h.lost);
            double take = Math.Max(delta, -room);
            h.lost += -take;
            double spared = take - delta;
            if (spared > 0) s.metrics.repSparedToday = (s.metrics.repSparedToday ?? 0) + spared;
            return take;
        }

        /// <summary>What is left of this site's hourly cap on capped losses right now (REPUTATION.hourCap at the start of an hour).</summary>
        public static double CapRoom(GameState s)
        {
            var h = s.repHour;
            return h == null || h.hour != GameHourOf(s.time) ? REPUTATION.hourCap : Math.Max(0, REPUTATION.hourCap - h.lost);
        }

        /// <summary>Trucks physically inside the site (between the gate and the exit).</summary>
        public static bool IsOnSite(Truck t) =>
            t.spawned &&
            (t.status == TruckStatus.waitingAtGate ||
             t.status == TruckStatus.queued ||
             t.status == TruckStatus.movingToDock ||
             t.status == TruckStatus.docking ||
             t.status == TruckStatus.loading ||
             t.status == TruckStatus.unloading ||
             t.status == TruckStatus.waiting ||
             (t.status == TruckStatus.leaving && t.motion?.onArrive != OnArrive.despawn));

        public static bool IsDockedStatus(Truck t) => t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting;

        /// <summary>
        /// An offline dock is due back within DOCK_REPAIR.seconds, because a repair was paid for or the fault is running
        /// out: a repair now would not bring it back any sooner, so it would be paid for nothing.
        /// </summary>
        public static bool DockRepairing(GameState s, Dock d) => d.status == DockStatus.offline && d.offlineUntil - s.time <= DOCK_REPAIR.seconds;
    }
}
