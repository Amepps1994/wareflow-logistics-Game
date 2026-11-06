using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// What the panel shows for a thing picked in the world or from a list (the original TruckPanel, ForkliftPanel,
    /// DockPanel, PersonPanel and ShipmentPanel): its state in the original HUD's words (Sim/UiModel), why it is held up
    /// when it is, and its orders.
    /// </summary>
    public sealed partial class Hud
    {
        void Detail(VisualElement c, GameState s)
        {
            var cmd = runner.Commands;
            // the warehouse floor's pages (HudSelectionFloor): pallet, forklift, dock, charger, slot, staging bay, gate, person
            if (FloorDetail(c, s, cmd)) return;
            switch (selected.kind)
            {
                case EntityKind.truck: TruckPanel(c, s, cmd); break;
                case EntityKind.forklift: ForkliftDetail(c, s, cmd); break;
                case EntityKind.dock: DockDetail(c, s, cmd); break;
                case EntityKind.staff: PersonDetail(c, s, cmd); break;
                case EntityKind.shipment: ShipmentPanel(c, s); break;
                case EntityKind.tractor: TractorPanel(c, s, cmd); break;
                // the warehouse's own details are the Overview page (the original RightPanel's Detail default)
                case EntityKind.warehouse:
                case EntityKind.site:
                    Overview(c, s);
                    break;
                default:
                    Head(c, Describe.EntityLabel(s, selected), "", null, Tone.neutral);
                    break;
            }
        }

        static void Gone(VisualElement c, string text) => Ui.Add(c, text, 13, Ui.Muted).style.marginTop = 10;

        /// <summary>The title block: a name, a line under it and a status chip.</summary>
        static void Head(VisualElement c, string title, string sub, string chip, Tone tone)
        {
            var r = Ui.Row();
            r.style.marginTop = 8;
            var col = new VisualElement();
            col.Add(Ui.T(title, 17, Ui.Ink, true));
            if (!string.IsNullOrEmpty(sub)) col.Add(Ui.T(sub, 12, Ui.Muted));
            Ui.Kids(r, Ui.Grow(col), chip != null ? Ui.Chip(chip, tone) : null);
            c.Add(r);
        }

        /// <summary>A note in a tone: why something waits, and what can be done.</summary>
        void Reason(VisualElement c, WaitReason w)
        {
            if (w == null) return;
            var box = Ui.CardBox(w.tone);
            box.Add(Ui.T(w.title, 13, Ui.Ink, true));
            if (!string.IsNullOrEmpty(w.detail)) box.Add(Ui.T(w.detail, 12, Ui.Muted));
            if (!string.IsNullOrEmpty(w.action)) box.Add(Ui.T(w.action, 12, Ui.ToneColor(Tone.info)));
            if (w.cause != null)
            {
                var cause = w.cause;
                var b = Ui.Btn($"Show {cause.id}", () => Select(cause));
                b.style.alignSelf = Align.FlexStart;
                b.style.marginTop = 4;
                box.Add(b);
            }
            c.Add(box);
        }

        static VisualElement Actions(VisualElement c)
        {
            var a = new VisualElement();
            a.style.flexDirection = FlexDirection.Row;
            a.style.flexWrap = Wrap.Wrap;
            a.style.marginTop = 4;
            c.Add(a);
            return a;
        }

        static Button ActionButton(VisualElement row, string label, System.Action run, bool primary = false, bool enabled = true, string tip = null)
        {
            var b = Ui.Btn(label, run, primary, enabled, tip);
            b.style.marginRight = 4;
            b.style.marginTop = 4;
            row.Add(b);
            return b;
        }

        void TruckDetail(VisualElement c, GameState s, Sim.Commands.GameCommands cmd)
        {
            var t = s.trucks[selected.id];
            if (t == null)
            {
                var trip = Views.Trip(s, selected.id);
                if (trip == null)
                {
                    Gone(c, $"{selected.id} has left the site.");
                    return;
                }
                Head(c, selected.id, $"{trip.from} → {trip.to}", trip.outcome, trip.tone);
                Ui.Pair(c, trip.inbound ? "Unloaded" : "Loaded", $"{trip.moved}/{trip.total} pallets");
                if (trip.earned > 0) Ui.Pair(c, "Earned", Format.FmtMoney(trip.earned));
                if (trip.charged > 0) Ui.Pair(c, "Penalties", Format.FmtMoney(trip.charged), Ui.ToneColor(Tone.bad));
                if (!string.IsNullOrEmpty(trip.lost)) Ui.Pair(c, "Time lost", trip.lost);
                return;
            }
            Head(c, $"{t.id}", $"{Carriers.Carrier(t.carrierId).name} · {(t.direction == TruckDirection.inbound ? "delivery" : "order")} · {t.driver}", Describe.TRUCK_STATUS_LABEL[t.status], Describe.TRUCK_STATUS_TONE[t.status]);
            Ui.Add(c, Describe.TruckActivity(s, t), 13, Ui.Ink).style.marginTop = 6;
            if (Helpers.IsDockedStatus(t))
            {
                var bar = Ui.Bar(TruckSystem.TruckProgress(s, t), Tone.good);
                bar.style.marginTop = 6;
                c.Add(bar);
            }
            if (!string.IsNullOrEmpty(t.assignedDock) && s.docks[t.assignedDock]?.truckId == t.id) Reason(c, Waiting.DockWait(s, t.assignedDock));
            var sh = s.shipments[t.shipmentId];
            if (sh != null) TrackingBlock(c, s, Views.Tracking(s, sh));
            if (t.status == TruckStatus.inTransit || t.status == TruckStatus.completed) return;
            var orders = Ui.Section(c, "Orders");
            var docks = Actions(orders);
            foreach (var d in s.docks.Values)
            {
                string id = d.id;
                bool free = d.status == DockStatus.available && string.IsNullOrEmpty(d.truckId) && Appointments.DockTakes(d, t.direction);
                ActionButton(docks, DockName(d), () => Run(() => cmd.AssignDock(t.id, id)), t.assignedDock == id, free || t.assignedDock == id, free ? $"Send {t.id} to {DockName(d)}" : $"{DockName(d)}: {Describe.DockActivity(s, id).label}");
            }
            var more = Actions(orders);
            ActionButton(more, t.hold ? "Release" : "Hold", () => Run(() => cmd.HoldTruck(t.id, !t.hold)), false, true, t.hold ? "Let it carry on" : "Keep it where it is");
            ActionButton(more, t.priority ? "Normal priority" : "Prioritise", () => Run(() => cmd.PrioritizeTruck(t.id)), false, true, "Its pallets are taken first");
            ActionButton(more, "To staging", () => Run(() => cmd.MoveTruckToStaging(t.id)), false, true, "Park it in a staging bay");
            ActionButton(more, "Send away", () => Run(() => cmd.DepartTruck(t.id)), false, true, "It leaves as it is");
        }

        void TrackingBlock(VisualElement c, GameState s, TrackingView v)
        {
            var body = Ui.Section(c, $"Shipment {v.id}", v.pallets);
            var box = Ui.CardBox(v.tone);
            var r = Ui.Row();
            Ui.Kids(r, Ui.Grow(Ui.T(v.route, 13, Ui.Ink, true)), Ui.Chip(v.status, v.tone));
            box.Add(r);
            if (!string.IsNullOrEmpty(v.detail)) box.Add(Ui.T(v.detail, 12, Ui.Muted));
            foreach (var st in v.steps)
            {
                var line = Ui.Row(8);
                line.style.marginTop = 4;
                var dot = new VisualElement();
                dot.style.width = 9;
                dot.style.height = 9;
                Ui.Round(dot, 4.5f);
                dot.style.backgroundColor = st.state == StepState.done ? Ui.ToneColor(Tone.good) : st.state == StepState.current ? Ui.ToneColor(Tone.info) : new Color(1, 1, 1, 0.15f);
                var label = Ui.T(st.label, 12, st.state == StepState.pending ? Ui.Faint : Ui.Ink, st.state == StepState.current);
                label.tooltip = st.hint;
                Ui.Kids(line, dot, Ui.Grow(label), Ui.T(st.time, 11, Ui.Muted, false, false));
                box.Add(line);
            }
            if (!string.IsNullOrEmpty(v.lost)) box.Add(Ui.T($"Time lost: {v.lost}", 11, Ui.ToneColor(Tone.warn)));
            if (!string.IsNullOrEmpty(v.truckId) && (selected == null || selected.kind != EntityKind.truck))
            {
                string id = v.truckId;
                var b = Ui.Btn($"Show {id}", () => Select(new EntityRef(EntityKind.truck, id)));
                b.style.alignSelf = Align.FlexStart;
                b.style.marginTop = 6;
                box.Add(b);
            }
            body.Add(box);
        }

        void ForkliftDetail(VisualElement c, GameState s, Sim.Commands.GameCommands cmd)
        {
            var f = s.forklifts[selected.id];
            if (f == null)
            {
                Gone(c, "That forklift is no longer on the site.");
                return;
            }
            var L = GetLayout(s);
            Head(c, f.id, $"{f.model} · {f.@operator}", Describe.ForkliftStatusLabel(s, f), Describe.FORKLIFT_STATUS_TONE[f.status]);
            Ui.Add(c, Describe.ForkliftActivity(s, f, L), 13, Ui.Ink).style.marginTop = 6;
            var bat = Ui.Row();
            bat.style.marginTop = 6;
            double b = JsMath.Round(f.battery);
            Ui.Kids(bat, Ui.T("Battery", 12, Ui.Muted, false, false), Ui.Bar(f.battery / 100, b < 20 ? Tone.bad : b < 40 ? Tone.warn : Tone.good), Ui.T($"{b}%", 12, Ui.Ink, true, false));
            c.Add(bat);
            Reason(c, Waiting.ForkliftWait(s, f));
            Ui.Pair(c, "Moves today", f.movesToday.ToString());
            Ui.Pair(c, "Driven today", $"{JsMath.Round(f.distanceToday)} m");
            Ui.Pair(c, "Efficiency", $"{JsMath.Round(f.efficiency * 100)}%");
            var orders = Ui.Section(c, "Orders");
            var a = Actions(orders);
            ActionButton(a, "Charge", () => Run(() => cmd.ForkliftCharge(f.id)), true, true, "Send it to the next free charger");
            ActionButton(a, "Automatic work", () => Run(() => cmd.ForkliftResume(f.id)), false, true, "Back to the work the site hands out");
            if (f.serviceUntil == null && f.serviceAt == null) ActionButton(a, "Service tonight", () => Run(() => cmd.ForkliftService(f.id, true)), false, true, "A preventive service in the quiet hours keeps breakdowns down");
            else ActionButton(a, "Cancel service", () => Run(() => cmd.ForkliftCancelService(f.id)));
        }

        void DockDetail(VisualElement c, GameState s, Sim.Commands.GameCommands cmd)
        {
            var d = s.docks[selected.id];
            if (d == null)
            {
                Gone(c, "That door is no longer there.");
                return;
            }
            var a = Describe.DockActivity(s, d.id);
            string kind = d.conveyor == DockConveyor.fitted ? "Conveyor door: deliveries only" : d.conveyor == DockConveyor.fitting ? "Conveyor being fitted" : d.mode == DockMode.any ? "Deliveries and orders" : d.mode == DockMode.inbound ? "Deliveries only" : "Orders only";
            Head(c, DockName(d), kind, a.label, a.tone);
            if (a.progress != null)
            {
                var bar = Ui.Bar(a.progress.Value, Tone.good);
                bar.style.marginTop = 6;
                c.Add(bar);
            }
            if (a.truck != null)
            {
                var t = a.truck;
                var r = Ui.Row();
                r.style.marginTop = 6;
                Ui.Kids(r, Ui.Grow(Ui.T(Describe.TruckActivity(s, t), 12, Ui.Ink)), Ui.Btn($"Show {t.id}", () => Select(new EntityRef(EntityKind.truck, t.id))));
                c.Add(r);
            }
            Reason(c, Waiting.DockWait(s, d.id));
            Ui.Pair(c, "Trucks today", d.trucksToday.ToString());
            Ui.Pair(c, "Queued for it", d.queue.Count.ToString());
            if (d.status == DockStatus.offline) Ui.Pair(c, "Back", Format.ClockString(d.offlineUntil), Ui.ToneColor(Tone.bad));
            var orders = Ui.Section(c, "Orders");
            var row = Actions(orders);
            if (d.status == DockStatus.offline) ActionButton(row, $"Repair now ({Format.FmtMoney(Sim.Config.DOCK_REPAIR.cost)})", () => Run(() => cmd.RepairDock(d.id)), true);
            if (d.side == null && d.conveyor == null)
            {
                ActionButton(row, "Both directions", () => Run(() => cmd.SetDockMode(d.id, DockMode.any)), d.mode == DockMode.any);
                ActionButton(row, "Deliveries only", () => Run(() => cmd.SetDockMode(d.id, DockMode.inbound)), d.mode == DockMode.inbound);
                ActionButton(row, "Orders only", () => Run(() => cmd.SetDockMode(d.id, DockMode.outbound)), d.mode == DockMode.outbound);
            }
            if (d.side == null && GetLayout(s).sortingArea)
            {
                var conv = Actions(orders);
                if (d.conveyor == null) ActionButton(conv, $"Fit a conveyor ({Format.FmtMoney(Sim.Layout.Conveyors.CONVEYOR.fitCost)})", () => Run(() => cmd.FitConveyor(d.id)), false, true, "Deliveries here ride a conveyor straight to the sorting area");
                else if (d.conveyor == DockConveyor.fitted) ActionButton(conv, "Take the conveyor out", () => Run(() => cmd.RemoveConveyor(d.id)), false, true, "It loads orders too, and forklifts unload its deliveries");
            }
        }

        void PersonDetail(VisualElement c, GameState s, Sim.Commands.GameCommands cmd)
        {
            var v = StaffViews.Person(s, selected.id);
            if (v == null)
            {
                Gone(c, "They are no longer on the staff.");
                return;
            }
            Head(c, v.name, $"{v.roleLabel} · {v.shiftLabel} ({v.hours}){(v.agency ? " · agency" : "")}", v.status, v.tone);
            Ui.Add(c, v.activity, 13, Ui.Ink).style.marginTop = 6;
            if (!string.IsNullOrEmpty(v.dismissed)) Ui.Add(c, v.dismissed, 12, Ui.ToneColor(Tone.warn));
            foreach (var p in v.post)
            {
                var link = new EntityRef(p.kind, p.id);
                var r = Ui.Row();
                r.style.marginTop = 4;
                Ui.Kids(r, Ui.Grow(Ui.T(p.kind == EntityKind.truck ? "Truck at the door" : "Post", 12, Ui.Muted)), Ui.Btn(p.label, () => Select(link)));
                c.Add(r);
            }
            var skill = Ui.Section(c, "Skill", v.levelLabel);
            var bar = Ui.Row();
            Ui.Kids(bar, Ui.Bar(v.progress, Tone.info), Ui.T(v.progressText, 11, Ui.Muted, false, false));
            skill.Add(bar);
            Ui.Add(skill, v.skillText, 12, Ui.Ink).style.marginTop = 4;
            if (!string.IsNullOrEmpty(v.trait)) Ui.Add(skill, $"{v.trait}: {v.traitText}", 12, Ui.Muted);
            if (!string.IsNullOrEmpty(v.learnText)) Ui.Add(skill, v.learnText, 12, Ui.Muted);
            if (!string.IsNullOrEmpty(v.officeText)) Ui.Add(skill, v.officeText, 12, Ui.Muted);
            Ui.Pair(c, "Wage", $"{Format.FmtMoney(v.wage)} an hour");
            Ui.Pair(c, "On site for", v.onSiteFor);
            if (v.trainCost != null)
            {
                var row = Actions(Ui.Section(c, "Training"));
                string id = v.id;
                ActionButton(row, $"Train to {v.trainTo} ({Format.FmtMoney(v.trainCost.Value)})", () => Run(() => cmd.TrainStaff(id)), true, s.economy.cash >= v.trainCost.Value);
            }
        }
    }
}
