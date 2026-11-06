using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The orders offered for things on the warehouse floor (the original `components/hud/actions.ts`: forkliftActions,
    /// forkliftsForPallet, palletPickActions, palletPickBlocked, palletFixActions, waitingTrucksFor, dockActions,
    /// conveyorActions and the charger panel's "Send FL-xx to charge"). Each order carries its label, the hint the
    /// original shows on hover, whether it is greyed and why, and the simulation command it runs.
    /// </summary>
    public static class FloorOrders
    {
        public sealed class Order
        {
            public string id;
            public string label;
            public string hint;
            public bool primary;
            public bool danger;
            public bool disabled;
            public Func<CommandResult> run;
        }

        /// <summary>A forklift that could take a manual pick-up of a pallet, how far off it is and what it is doing.</summary>
        public sealed class PalletCandidate
        {
            public Forklift f;
            public double dist;
            public string note;
        }

        static bool Has(string x) => !string.IsNullOrEmpty(x);

        /// <summary>What keeps a forklift from taking an order: "in service", "broken down", "battery flat", or null.</summary>
        public static string ForkliftReady(GameState s, Forklift f)
        {
            if (f.brokenUntil > s.time) return Maintenance.InService(s, f) ? "in service" : "broken down";
            if (f.battery <= Sim.Config.FORKLIFT.criticalBattery) return "battery flat";
            return null;
        }

        /// <summary>`f.chargeAfterJob` as JavaScript reads it: a charger id (not empty) or true.</summary>
        static bool ChargeAfterJob(Forklift f) => f.chargeAfterJob is string cs ? cs != "" : f.chargeAfterJobAny;

        public static List<Order> ForkliftActions(GameState s, Forklift f, GameCommands cmd)
        {
            var o = new List<Order>();
            string id = f.id;
            bool charging = Has(f.chargerId) && f.steps.Any(x => x is StepCharge);
            if (!charging)
            {
                bool manned = StaffSystem.Crewed(s, f);
                o.Add(new Order
                {
                    id = "charge",
                    label = "Charge now",
                    hint = !manned ? "No operator aboard" : Has(f.carried) ? "Will charge after it sets down this pallet" : $"{Js.S(JsMath.Round(f.battery))}% battery",
                    disabled = f.brokenUntil > s.time || !manned,
                    run = () => cmd.ForkliftCharge(id),
                });
            }
            if (f.manual || charging || ChargeAfterJob(f) || f.steps.Any(x => x is StepHold))
            {
                o.Add(new Order
                {
                    id = "resume",
                    label = "Resume automatic work",
                    hint = "Let dispatch assign jobs again",
                    disabled = Has(f.carried),
                    run = () => cmd.ForkliftResume(id),
                });
            }
            // preventive service (systems/maintenance): now if it is free, or booked for tonight at the lower rate
            if (!Maintenance.InService(s, f))
            {
                if (f.serviceAt != null)
                {
                    o.Add(new Order { id = "service-cancel", label = "Call off its service", hint = $"Booked from {Format.ClockString(f.serviceAt.Value)}", run = () => cmd.ForkliftCancelService(id) });
                }
                else
                {
                    string block = Maintenance.ServiceBlock(s, f);
                    o.Add(new Order { id = "service-now", label = $"Service now · ${Js.S(SERVICE.feeNow)}", hint = block ?? $"Off the floor for {Js.S(SERVICE.minutes)} min", disabled = block != null, run = () => cmd.ForkliftService(id, false) });
                    o.Add(new Order { id = "service-night", label = $"Service tonight · ${Js.S(SERVICE.feeNight)}", hint = $"From {Format.ClockString(Maintenance.NextNight(s))}, once it is free", run = () => cmd.ForkliftService(id, true) });
                }
            }
            return o;
        }

        /// <summary>Forklifts that could take a manual pick-up of this pallet: idle ones first, nearest first, one with nobody aboard last.</summary>
        public static List<PalletCandidate> ForkliftsForPallet(GameState s, SiteLayout L, Pallet p)
        {
            var wp = Helpers.PalletWorldPos(s, L, p);
            var list = new List<PalletCandidate>();
            foreach (var f in s.forklifts.Values)
            {
                if (ForkliftReady(s, f) != null || Has(f.carried)) continue;
                double dist = MathUtil.Hypot(f.x - wp.x, f.z - wp.z);
                // a parked forklift with no operator has no task either, so it would otherwise read "idle" and lead the list
                string note = !StaffSystem.Crewed(s, f) ? "no operator" : Has(f.taskId) ? "busy" : Has(f.chargerId) ? "charging" : "idle";
                list.Add(new PalletCandidate { f = f, dist = dist, note = note });
            }
            int Rank(string note) => note == "idle" ? 0 : note == "no operator" ? 2 : 1;
            list.StableSort((a, b) => Rank(a.note) != Rank(b.note) ? Rank(a.note) - Rank(b.note) : a.dist - b.dist);
            return list;
        }

        /// <summary>"Pick up with FL-xx" for the three best forklifts (`picked` shows the forklift once it takes the order).</summary>
        public static List<Order> PalletPickActions(GameState s, Pallet p, GameCommands cmd, Action<EntityRef> picked)
        {
            var o = new List<Order>();
            if (p.loc is PalletOnForklift || p.loc is PalletWithStaff || p.loc is PalletOnConveyor) return o;
            var L = GetLayout(s);
            // a recount already paid for is not lost: the pick-up puts the records right (once a forklift is counting it, it is left to finish)
            var task = Has(p.taskId) ? s.tasks[p.taskId] : null;
            bool recount = task != null && task.type == TaskType.recount && task.status != TaskStatus.active;
            var fl = ForkliftsForPallet(s, L, p);
            string pid = p.id;
            for (int i = 0; i < fl.Count && i < 3; i++)
            {
                var c = fl[i];
                string fid = c.f.id;
                o.Add(new Order
                {
                    id = $"pick:{fid}",
                    label = $"Pick up with {fid}",
                    hint = c.note == "no operator" ? "No operator aboard" : $"{c.note} · {Js.S(JsMath.Round(c.dist))} m away{(recount ? " · does the booked recount" : "")}",
                    disabled = c.note == "no operator",
                    run = () =>
                    {
                        var r = cmd.ForkliftPickUp(fid, pid);
                        if (r.ok) picked?.Invoke(new EntityRef(EntityKind.forklift, fid));
                        return r;
                    },
                });
            }
            return o;
        }

        /// <summary>What keeps a forklift from a pick-up order (ForkliftsForPallet leaves it out), as "FL-01 is …" / "FL-01 and FL-02 are …".</summary>
        static readonly Dictionary<string, string[]> UNFIT = new Dictionary<string, string[]>
        {
            ["carrying"] = new[] { "is carrying a pallet", "are carrying pallets" },
            ["broken down"] = new[] { "is broken down", "are broken down" },
            ["in service"] = new[] { "is in service", "are in service" },
            ["battery flat"] = new[] { "has a flat battery", "have flat batteries" },
        };

        /// <summary>"FL-01", "FL-01 and FL-02", "FL-01, FL-02 and FL-03".</summary>
        static string AndList(List<string> xs) => xs.Count > 1 ? $"{string.Join(", ", xs.GetRange(0, xs.Count - 1))} and {xs[xs.Count - 1]}" : xs.Count == 1 ? xs[0] : "";

        /// <summary>Why the pallet panel has no pick-up button for a pallet (PalletPickActions is empty), or "" when it has one.</summary>
        public static string PalletPickBlocked(GameState s, Pallet p)
        {
            if (p.loc is PalletOnForklift pf) return $"{pf.forkliftId} is carrying it.";
            if (p.loc is PalletWithStaff pw) return $"{s.staff?[pw.memberId]?.name ?? "A sorter"} is pushing it to a holding row.";
            if (p.loc is PalletOnConveyor) return "It is on the conveyor: it drops into a sort lane in the sorting area.";
            if (PalletPickActions(s, p, null, null).Count > 0) return "";
            var order = new List<string>();
            var by = new Dictionary<string, List<string>>();
            foreach (var f in s.forklifts.Values)
            {
                string why = Has(f.carried) ? "carrying" : ForkliftReady(s, f);
                if (why == null) continue;
                if (!by.TryGetValue(why, out var ids))
                {
                    by[why] = ids = new List<string>();
                    order.Add(why);
                }
                ids.Add(f.id);
            }
            var parts = order.Map(w => $"{AndList(by[w])} {UNFIT[w][by[w].Count == 1 ? 0 : 1]}");
            return parts.Count > 0 ? $"No forklift can pick it up now: {AndList(parts)}." : "No forklift can pick it up now.";
        }

        /// <summary>
        /// Repack a damaged pallet, recount one whose records disagree: the same orders as its decision card, still there
        /// once the card has gone. Past the credit line, or once a recount is booked, the button says why instead.
        /// </summary>
        public static List<Order> PalletFixActions(GameState s, Pallet p, GameCommands cmd)
        {
            var o = new List<Order>();
            string pid = p.id;
            // on the forks too, and aboard a truck still at its dock (the claim booked at loading is withdrawn)
            var truck = p.loc is PalletOnTruck pt ? s.trucks[pt.truckId] : null;
            if (p.damaged && (!(p.loc is PalletOnTruck) || (truck != null && Helpers.IsDockedStatus(truck))))
            {
                string broke = Blockers.CreditBlocker(Helpers.CreditLeft(s), ECONOMY.repackCost);
                o.Add(new Order
                {
                    id = "repack",
                    label = $"Repack · {Format.FmtMoney(ECONOMY.repackCost)}",
                    hint = broke ?? "Good as new: no claim when it ships",
                    primary = true,
                    disabled = broke != null,
                    run = () => cmd.RepackPallet(pid),
                });
            }
            if (p.recordedUnits != p.units && !(p.loc is PalletOnTruck))
            {
                var task = Has(p.taskId) ? s.tasks[p.taskId] : null;
                bool booked = task != null && task.type == TaskType.recount;
                string broke = booked ? null : Blockers.CreditBlocker(Helpers.CreditLeft(s), ECONOMY.recountCost);
                // standing in the racks a forklift counts it; picked for an order or on the move, the records are fixed at once
                bool scan = task == null && p.loc is PalletInSlot ps && GetLayout(s).slots[ps.slotId]?.kind == SlotKind.rack;
                o.Add(new Order
                {
                    id = "recount",
                    label = $"Recount · {Format.FmtMoney(ECONOMY.recountCost)}",
                    hint = booked ? "Booked: a forklift will count it" : broke ?? (scan ? "A forklift checks the slot and fixes the records" : "The records are fixed at once"),
                    primary = true,
                    disabled = booked || broke != null,
                    run = () => cmd.RecountPallet(pid),
                });
            }
            return o;
        }

        public static bool CanTakeDock(Truck t)
        {
            if (!t.spawned) return false;
            return t.status == TruckStatus.approaching || t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued;
        }

        /// <summary>Trucks that could be given a dock and have none: the longest wait first.</summary>
        public static List<Truck> WaitingTrucksFor(GameState s)
        {
            var list = s.trucks.Values.Filter(t => CanTakeDock(t) && !Has(t.assignedDock));
            double Since(Truck t) => Format.IsSet(t.waitStartAt) ? t.waitStartAt : t.statusSince;
            list.StableSort((a, b) => Since(a) - Since(b));
            return list;
        }

        public static List<Order> DockActions(GameState s, Dock d, GameCommands cmd)
        {
            var o = new List<Order>();
            string id = d.id;
            if (d.status == DockStatus.offline)
            {
                bool repairing = Helpers.DockRepairing(s, d);
                // past the credit line the command refuses it: the button says why instead of offering it
                string broke = repairing ? null : Blockers.CreditBlocker(Helpers.CreditLeft(s), DOCK_REPAIR.cost);
                o.Add(new Order
                {
                    id = "repair",
                    label = $"Repair now · {Format.FmtMoney(DOCK_REPAIR.cost)}",
                    hint = repairing ? $"Back {Format.ClockString(d.offlineUntil)}: a repair would not be any sooner" : broke ?? $"Back online in about {Format.FmtDuration(Format.GameMinutes(DOCK_REPAIR.seconds))}",
                    primary = true,
                    disabled = repairing || broke != null,
                    run = () => cmd.RepairDock(id),
                });
            }
            if (!Has(d.truckId) && d.status != DockStatus.offline && d.conveyor != DockConveyor.fitting)
            {
                // a conveyor door takes deliveries only
                var waiting = WaitingTrucksFor(s).Filter(k => d.conveyor != DockConveyor.fitted || k.direction == TruckDirection.inbound);
                for (int i = 0; i < waiting.Count && i < 4; i++)
                {
                    var t = waiting[i];
                    string tid = t.id;
                    o.Add(new Order
                    {
                        id = $"assign:{tid}",
                        label = $"Assign {tid}",
                        hint = $"{t.direction} · {Describe.TRUCK_STATUS_LABEL[t.status].ToLowerInvariant()}",
                        run = () => cmd.AssignDock(tid, id),
                    });
                }
            }
            o.AddRange(ConveyorActions(s, d, cmd));
            return o;
        }

        /// <summary>Fit a conveyor to the dock (or take it out): the sorting area's conveyors carry its deliveries to the sort lanes.</summary>
        public static List<Order> ConveyorActions(GameState s, Dock d, GameCommands cmd)
        {
            var o = new List<Order>();
            if (!Sites.EffectiveFixtures(s).sortingArea) return o;
            // a parcel hub's doors keep to their wall: the inbound doors have their conveyors, the loading doors never get one
            if (d.side != null) return o;
            string id = d.id;
            if (d.conveyor != null)
            {
                bool fitting = d.conveyor == DockConveyor.fitting;
                o.Add(new Order
                {
                    id = "conveyor:out",
                    label = fitting ? "Stop fitting the conveyor" : "Take the conveyor out",
                    // nothing is refunded either way (the command takes it out as it stands): said before the press, not after
                    hint = fitting ? "Forklifts work this door again; the fitting fee is not refunded" : "Forklifts load and unload at this door again",
                    run = () => cmd.RemoveConveyor(id),
                });
                return o;
            }
            int others = s.docks.CountWhere(x => x != d && x.conveyor == null);
            string broke = Blockers.CreditBlocker(Helpers.CreditLeft(s), Conveyors.CONVEYOR.fitCost);
            o.Add(new Order
            {
                id = "conveyor:fit",
                label = $"Fit a conveyor · {Format.FmtMoney(Conveyors.CONVEYOR.fitCost)}",
                hint = others > 0 ? (broke ?? "Deliveries here ride a conveyor to the sorting area; no forklift works the door") : "Keep one dock for the forklifts to load orders at",
                disabled = others == 0 || broke != null,
                run = () => cmd.FitConveyor(id),
            });
            return o;
        }

        /// <summary>The charger panel's order: the free, crewed, sound forklift with the lowest battery that carries nothing.</summary>
        public static List<Order> ChargerActions(GameState s, string chargerId, GameCommands cmd)
        {
            var o = new List<Order>();
            var c = s.chargers[chargerId];
            if (c == null || Has(c.forkliftId)) return o;
            var low = s.forklifts.Values.Filter(f => !Has(f.chargerId) && !Has(f.carried) && f.brokenUntil <= s.time && StaffSystem.Crewed(s, f));
            low.StableSort((a, b) => a.battery - b.battery);
            if (low.Count == 0) return o;
            var f0 = low[0];
            string fid = f0.id;
            o.Add(new Order { id = "charge", label = $"Send {fid} to charge", hint = $"{Js.S(JsMath.Round(f0.battery))}% battery", run = () => cmd.ForkliftCharge(fid, chargerId) });
            return o;
        }
    }

    /// <summary>
    /// The pieces the floor's detail pages are made of (the original panels/common.tsx): the panel head with its icon
    /// tile, eyebrow, title and status chip; notes in a tone; hints; key/value rows; the product swatch; skill pips.
    /// </summary>
    static class FloorUi
    {
        public static void Head(VisualElement c, string icon, Tone iconTone, string eyebrow, string title, string subtitle, string chip, Tone chipTone)
        {
            var head = Ui.Row(11, false);
            head.style.marginTop = 8;
            var text = new VisualElement();
            var eb = Ui.T(eyebrow.ToUpperInvariant(), 10, Ui.ToneColor(Tone.info), true);
            eb.style.letterSpacing = 1f;
            text.Add(eb);
            var t = Ui.T(title, 17, Ui.Ink, true);
            t.style.marginTop = 2;
            text.Add(t);
            if (!string.IsNullOrEmpty(subtitle))
            {
                var st = Ui.T(subtitle, 12, Ui.Muted);
                st.style.marginTop = 2;
                text.Add(st);
            }
            Ui.Kids(head, IconTile(icon, iconTone), Ui.Grow(text));
            c.Add(head);
            if (string.IsNullOrEmpty(chip)) return;
            var row = Ui.Row();
            row.style.marginTop = 11;
            row.Add(Ui.Chip(chip, chipTone));
            c.Add(row);
        }

        public static VisualElement IconTile(string icon, Tone tone)
        {
            var col = Ui.ToneColor(tone);
            var tile = new VisualElement();
            tile.style.width = 36;
            tile.style.height = 36;
            tile.style.flexShrink = 0;
            tile.style.alignItems = Align.Center;
            tile.style.justifyContent = Justify.Center;
            tile.style.backgroundColor = new Color(col.r, col.g, col.b, 0.16f);
            Ui.Round(tile, 9);
            tile.Add(new FloorGlyph(icon, col, 20));
            return tile;
        }

        /// <summary>The ground of a note: blue for information, amber for a warning, red for a fault.</summary>
        public static VisualElement NoteBox(VisualElement c, Tone tone = Tone.info)
        {
            var col = Ui.ToneColor(tone);
            var box = new VisualElement();
            box.style.backgroundColor = new Color(col.r, col.g, col.b, 0.15f);
            Ui.Round(box, 6);
            Ui.Pad(box, 9, 11);
            box.style.marginTop = 10;
            c.Add(box);
            return box;
        }

        /// <summary>A note in a tone (rich text: b for bold).</summary>
        public static Label Note(VisualElement c, string text, Tone tone = Tone.info)
        {
            var l = Ui.T(text, 12, Ui.Ink);
            NoteBox(c, tone).Add(l);
            return l;
        }

        public static Label Hint(VisualElement c, string text, float top = 8)
        {
            var l = Ui.T(text, 11, Ui.Muted);
            l.style.marginTop = top;
            c.Add(l);
            return l;
        }

        /// <summary>A quiet line (the original's tileSub).</summary>
        public static Label Sub(VisualElement c, string text)
        {
            var l = Ui.T(text, 11, Ui.Faint);
            c.Add(l);
            return l;
        }

        /// <summary>A label on the left and a value (any element) on the right.</summary>
        public static VisualElement Kv(VisualElement c, string label, VisualElement value)
        {
            var r = Ui.Row(10);
            r.style.marginTop = 4;
            var a = Ui.T(label, 12, Ui.Muted, false, false);
            a.style.flexShrink = 0;
            var right = Ui.Row(6);
            right.style.justifyContent = Justify.FlexEnd;
            Ui.Grow(right);
            right.Add(value);
            Ui.Kids(r, a, right);
            c.Add(r);
            return r;
        }

        public static VisualElement Kv(VisualElement c, string label, string value, Tone? tone = null)
        {
            var v = Ui.T(value, 12, tone != null ? Ui.ToneColor(tone.Value) : Ui.Ink, true);
            v.style.unityTextAlign = TextAnchor.UpperRight;
            v.style.flexShrink = 1;
            return Kv(c, label, v);
        }

        /// <summary>A light block for a progress bar or a figure (the original's progressBlock).</summary>
        public static VisualElement Block(VisualElement c)
        {
            var b = new VisualElement();
            b.style.backgroundColor = Ui.Card;
            Ui.Round(b, 6);
            Ui.Pad(b, 10, 12);
            b.style.marginTop = 12;
            c.Add(b);
            return b;
        }

        /// <summary>A block's head line: what it is on the left, its figure on the right (in bold unless `plain`).</summary>
        public static void BlockHead(VisualElement block, VisualElement left, string right, bool plain = false)
        {
            var r = Ui.Row();
            r.style.marginBottom = 6;
            Ui.Kids(r, Ui.Grow(left), right != null ? (plain ? Ui.T(right, 11, Ui.Muted, false, false) : Ui.T(right, 12, Ui.Ink, true, false)) : null);
            block.Add(r);
        }

        /// <summary>The product's colour, with a snowflake for cold storage, a flame for hazard, a box otherwise.</summary>
        public static VisualElement Swatch(string sku, float size = 24)
        {
            var pr = Products.Product(sku);
            var e = new VisualElement();
            e.style.width = size;
            e.style.height = size;
            e.style.flexShrink = 0;
            e.style.alignItems = Align.Center;
            e.style.justifyContent = Justify.Center;
            e.style.backgroundColor = Palette.Hex(Products.SKU_COLORS.TryGetValue(sku, out var hex) ? hex : "#c99a5b");
            Ui.Round(e, size >= 20 ? 6 : 4);
            string glyph = pr.storage == StorageType.cold ? "snowflake" : pr.storage == StorageType.hazard ? "flame" : "package";
            e.Add(new FloorGlyph(glyph, Color.white, Mathf.Round(size * 0.55f), 2.2f));
            return e;
        }

        /// <summary>Three pips, filled to the level: rookie grey-blue, skilled blue, expert green.</summary>
        public static VisualElement Pips(int level, string label)
        {
            var r = Ui.Row(2);
            var on = level == 3 ? Ui.ToneColor(Tone.good) : level == 2 ? Ui.ToneColor(Tone.info) : Ui.Faint;
            for (int i = 1; i <= 3; i++)
            {
                var pip = new VisualElement();
                pip.style.width = 8;
                pip.style.height = 4;
                Ui.Round(pip, 2);
                pip.style.backgroundColor = i <= level ? on : new Color(1, 1, 1, 0.15f);
                Ui.Kids(r, pip);
            }
            r.tooltip = label;
            return r;
        }

        /// <summary>A small hi-vis vest in the role's colour, with its reflective band.</summary>
        public static VisualElement Vest(string hex)
        {
            var v = new VisualElement();
            v.style.width = 10;
            v.style.height = 14;
            v.style.flexShrink = 0;
            Ui.Round(v, 3);
            v.style.backgroundColor = Palette.Hex(string.IsNullOrEmpty(hex) ? Palette.vest : hex);
            v.style.justifyContent = Justify.FlexEnd;
            v.style.overflow = Overflow.Hidden;
            var band = new VisualElement();
            band.style.height = 4;
            band.style.backgroundColor = new Color(1, 1, 1, 0.55f);
            v.Add(band);
            return v;
        }
    }

    /// <summary>
    /// A small line icon drawn with the vector painter (the original HUD's lucide icons, simplified), on a 24-unit grid
    /// scaled to the element: a pallet's package, a forklift, the dock building, a charger, a rack grid, a staging bay,
    /// the gate, a hard hat, the office, and a product's storage marks.
    /// </summary>
    sealed class FloorGlyph : VisualElement
    {
        readonly string glyph;
        readonly Color color;
        readonly float stroke;

        public FloorGlyph(string name, Color color, float size, float stroke = 2f)
        {
            this.glyph = name;
            this.color = color;
            this.stroke = stroke;
            style.width = size;
            style.height = size;
            style.flexShrink = 0;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        void Draw(MeshGenerationContext mgc)
        {
            var r = contentRect;
            float k = Mathf.Min(r.width, r.height) / 24f;
            if (k <= 0) return;
            var p = mgc.painter2D;
            p.strokeColor = color;
            p.lineWidth = Mathf.Max(1f, stroke * k);
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            Vector2 V(float x, float y) => new Vector2(r.x + x * k, r.y + y * k);
            void Line(bool closed, params float[] xy)
            {
                p.BeginPath();
                p.MoveTo(V(xy[0], xy[1]));
                for (int i = 2; i + 1 < xy.Length; i += 2) p.LineTo(V(xy[i], xy[i + 1]));
                if (closed) p.ClosePath();
                p.Stroke();
            }
            void Circle(float x, float y, float rad)
            {
                p.BeginPath();
                p.Arc(V(x, y), rad * k, Angle.Degrees(0), Angle.Degrees(359.9f));
                p.ClosePath();
                p.Stroke();
            }
            switch (glyph)
            {
                case "package":
                    Line(true, 12, 2, 21, 7, 21, 17, 12, 22, 3, 17, 3, 7);
                    Line(false, 3, 7, 12, 12, 21, 7);
                    Line(false, 12, 12, 12, 22);
                    break;
                case "forklift":
                    Line(true, 3, 17, 3, 9, 6, 5, 10, 5, 12, 9, 12, 17);
                    Line(false, 15, 3, 15, 20, 22, 20);
                    Circle(6, 19, 2);
                    Circle(11, 19, 1.6f);
                    break;
                case "warehouse":
                    Line(false, 3, 21, 3, 8, 12, 3, 21, 8, 21, 21);
                    Line(true, 7, 13, 17, 13, 17, 21, 7, 21);
                    Line(false, 7, 17, 17, 17);
                    break;
                case "battery":
                    Line(true, 2, 7, 18, 7, 18, 17, 2, 17);
                    Line(false, 21, 10, 21, 14);
                    Line(false, 11, 8, 8, 12, 12, 12, 9, 16);
                    break;
                case "grid":
                    Line(true, 3, 3, 21, 3, 21, 21, 3, 21);
                    Line(false, 12, 3, 12, 21);
                    Line(false, 3, 12, 21, 12);
                    break;
                case "parking":
                    Line(true, 3, 3, 21, 3, 21, 21, 3, 21);
                    p.BeginPath();
                    p.MoveTo(V(9, 17));
                    p.LineTo(V(9, 7));
                    p.LineTo(V(13, 7));
                    p.Arc(V(13, 10), 3 * k, Angle.Degrees(270), Angle.Degrees(90), ArcDirection.Clockwise);
                    p.LineTo(V(9, 13));
                    p.Stroke();
                    break;
                case "door":
                    Line(false, 3, 20, 21, 20);
                    Line(false, 6, 20, 6, 4, 18, 4, 18, 20);
                    Circle(15, 12, 0.8f);
                    break;
                case "hardhat":
                    p.BeginPath();
                    p.MoveTo(V(4, 15));
                    p.Arc(V(12, 15), 8 * k, Angle.Degrees(180), Angle.Degrees(360), ArcDirection.Clockwise);
                    p.Stroke();
                    Line(true, 2, 15, 22, 15, 22, 18, 2, 18);
                    Line(false, 12, 7, 12, 12);
                    break;
                case "building":
                    Line(true, 5, 21, 5, 3, 15, 3, 15, 21);
                    Line(false, 15, 9, 20, 9, 20, 21);
                    Line(false, 2, 21, 22, 21);
                    Line(false, 8, 7, 12, 7);
                    Line(false, 8, 11, 12, 11);
                    Line(false, 8, 15, 12, 15);
                    break;
                case "snowflake":
                    Line(false, 12, 3, 12, 21);
                    Line(false, 4.2f, 7.5f, 19.8f, 16.5f);
                    Line(false, 4.2f, 16.5f, 19.8f, 7.5f);
                    break;
                case "flame":
                    p.BeginPath();
                    p.MoveTo(V(12, 3));
                    p.BezierCurveTo(V(16, 8), V(19, 11), V(18, 15));
                    p.BezierCurveTo(V(17, 19), V(14, 21), V(12, 21));
                    p.BezierCurveTo(V(10, 21), V(7, 19), V(6, 15));
                    p.BezierCurveTo(V(5, 11), V(9, 9), V(12, 3));
                    p.ClosePath();
                    p.Stroke();
                    break;
                case "bolt":
                    Line(true, 13, 2, 5, 13, 12, 13, 11, 22, 19, 10, 12, 10);
                    break;
            }
        }
    }

    /// <summary>
    /// The detail pages for things on the warehouse floor (the original PalletPanel, SlotPanel, StallPanel,
    /// ChargerPanel and GatePanel in panels/MiscPanels.tsx, ForkliftPanel, DockPanel and PersonPanel): the same
    /// sections, figures and wording, the same orders (FloorOrders) enabled and greyed by the same rules.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>The last order run from a floor page and when: one gesture gives one order (a double-click is one).</summary>
        string floorLastKey;
        float floorLastAt;

        static readonly Dictionary<TaskType, string> FLOOR_TASK_LABEL = new Dictionary<TaskType, string>
        {
            [TaskType.unload] = "Unload truck", [TaskType.putaway] = "Put away", [TaskType.pick] = "Pick order",
            [TaskType.load] = "Load truck", [TaskType.move] = "Move pallet", [TaskType.recount] = "Cycle count",
        };

        static readonly List<FloorOrders.Order> FloorNoOrders = new List<FloorOrders.Order>();

        /// <summary>The floor's pages for a selection (Detail's hook): true when one of them drew it.</summary>
        bool FloorDetail(VisualElement c, GameState s, GameCommands cmd)
        {
            switch (selected.kind)
            {
                case EntityKind.pallet: PalletPanel(c, s, cmd); return true;
                case EntityKind.forklift: ForkliftPanel(c, s, cmd); return true;
                case EntityKind.dock: DockPanel(c, s, cmd); return true;
                case EntityKind.charger: ChargerPanel(c, s, cmd); return true;
                case EntityKind.slot: SlotPanel(c, s); return true;
                case EntityKind.stall: StallPanel(c, s); return true;
                case EntityKind.gate: GatePanel(c, s); return true;
                case EntityKind.staff: PersonPanel(c, s, cmd); return true;
                default: return false;
            }
        }

        /// <summary>A link to another thing: its page opens and the camera glides to it (a shipment is tracked instead).</summary>
        Label FloorLink(string text, EntityRef e, int size = 12)
        {
            var normal = Ui.ToneColor(Tone.info);
            var l = Ui.T(text, size, normal, true, false);
            l.RegisterCallback<PointerEnterEvent>(_ => l.style.color = Ui.Ink);
            l.RegisterCallback<PointerLeaveEvent>(_ => l.style.color = normal);
            l.RegisterCallback<ClickEvent>(_ =>
            {
                if (e.kind == EntityKind.shipment) trackedShipment = e.id;
                Select(e, e.kind != EntityKind.shipment);
            });
            return l;
        }

        /// <summary>
        /// Why a forklift or a dock is held up, as the forklift and dock panels say it: "<b>Title.</b> detail", a link to
        /// the forklift at the root of it, and "What you can do: …" when there is something to do.
        /// </summary>
        void FloorWait(VisualElement c, WaitReason w)
        {
            if (w == null || string.IsNullOrEmpty(w.title)) return;
            var box = FloorUi.NoteBox(c, w.tone == Tone.bad ? Tone.bad : w.tone == Tone.warn ? Tone.warn : Tone.info);
            box.Add(Ui.T($"<b>{w.title}.</b> {w.detail}", 12, Ui.Ink));
            if (w.cause != null && w.cause.kind == EntityKind.forklift)
            {
                var link = FloorLink($"Show {w.cause.id}", w.cause);
                link.style.marginTop = 3;
                link.style.alignSelf = Align.FlexStart;
                box.Add(link);
            }
            if (!string.IsNullOrEmpty(w.action))
            {
                var act = Ui.T($"What you can do: {w.action}", 12, Ui.Ink);
                act.style.marginTop = 3;
                box.Add(act);
            }
        }

        /// <summary>False for the second press of the same order within half a second (the second click of a double-click).</summary>
        bool FloorOnce(string key)
        {
            float now = Time.unscaledTime;
            if (key == floorLastKey && now - floorLastAt < 0.5f) return false;
            floorLastKey = key;
            floorLastAt = now;
            return true;
        }

        /// <summary>
        /// Buttons for a list of orders built from live state (the original ActionButtons), in two columns (a long label
        /// takes the row) or one. A press builds the order again from the state as it is then, so it never runs stale.
        /// </summary>
        void FloorOrdersView(VisualElement parent, Func<GameState, List<FloorOrders.Order>> build, int columns = 2)
        {
            var list = build(runner.Net.Active.state);
            if (list.Count == 0) return;
            var grid = new VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.SpaceBetween;
            grid.style.marginTop = 2;
            foreach (var a in list)
            {
                string id = a.id;
                var b = Ui.Btn(a.label, null, a.primary, !a.disabled, string.IsNullOrEmpty(a.hint) ? a.label : $"{a.label}: {a.hint}");
                if (a.danger && !a.disabled) b.style.backgroundColor = Ui.ToneColor(Tone.bad) * new Color(1, 1, 1, 0.55f);
                b.style.whiteSpace = WhiteSpace.Normal;
                b.style.width = new Length(columns == 1 || a.label.Length > 20 ? 100 : 49, LengthUnit.Percent);
                b.style.marginTop = 6;
                Pad(b, 5, 9);
                b.clickable.clickedWithEventInfo += evt =>
                {
                    // one order per gesture: the second click of a double-click is dropped
                    if (evt is IPointerEvent pe && pe.clickCount > 1) return;
                    var now = build(runner.Net.Active.state).FindFirst(x => x.id == id);
                    if (now == null || now.disabled) return;
                    if (!FloorOnce($"{selected?.kind}:{selected?.id}:{id}")) return;
                    Run(now.run);
                };
                grid.Add(b);
            }
            parent.Add(grid);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Pallet

        void PalletPanel(VisualElement c, GameState s, GameCommands cmd)
        {
            string id = selected.id;
            var p = s.pallets[id];
            if (p == null)
            {
                FloorUi.Note(c, "This pallet has left the site.");
                return;
            }
            var L = GetLayout(s);
            var pr = Products.Product(p.sku);
            string where;
            Tone whereTone = Tone.info;
            EntityRef locRef;
            switch (p.loc)
            {
                case PalletInSlot ps:
                {
                    var def = L.slots[ps.slotId];
                    locRef = new EntityRef(EntityKind.slot, ps.slotId);
                    if (def?.kind == SlotKind.rack)
                    {
                        where = def.label;
                        whereTone = Tone.good;
                    }
                    else if (def?.kind == SlotKind.sort)
                    {
                        where = def.label;
                        whereTone = p.sorted == true ? Tone.info : Tone.warn;
                    }
                    else
                    {
                        where = def != null ? $"Staging lane · Dock {(def.dockId != null ? Describe.Slice(def.dockId, 1) : "?")}" : ps.slotId;
                        whereTone = Tone.warn;
                    }
                    break;
                }
                case PalletOnTruck pt:
                    where = $"On {pt.truckId}";
                    locRef = new EntityRef(EntityKind.truck, pt.truckId);
                    break;
                case PalletOnConveyor pc:
                    where = $"On the conveyor from {Describe.DoorName(s, pc.dockId)}";
                    whereTone = Tone.accent;
                    locRef = new EntityRef(EntityKind.dock, pc.dockId);
                    break;
                case PalletOnForklift pf:
                    where = $"On {pf.forkliftId}";
                    whereTone = Tone.accent;
                    locRef = new EntityRef(EntityKind.forklift, pf.forkliftId);
                    break;
                default:
                {
                    var m = p.loc is PalletWithStaff pw ? s.staff?[pw.memberId] : null;
                    where = $"Pushed by {m?.name ?? "a sorter"} to a holding row";
                    whereTone = Tone.accent;
                    locRef = new EntityRef(EntityKind.slot, m?.pushTo ?? L.sortSlotIds.At(0) ?? "");
                    break;
                }
            }
            var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
            var task = !string.IsNullOrEmpty(p.taskId) ? s.tasks[p.taskId] : null;
            // (a hub stores in holding rows, and its sorters push a scanned cage there; a damaged one goes to the repack bench first)
            var inSlot = p.loc as PalletInSlot;
            string destination = L.hub ? "A holding row" : "Rack storage";
            if (sh?.type == ShipmentType.outbound) destination = $"Order #{sh.id} → {sh.destination}";
            else if (inSlot != null && L.slots[inSlot.slotId]?.kind == SlotKind.rack) destination = L.hub ? "In a holding row (available for orders)" : "Stored (available for orders)";
            else if (!string.IsNullOrEmpty(task?.destSlot)) destination = $"Put away → {L.slots[task.destSlot]?.label ?? "rack"}";
            else if (inSlot != null && L.slots[inSlot.slotId]?.kind == SlotKind.sort)
                destination = p.sorted != true ? "Waiting for a sorter to scan it" : L.hub ? (p.damaged ? "Scanned: a sorter takes it to the repack bench next" : "Scanned: a sorter pushes it to a holding row next") : "Sorted and labelled: put-away next";
            else if (p.loc is PalletOnConveyor onBelt)
                destination = !string.IsNullOrEmpty(onBelt.lane) ? $"Sorting area → {L.slots[onBelt.lane]?.label ?? "a sort lane"}" : "Sorting area (a sort lane is found as it gets there)";
            string storage = Products.STORAGE_LABEL[pr.storage];
            string received = p.receivedAt >= 0 ? Format.ClockString(p.receivedAt) : $"{Format.FmtDuration(Format.GameMinutes(-p.receivedAt))} before shift";
            string mover = task?.forkliftId;

            FloorUi.Head(c, "package", Tone.warn, $"Pallet · {storage}", p.id, $"{pr.name} · {p.sku}", where, whereTone);
            if (p.damaged) FloorUi.Note(c, "Damaged in handling. Shipping it risks a claim from the customer.", Tone.bad);
            var block = FloorUi.Block(c);
            var fig = Ui.Row(10);
            var figText = new VisualElement();
            figText.Add(Ui.T($"{Js.S(p.units)} units", 15, Ui.Ink, true));
            figText.Add(Ui.T($"{pr.category} · {Format.FmtWeight(p.units * pr.unitWeight)} · {Format.FmtMoney(p.units * pr.unitValue)}", 11, Ui.Faint));
            Ui.Kids(fig, FloorUi.Swatch(p.sku, 34), Ui.Grow(figText));
            block.Add(fig);

            // repack or recount: still on offer once the decision card has gone; a greyed one says why in words, not only on hover
            var fixes = FloorOrders.PalletFixActions(s, p, cmd);
            if (fixes.Count > 0)
            {
                var put = Ui.Section(c, "Put it right");
                FloorOrdersView(put, st => st.pallets[id] != null ? FloorOrders.PalletFixActions(st, st.pallets[id], cmd) : FloorNoOrders, 1);
                var seen = new HashSet<string>();
                foreach (var a in fixes)
                    if (a.disabled && !string.IsNullOrEmpty(a.hint) && seen.Add(a.hint)) FloorUi.Hint(put, a.hint);
            }

            var det = Ui.Section(c, "Details");
            FloorUi.Kv(det, "SKU", p.sku);
            bool off = p.recordedUnits != p.units;
            FloorUi.Kv(det, "Quantity", off ? $"{Js.S(p.units)} counted · {Js.S(p.recordedUnits)} on record" : $"{Js.S(p.units)} units", off ? Tone.warn : (Tone?)null);
            FloorUi.Kv(det, "Location", FloorLink(where, locRef));
            FloorUi.Kv(det, "Destination", destination);
            if (sh != null) FloorUi.Kv(det, "Shipment", FloorLink($"#{sh.id}", new EntityRef(EntityKind.shipment, sh.id)));
            if (!string.IsNullOrEmpty(mover)) FloorUi.Kv(det, "Being moved by", FloorLink(mover, new EntityRef(EntityKind.forklift, mover)));
            FloorUi.Kv(det, "Lot", p.lot ?? "");
            FloorUi.Kv(det, "Received", received);
            FloorUi.Kv(det, "Storage type", storage);

            // with no pick-up button to offer, say why instead of offering the other way ("Or …") on its own
            var move = Ui.Section(c, "Move it");
            FloorOrdersView(move, st => st.pallets[id] != null ? FloorOrders.PalletPickActions(st, st.pallets[id], cmd, e => Select(e, false)) : FloorNoOrders, 1);
            string noPick = FloorOrders.PalletPickBlocked(s, p);
            FloorUi.Hint(move, !string.IsNullOrEmpty(noPick) ? noPick : "Or select a forklift and right-click this pallet.");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Rack / staging slot

        void SlotPanel(VisualElement c, GameState s)
        {
            var L = GetLayout(s);
            string id = selected.id;
            var def = L.slots[id];
            var state = s.slots[id];
            if (def == null || state == null)
            {
                FloorUi.Note(c, "Unknown location.");
                return;
            }
            var p = !string.IsNullOrEmpty(state.palletId) ? s.pallets[state.palletId] : null;
            var task = !string.IsNullOrEmpty(state.reservedBy) ? s.tasks[state.reservedBy] : null;
            string reservedBy = task != null ? (task.forkliftId ?? "a queued job") : null;
            bool reserved = !string.IsNullOrEmpty(reservedBy);
            string zone = def.zone == SlotZone.general ? "General storage" : def.zone == SlotZone.cold ? "Cold room" : "Hazard cage";
            // (the original reads a missing dock as "undefined" here; the pallet panel's "?" is used for it)
            string eyebrow = def.kind == SlotKind.rack ? $"Rack position · {zone}" : def.kind == SlotKind.sort ? "Sorting area" : $"Staging lane · Dock {(def.dockId != null ? Describe.Slice(def.dockId, 1) : "?")}";
            string subtitle = def.kind == SlotKind.rack ? $"Level {def.level + 1}" : def.kind == SlotKind.sort ? "Deliveries wait here to be scanned and labelled by a sorter" : "Floor position by the dock door";
            FloorUi.Head(c, "grid", Tone.neutral, eyebrow, def.label, subtitle, p != null ? "Occupied" : reserved ? "Reserved" : "Empty", p != null ? Tone.info : reserved ? Tone.warn : Tone.good);
            var body = Ui.Section(c, "Contents");
            if (p != null)
            {
                var r = Ui.Row(8);
                r.style.marginTop = 4;
                Ui.Kids(r, FloorUi.Swatch(p.sku), Ui.Grow(FloorLink(Products.Product(p.sku).name, new EntityRef(EntityKind.pallet, p.id))), Ui.T($"{Js.S(p.units)} units", 12, Ui.Ink, true, false));
                body.Add(r);
            }
            else FloorUi.Sub(body, reserved ? $"Reserved: {reservedBy} is bringing a pallet." : "Free for a pallet.");
            FloorUi.Hint(c, "Select a forklift that is carrying a pallet, then right-click this position to store it here.");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Staging bay (yard)

        void StallPanel(VisualElement c, GameState s)
        {
            int idx = int.TryParse(selected.id, out var n) ? n : -1;
            string tid = idx >= 0 && idx < s.stalls.Count && !string.IsNullOrEmpty(s.stalls[idx]) ? s.stalls[idx] : null;
            var t = tid != null ? s.trucks[tid] : null;
            int used = s.stalls.Count(x => !string.IsNullOrEmpty(x));
            FloorUi.Head(c, "parking", Tone.neutral, "Truck staging", $"Staging bay {idx + 1}", $"{used}/{s.stalls.Count} bays in use", tid != null ? "Occupied" : "Free", tid != null ? Tone.warn : Tone.good);
            var body = Ui.Section(c, "Parked here");
            if (tid != null)
            {
                FloorUi.Kv(body, "Truck", FloorLink(tid, new EntityRef(EntityKind.truck, tid)));
                FloorUi.Kv(body, "Status", t != null ? Describe.TRUCK_STATUS_LABEL[t.status] : "");
                if (!string.IsNullOrEmpty(t?.note)) FloorUi.Kv(body, "Note", t.note);
            }
            else FloorUi.Sub(body, "Nobody. Trucks wait here when every dock is busy.");
            FloorUi.Hint(c, "Select a truck at the gate or a dock and right-click a staging bay to park it.");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Charger

        void ChargerPanel(VisualElement c, GameState s, GameCommands cmd)
        {
            string id = selected.id;
            var ch = s.chargers[id];
            if (ch == null)
            {
                FloorUi.Note(c, "Unknown charger.");
                return;
            }
            var f = !string.IsNullOrEmpty(ch.forkliftId) ? s.forklifts[ch.forkliftId] : null;
            int fast = s.upgrades.Get(UpgradeId.fastCharger);
            FloorUi.Head(c, "battery", Tone.good, "Charging bay", $"Charger {id}", fast > 0 ? $"High-output charger · level {fast}" : "Standard charger", f != null ? "Charging" : "Free", f != null ? Tone.warn : Tone.good);
            if (f != null)
            {
                double battery = JsMath.Round(f.battery);
                var block = FloorUi.Block(c);
                FloorUi.BlockHead(block, FloorLink(f.id, new EntityRef(EntityKind.forklift, f.id)), null);
                var meter = Ui.Row(6);
                meter.tooltip = $"Battery {Js.S(battery)}% (charging)";
                Ui.Kids(meter, Ui.Bar(battery / 100, battery < 20 ? Tone.bad : battery < 40 ? Tone.warn : Tone.good, 54), new FloorGlyph("bolt", Ui.Ink, 13), Ui.T($"{Js.S(battery)}%", 11, Ui.Ink, true, false));
                block.Add(meter);
            }
            var today = Ui.Section(c, "Today");
            FloorUi.Kv(today, "Charging sessions", Js.S(ch.sessionsToday));
            FloorUi.Kv(today, "Energy delivered", $"{Js.S(JsMath.Round(ch.energyToday))} kWh");
            var acts = Ui.Section(c, "Actions");
            FloorOrdersView(acts, st => FloorOrders.ChargerActions(st, id, cmd), 1);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Gate

        void GatePanel(VisualElement c, GameState s)
        {
            string entry = s.gate.entryTruck;
            var road = s.trucks.Values.Filter(t => t.spawned && (t.status == TruckStatus.approaching || t.status == TruckStatus.waitingAtGate));
            bool busy = !string.IsNullOrEmpty(entry);
            FloorUi.Head(c, "door", Tone.neutral, "Site entrance", "Main gate", "Check-in barrier and exit lane", busy ? $"{entry} checking in" : "Clear", busy ? Tone.warn : Tone.good);
            var at = Ui.Section(c, "At the gate", $"{road.Count} truck{(road.Count == 1 ? "" : "s")}");
            if (road.Count == 0) FloorUi.Sub(at, "No trucks approaching.");
            foreach (var t in road)
            {
                var r = Ui.Row(6);
                r.style.marginTop = 4;
                Ui.Kids(r, FloorLink(t.id, new EntityRef(EntityKind.truck, t.id)), Ui.Grow(Ui.T(Carriers.Carrier(t.carrierId).name, 11, Ui.Faint, false, false)), Ui.Chip(Describe.TRUCK_STATUS_LABEL[t.status], Tone.info));
                at.Add(r);
            }
            var today = Ui.Section(c, "Today");
            FloorUi.Kv(today, "Inbound trucks received", Js.S(s.metrics.inboundTrucksToday));
            FloorUi.Kv(today, "Outbound trucks dispatched", Js.S(s.metrics.outboundTrucksToday));
            FloorUi.Hint(c, "Select a truck and right-click the gate to send it off site.");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Forklift

        void ForkliftPanel(VisualElement c, GameState s, GameCommands cmd)
        {
            string id = selected.id;
            var f = s.forklifts[id];
            if (f == null)
            {
                FloorUi.Note(c, "This forklift is no longer in the fleet.");
                return;
            }
            var L = GetLayout(s);
            var task = !string.IsNullOrEmpty(f.taskId) ? s.tasks[f.taskId] : null;
            var carried = !string.IsNullOrEmpty(f.carried) ? s.pallets[f.carried] : null;
            var taskPallet = !string.IsNullOrEmpty(task?.palletId) ? s.pallets[task.palletId] : null;
            string Where(TaskEndpoint ep)
            {
                switch (ep)
                {
                    case null: return "";
                    case EndpointTruck et: return et.truckId;
                    case EndpointSlot es: return L.slots[es.slotId]?.label ?? es.slotId;
                    case EndpointStorage _: return "storage";
                    case EndpointOutbound eo: return $"order {eo.shipmentId}";
                    default: return "";
                }
            }
            bool charging = !string.IsNullOrEmpty(f.chargerId) && f.steps.Any(x => x is StepCharge);
            var driver = StaffSystem.Crewed(s, f) ? StaffSystem.DriverOf(s, f) : null;
            double battery = JsMath.Round(f.battery);
            string taskType = task != null ? FLOOR_TASK_LABEL[task.type] : "";
            string taskFrom = Where(task?.from);
            string taskTo = !string.IsNullOrEmpty(task?.destSlot) ? L.slots[task.destSlot]?.label ?? "" : Where(task?.to);
            string carriedSku = carried?.sku ?? taskPallet?.sku;
            double carriedUnits = carried?.units ?? taskPallet?.units ?? 0;
            string palletId = carried?.id ?? taskPallet?.id;
            bool holding = f.steps.At(f.stepIndex) is StepHold;

            FloorUi.Head(c, "forklift", Tone.warn, $"Forklift · {f.homeZone}", f.id, $"{f.@operator} · {f.model}", Describe.ForkliftStatusLabel(s, f), Describe.FORKLIFT_STATUS_TONE[f.status]);
            FloorUi.Hint(c, Describe.ForkliftActivity(s, f, L), 6);

            var block = FloorUi.Block(c);
            FloorUi.BlockHead(block, Ui.T(charging ? $"Charging at {f.chargerId}" : "Battery", 12, Ui.Muted, false, false), $"{Js.S(battery)}%");
            block.Add(Ui.Bar(battery / 100, battery < 20 ? Tone.bad : battery < 40 ? Tone.warn : Tone.good));

            FloorWait(c, Waiting.ForkliftWait(s, f));
            if (holding) FloorUi.Note(c, "Holding a pallet for your orders: right-click an empty rack slot to store it, or a dock to deliver it.");

            if (taskType != "")
            {
                var job = Ui.Section(c, "Current job", taskType);
                if (!string.IsNullOrEmpty(palletId) && carriedSku != null)
                {
                    var link = Ui.Row(6);
                    Ui.Kids(link, FloorUi.Swatch(carriedSku, 16), FloorLink(palletId, new EntityRef(EntityKind.pallet, palletId)));
                    FloorUi.Kv(job, "Pallet", link);
                }
                if (carriedSku != null) FloorUi.Kv(job, "Product", $"{Products.Product(carriedSku).name} · {Js.S(carriedUnits)} units");
                if (taskFrom != "") FloorUi.Kv(job, "From", taskFrom);
                if (taskTo != "") FloorUi.Kv(job, "To", taskTo);
                if (!string.IsNullOrEmpty(task.truckId)) FloorUi.Kv(job, "Truck", FloorLink(task.truckId, new EntityRef(EntityKind.truck, task.truckId)));
                if (!string.IsNullOrEmpty(f.waitingFor))
                {
                    // (the original's replace(':', ' '): the first colon only)
                    int colon = f.waitingFor.IndexOf(':');
                    FloorUi.Kv(job, "Waiting for", colon < 0 ? f.waitingFor : f.waitingFor.Substring(0, colon) + " " + f.waitingFor.Substring(colon + 1), Tone.warn);
                }
            }

            var det = Ui.Section(c, "Details");
            FloorUi.Kv(det, "Cargo", carried != null ? $"1 / 1 pallet ({carried.id})" : "0 / 1 pallet");
            FloorUi.Kv(det, "Efficiency", $"{Js.S(JsMath.Round(f.efficiency * 100))}%");
            FloorUi.Kv(det, "Moves today", Js.S(f.movesToday));
            FloorUi.Kv(det, "Distance today", $"{Js.S(JsMath.Round(f.distanceToday))} m");
            FloorUi.Kv(det, "Speed", Format.FmtSpeedKmh(JsMath.Round(Math.Abs(f.speed) * 10) / 10));
            if (driver != null) FloorUi.Kv(det, "Operator", FloorLink($"{f.@operator} · {driver.shift} shift", new EntityRef(EntityKind.staff, f.driverId)));
            else FloorUi.Kv(det, "Operator", "Nobody aboard");
            if (driver != null) FloorUi.Kv(det, "Operator skill", $"{Staff.SkillLabel(Staff.SkillLevel(driver.xp))} · {StaffSystem.TraitOf(driver).label}");
            FloorUi.Kv(det, "Control", f.manual ? "Your orders" : "Automatic dispatch");

            var orders = Ui.Section(c, "Orders");
            FloorOrdersView(orders, st => st.forklifts[id] != null ? FloorOrders.ForkliftActions(st, st.forklifts[id], cmd) : FloorNoOrders);
            FloorUi.Hint(orders, "Right-click a pallet to pick it up, a rack slot to store it, a dock to deliver it, or the floor to drive there.");

            var service = Ui.Section(c, "Service");
            var priority = ServiceAdviceViews.ServicePriority(s, f);
            FloorUi.Note(service, $"<b>Advice:</b> {priority.text}", priority.tone == Tone.warn ? Tone.warn : Tone.info);
            FloorUi.Hint(service,
                $"{Maintenance.ServiceLine(s, f)} A service takes it off the floor for {Js.S(SERVICE.minutes)} minutes; for two days after, about half of the faults that would stop it are caught first. " +
                "Tonight's rate is lower, and it starts once the forklift is free. Faults fall on forklifts at random, whoever works hardest, so the advice weighs when a forklift down would hurt rather than which one. " +
                "The Fleet list (Overview, Forklifts) has the advice for the whole fleet.");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dock (a loading dock, or a hub's inbound door)

        void DockPanel(VisualElement c, GameState s, GameCommands cmd)
        {
            string id = selected.id;
            var d = s.docks[id];
            if (d == null)
            {
                FloorUi.Note(c, "Unknown dock.");
                return;
            }
            var L = GetLayout(s);
            var a = Describe.DockActivity(s, id);
            var t = a.truck;
            var sh = t != null ? s.shipments[t.shipmentId] : null;
            double? progress = a.progress == null ? (double?)null : JsMath.Round(a.progress.Value * 100) / 100;
            string truckStatus = t != null ? Describe.TRUCK_STATUS_LABEL[t.status] : "";
            string cargo = t != null && sh != null ? (t.direction == TruckDirection.inbound ? $"{sh.totalPallets - t.cargo.Count}/{sh.totalPallets}" : $"{t.cargo.Count}/{sh.totalPallets}") : "";
            string offlineUntil = d.status == DockStatus.offline ? Format.ClockString(d.offlineUntil) : "";
            bool repairing = Helpers.DockRepairing(s, d);
            bool sortingArea = Sites.EffectiveFixtures(s).sortingArea;
            // cages and pallets from this door on the line now, and the seconds the crew takes for each (a dock checker there, or the driver alone)
            int onBelt = d.conveyor != null ? ConveyorSystem.OnConveyors(s).Count(x => x.loc is PalletOnConveyor pc && pc.dockId == id) : 0;
            string crew = d.conveyor != null ? (StaffSystem.CheckerAt(s, id) != null ? "checker" : "driver") : null;
            double perItem = d.conveyor != null ? JsMath.Round(Conveyors.CONVEYOR.unloadSeconds / ConveyorSystem.CrewPace(s, id) * 10) : 0;

            FloorUi.Head(c, "warehouse", d.status == DockStatus.offline ? Tone.bad : Tone.info, $"{(d.side == DockSide.north ? "Inbound door" : "Loading dock")} · {Sites.SiteDef(s.siteId).code}", DockName(d),
                $"{Describe.DOCK_STATUS_LABEL[d.status]} · {d.trucksToday} truck{(d.trucksToday == 1 ? "" : "s")} today", a.label, a.tone);

            if (offlineUntil != "")
            {
                FloorUi.Note(c, repairing
                    ? $"Door fault: the dock is back at {offlineUntil}. Trucks can’t use it until then."
                    : $"Door fault: the dock is offline until {offlineUntil}, or about {Format.FmtDuration(Format.GameMinutes(DOCK_REPAIR.seconds))} after you pay {Format.FmtMoney(DOCK_REPAIR.cost)} for a repair crew. Trucks can’t use it until then.", Tone.bad);
            }

            FloorWait(c, Waiting.DockWait(s, id));

            if (t != null)
            {
                var block = FloorUi.Block(c);
                var who = Ui.Row(4);
                Ui.Kids(who, FloorLink(t.id, new EntityRef(EntityKind.truck, t.id)), Ui.T($"· {Carriers.Carrier(t.carrierId).name}", 12, Ui.Muted, false, false));
                FloorUi.BlockHead(block, who, cargo != "" ? $"{cargo} pallets" : truckStatus);
                if (progress != null) block.Add(Ui.Bar(progress.Value, Tone.good));
                else FloorUi.Sub(block, truckStatus);
            }

            if (d.conveyor != null)
            {
                bool fitting = d.conveyor == DockConveyor.fitting;
                var conv = Ui.Section(c, "Inbound conveyor", fitting ? "being fitted" : $"{onBelt} on the line");
                if (fitting) FloorUi.Hint(conv, "The fitters start once the door is clear: the truck at it gone, nothing left in its staging lane. No new trucks or orders are sent here meanwhile.", 2);
                else
                {
                    FloorUi.Hint(conv,
                        "Deliveries only. The dock crew lifts each cage or pallet off the truck onto the conveyor, which carries it " +
                        (d.side == DockSide.north ? "up behind the north wall and down into the sort hall" : "up over the aisle to the sorting area") + ": no forklift works this door. " +
                        (crew == "checker" ? $"The dock checker here unloads one every {Js.S(perItem)} game seconds." : $"With no dock checker here the driver unloads alone, one every {Js.S(perItem)} game seconds: a checker on the shift is about twice as quick."), 2);
                }
            }
            else if (d.side == DockSide.south)
            {
                var use = Ui.Section(c, "Use this dock for");
                FloorUi.Hint(use, "Orders only: a parcel hub's doors on the yard load the vans and lorries, and its deliveries come in at the inbound doors in the north wall.", 2);
            }
            else
            {
                var use = Ui.Section(c, "Use this dock for");
                var seg = Ui.Segmented(d.mode, new[] { (DockMode.any, "Both"), (DockMode.inbound, "Inbound"), (DockMode.outbound, "Outbound") }, m =>
                {
                    // the original changes the mode without a word
                    var r = cmd.SetDockMode(id, m);
                    if (r != null && !r.ok) Toast("Not possible", r.message, NotificationSeverity.warning);
                    else if (r != null) Sound(SoundId.click);
                    panelDirty = true;
                });
                string[] titles = { "Inbound and outbound trucks", "Only receiving", "Only shipping" };
                for (int i = 0; i < seg.childCount && i < titles.Length; i++) seg[i].tooltip = titles[i];
                seg.style.marginTop = 4;
                use.Add(seg);
                FloorUi.Hint(use, "The yard autopilot respects this. Your own assignments can still use any dock." + (sortingArea ? " A conveyor (Actions below) carries this door’s deliveries straight to the sorting area." : ""));
            }

            var queue = Ui.Section(c, "Queue", d.queue.Count > 0 ? $"{d.queue.Count} waiting" : "empty");
            if (d.queue.Count == 0) FloorUi.Sub(queue, "No trucks queued for this dock.");
            for (int i = 0; i < d.queue.Count; i++)
            {
                string tid = d.queue[i];
                var qt = s.trucks[tid];
                var r = Ui.Row(8);
                r.style.marginTop = 4;
                Ui.Kids(r, Ui.T($"{i + 1}.", 12, Ui.Muted, false, false), Ui.Grow(FloorLink(tid, new EntityRef(EntityKind.truck, tid))), Ui.Chip(qt != null ? Describe.TRUCK_STATUS_LABEL[qt.status] : "", Tone.warn));
                queue.Add(r);
            }
            var schedule = Ui.T("Dock schedule: what is coming", 12, Ui.ToneColor(Tone.info), true, false);
            schedule.style.marginTop = 8;
            Ui.Clickable(schedule, () => ShowTab(HudTab.schedule), "Booked arrivals you can move to quieter quarter-hours (B)");
            queue.Add(schedule);

            if (d.conveyor == null) DockLane(c, s, L, id);

            var acts = Ui.Section(c, "Actions");
            FloorOrdersView(acts, st => st.docks[id] != null ? FloorOrders.DockActions(st, st.docks[id], cmd) : FloorNoOrders, 1);

            var stats = Ui.Section(c, "Stats");
            FloorUi.Kv(stats, "Trucks today", Js.S(d.trucksToday));
            FloorUi.Kv(stats, "Mode", d.conveyor == DockConveyor.fitted ? "Inbound · conveyor" : d.mode == DockMode.any ? "Inbound & outbound" : $"{d.mode} only");
            if (d.side != null) FloorUi.Kv(stats, "Wall", d.side == DockSide.north ? "North (the inbound yard)" : "South (the yard)");
        }

        /// <summary>The dock's staging lane: a cell per position (a pallet's swatch opens it), and the pallets staged by product.</summary>
        void DockLane(VisualElement c, GameState s, SiteLayout L, string dockId)
        {
            var def = L.docks.Find(x => x.id == dockId);
            var lane = def?.stageSlots ?? new List<string>();
            int used = 0;
            var counts = new List<(string sku, int n)>();
            foreach (var sid in lane)
            {
                var pid = s.slots[sid]?.palletId;
                var p = !string.IsNullOrEmpty(pid) ? s.pallets[pid] : null;
                if (p == null) continue;
                used++;
                int k = counts.FindIndex(x => x.sku == p.sku);
                if (k < 0) counts.Add((p.sku, 1));
                else counts[k] = (p.sku, counts[k].n + 1);
            }
            var body = Ui.Section(c, "Staging lane", $"{used}/{lane.Count} pallets");
            var grid = new VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.marginTop = 4;
            grid.style.marginBottom = 8;
            for (int i = 0; i < lane.Count; i++)
            {
                string sid = lane[i];
                var slot = s.slots[sid];
                var p = !string.IsNullOrEmpty(slot?.palletId) ? s.pallets[slot.palletId] : null;
                var cell = new VisualElement();
                cell.style.width = new Length(23.5f, LengthUnit.Percent);
                cell.style.height = 32;
                if (i % 4 != 3) cell.style.marginRight = new Length(2f, LengthUnit.Percent);
                if (i >= 4) cell.style.marginTop = 5;
                cell.style.alignItems = Align.Center;
                cell.style.justifyContent = Justify.Center;
                Ui.Round(cell, 8);
                bool reserved = !string.IsNullOrEmpty(slot?.reservedBy);
                Color edge = p != null ? new Color(1, 1, 1, 0.12f) : reserved ? Ui.ToneColor(Tone.info) : new Color(1, 1, 1, 0.2f);
                cell.style.borderTopWidth = cell.style.borderBottomWidth = cell.style.borderLeftWidth = cell.style.borderRightWidth = 1.5f;
                cell.style.borderTopColor = cell.style.borderBottomColor = cell.style.borderLeftColor = cell.style.borderRightColor = edge;
                if (p != null)
                {
                    cell.style.backgroundColor = Ui.Card;
                    cell.Add(FloorUi.Swatch(p.sku, 20));
                    string pid = p.id;
                    Ui.Clickable(cell, () => Select(new EntityRef(EntityKind.pallet, pid)), $"{Products.Product(p.sku).name}{(!string.IsNullOrEmpty(p.shipmentId) ? $" · {p.shipmentId}" : "")}");
                }
                else
                {
                    cell.Add(Ui.T($"{i + 1}", 11, reserved ? Ui.ToneColor(Tone.info) : Ui.Faint, true, false));
                    cell.tooltip = reserved ? "Reserved for an incoming pallet" : $"Position {i + 1}: empty";
                }
                grid.Add(cell);
            }
            body.Add(grid);
            if (used == 0)
            {
                FloorUi.Sub(body, "Nothing staged. Outbound orders are picked to this lane before their truck docks.");
                return;
            }
            foreach (var (sku, n) in counts)
            {
                var r = Ui.Row(8);
                r.style.marginTop = 3;
                Ui.Kids(r, FloorUi.Swatch(sku, 16), Ui.Grow(Ui.T(Products.Product(sku).name, 12, Ui.Ink, false, false)), Ui.T($"{n} pallet{(n == 1 ? "" : "s")}", 12, Ui.Ink, true, false));
                body.Add(r);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Member of staff

        void PersonPanel(VisualElement c, GameState s, GameCommands cmd)
        {
            var v = StaffViews.Person(s, selected.id);
            if (v == null)
            {
                FloorUi.Note(c, "This person is no longer on the payroll.");
                return;
            }
            double cash = JsMath.Round(s.economy.cash);
            Tone roleTone = v.role == StaffRole.@operator ? Tone.warn : v.role == StaffRole.checker ? Tone.good : v.role == StaffRole.clerk ? Tone.info : Tone.accent;
            FloorUi.Head(c, !string.IsNullOrEmpty(v.officeText) ? "building" : "hardhat", roleTone, $"{v.roleLabel} · {v.id}", v.name, $"{v.shiftLabel} · {v.hours}", v.status, v.tone);
            FloorUi.Hint(c, v.activity, 6);
            if (!string.IsNullOrEmpty(v.officeText)) FloorUi.Note(c, v.officeText);
            if (!string.IsNullOrEmpty(v.dismissed)) FloorUi.Note(c, v.dismissed, Tone.warn);

            var skills = Ui.Section(c, "Skills", !string.IsNullOrEmpty(v.learnText) ? v.learnText : null);
            var block = FloorUi.Block(skills);
            block.style.marginTop = 4;
            var level = Ui.Row(7);
            Ui.Kids(level, Ui.T(v.levelLabel, 12, Ui.Ink, true, false), FloorUi.Pips(v.level, v.levelLabel));
            FloorUi.BlockHead(block, level, v.progressText, true);
            block.Add(Ui.Bar(v.progress, v.level == 3 ? Tone.good : Tone.info));
            var skillText = Ui.T(v.skillText, 11, Ui.Faint);
            skillText.style.marginTop = 6;
            block.Add(skillText);
            if (!string.IsNullOrEmpty(v.trait)) FloorUi.Kv(skills, "Trait", Ui.Chip(v.trait, Tone.accent));
            if (!string.IsNullOrEmpty(v.traitText)) FloorUi.Hint(skills, v.traitText, 4);
            if (v.trainCost != null && string.IsNullOrEmpty(v.dismissed))
            {
                double cost = v.trainCost.Value;
                bool affordable = cash >= cost;
                string pid = v.id;
                var train = Ui.Btn($"Train to {v.trainTo} · {Format.FmtMoney(cost)}", null, affordable, affordable, affordable ? null : $"Need {Format.FmtMoney(cost - cash)} more");
                train.style.marginTop = 8;
                Pad(train, 5, 9);
                train.clickable.clickedWithEventInfo += evt =>
                {
                    // the second click of a double-click would train the next level too
                    if (evt is IPointerEvent pe && pe.clickCount > 1) return;
                    if (!FloorOnce($"train:{pid}")) return;
                    Run(() => Warned(cmd.TrainStaff(pid)));
                };
                skills.Add(train);
            }

            var det = Ui.Section(c, "Details");
            var role = Ui.Row(6);
            Ui.Kids(role, FloorUi.Vest(v.vest), Ui.T(v.roleLabel, 12, Ui.Ink, true, false));
            FloorUi.Kv(det, "Role", role);
            foreach (var post in v.post)
                FloorUi.Kv(det, post.kind == EntityKind.forklift ? "Forklift" : post.kind == EntityKind.dock ? "Dock" : "Truck", FloorLink(post.label, new EntityRef(post.kind, post.id)));
            FloorUi.Kv(det, "On site for", v.onSiteFor);
            FloorUi.Kv(det, "Pay", $"${Js.Fixed(v.wage, 2)} per hour");

            var crewBody = Ui.Section(c, "Crew");
            var open = Ui.T("Open the Staff tab", 12, Ui.ToneColor(Tone.info), true, false);
            Ui.Clickable(open, () => ShowTab(HudTab.staff));
            crewBody.Add(open);
        }
    }
}
