using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// An order on offer for a truck or the yard tractor (the original HUD's actions.ts `Action`): its label, a hint that
    /// says what it does or why it is off, how it looks, and what it runs. Built from the live state each time the panel
    /// is drawn and again on the press, so it never runs against stale data.
    /// </summary>
    public sealed class YardOrder
    {
        public string id;
        public string label;
        public string hint;
        public bool primary;
        public bool danger;
        public bool disabled;
        /// <summary>The command it runs; a null result says nothing (a change of view, not a command).</summary>
        public Func<CommandResult> run;
    }

    public enum DockOptionState { free, busy, offline, assigned }

    /// <summary>One "Assign Dock N" (or "Queue for Dock N") choice for a truck, with the dock's state in words (actions.ts DockOption).</summary>
    public sealed class DockOption
    {
        public string dockId;
        public int number;
        public DockOptionState state;
        public string detail;
        public bool recommended;
        public YardOrder action;
    }

    /// <summary>
    /// Truck and yard tractor orders as the original actions.ts offers them (canTakeDock, dockOptionsForTruck,
    /// truckActions, sendTractorAction, tractorActions): the same labels, hints, enabled rules and commands.
    /// </summary>
    public static class YardOrders
    {
        /// <summary>A truck can be given a dock while it is on the site's approach, at the gate or queued.</summary>
        public static bool CanTakeDock(Truck t)
        {
            if (!t.spawned) return false;
            return t.status == TruckStatus.approaching || t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued;
        }

        static List<Dock> DocksByNumber(GameState s)
        {
            var docks = s.docks.Values;
            docks.StableSort((a, b) => a.number - b.number);
            return docks;
        }

        /// <summary>The dock's mode takes the truck's direction ('any', or the same one).</summary>
        static bool Fits(Dock d, Truck t) => d.mode == DockMode.any || (d.mode == DockMode.inbound) == (t.direction == TruckDirection.inbound);

        /// <summary>One "Assign Dock N" option per dock, with availability and a recommendation.</summary>
        public static List<DockOption> DockOptionsForTruck(GameState s, Truck t, GameCommands cmd)
        {
            var sh = s.shipments[t.shipmentId];
            var docks = DocksByNumber(s);
            var free = docks.FindAll(d => d.status != DockStatus.offline && string.IsNullOrEmpty(d.truckId));
            string staged = t.direction == TruckDirection.outbound ? sh?.plannedDock : null;
            var best = (!string.IsNullOrEmpty(staged) ? free.Find(d => d.id == staged) : null) ?? free.Find(d => Fits(d, t)) ?? (free.Count > 0 ? free[0] : null);
            var o = new List<DockOption>();
            foreach (var d in docks)
            {
                var st = DockOptionState.free;
                string detail = d.mode == DockMode.any ? "Free" : $"Free · {d.mode} only";
                if (t.assignedDock == d.id)
                {
                    st = DockOptionState.assigned;
                    detail = Helpers.IsDockedStatus(t) ? "Docked here" : "Assigned";
                }
                else if (d.status == DockStatus.offline)
                {
                    st = DockOptionState.offline;
                    detail = "Offline";
                }
                else if (!string.IsNullOrEmpty(d.truckId))
                {
                    st = DockOptionState.busy;
                    var other = s.trucks[d.truckId];
                    detail = other != null ? $"{other.id} {Describe.TRUCK_STATUS_LABEL[other.status].ToLowerInvariant()}" : "Busy";
                    if (d.queue.Count > 0) detail += $" · {d.queue.Count} queued";
                }
                if (staged == d.id && st != DockOptionState.assigned) detail += " · order staged here";
                bool queue = st == DockOptionState.busy;
                string truckId = t.id, dockId = d.id;
                var action = new YardOrder
                {
                    id = $"assign:{d.id}",
                    label = queue ? $"Queue for {DockName(d)}" : $"Assign {DockName(d)}",
                    hint = detail,
                    primary = best?.id == d.id,
                    disabled = st == DockOptionState.offline || st == DockOptionState.assigned || !CanTakeDock(t),
                    run = () => cmd.AssignDock(truckId, dockId),
                };
                o.Add(new DockOption { dockId = d.id, number = d.number, state = st, detail = detail, recommended = best?.id == d.id, action = action });
            }
            return o;
        }

        /// <summary>
        /// A truck's orders: hold or release it, prioritise it, move it to staging, send it off (the label says what that
        /// costs), and view its shipment (`viewShipment` opens it).
        /// </summary>
        public static List<YardOrder> TruckActions(GameState s, Truck t, GameCommands cmd, Action<string> viewShipment)
        {
            var o = new List<YardOrder>();
            string rest = TruckSystem.TruckAtRest(t);
            bool docked = Helpers.IsDockedStatus(t);
            bool committed = t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || docked || rest == TruckSystem.AtApproach;
            bool leaving = t.status == TruckStatus.leaving || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed;
            var sh = s.shipments[t.shipmentId];
            string id = t.id;
            if (!committed && !leaving && t.spawned)
            {
                bool hold = t.hold;
                o.Add(new YardOrder
                {
                    id = "hold",
                    label = hold ? "Release hold" : "Hold in yard",
                    hint = hold ? "Let the autopilot dock it again" : "Keep it out of the autopilot",
                    run = () => cmd.HoldTruck(id, !hold),
                });
            }
            if (!leaving)
            {
                o.Add(new YardOrder
                {
                    id = "priority",
                    label = t.priority ? "Remove priority" : "Prioritize",
                    hint = t.priority ? "Back to normal order" : "First in line for docks and forklifts",
                    run = () => cmd.PrioritizeTruck(id),
                });
            }
            if (rest == TruckSystem.AtGate || rest == TruckSystem.AtDock)
                o.Add(new YardOrder { id = "staging", label = "Move to staging", hint = "Park in a staging bay", run = () => cmd.MoveTruckToStaging(id) });
            if (rest != null)
            {
                string label = "Depart site";
                string hint = "Leave through the exit gate";
                bool danger = false;
                // an outbound truck with pallets aboard is dispatched with them wherever it stands; only an empty one is turned away
                if (t.direction == TruckDirection.outbound && sh != null && sh.status != ShipmentStatus.delivered && (docked || sh.loaded > 0) && sh.loaded < sh.totalPallets)
                {
                    label = $"Dispatch part-loaded ({sh.loaded}/{sh.totalPallets})";
                    hint = "Revenue is pro-rated";
                    danger = true;
                }
                else if (t.direction == TruckDirection.inbound && t.cargo.Count > 0 && sh != null && sh.status != ShipmentStatus.delivered && sh.picked > 0)
                {
                    // part-unloaded, at its door or moved to staging since: what came off is received, the rest goes back
                    label = "Send away unfinished";
                    hint = $"{Format.Plural(t.cargo.Count, "pallet")} {(t.cargo.Count == 1 ? "goes" : "go")} back to the supplier";
                    danger = true;
                }
                else if ((!docked || t.direction == TruckDirection.inbound) && sh != null && sh.status != ShipmentStatus.delivered)
                {
                    // nothing off it yet (at its door too): the delivery is refused
                    label = "Turn away";
                    hint = "Cancels the shipment and costs reputation";
                    danger = true;
                }
                o.Add(new YardOrder { id = "depart", label = label, hint = hint, danger = danger, run = () => cmd.DepartTruck(id) });
            }
            if (sh != null)
            {
                string shipmentId = sh.id;
                o.Add(new YardOrder
                {
                    id = "shipment",
                    label = $"View shipment #{sh.id}",
                    run = () =>
                    {
                        viewShipment?.Invoke(shipmentId);
                        return null;
                    },
                });
            }
            return o;
        }

        /// <summary>"Send YT-1 to Dock N" for one dock (`short` labels it "To Dock N" for the panel).</summary>
        public static YardOrder SendTractorAction(GameState s, string dockId, GameCommands cmd, bool primary = false, bool @short = false)
        {
            var y = s.yard?.tractor;
            var d = s.docks[dockId];
            if (y == null || d == null) return null;
            bool there = !string.IsNullOrEmpty(y.at) && y.at != "bay" && y.dockId == dockId && y.leg == null;
            return new YardOrder
            {
                id = $"tractor:{dockId}",
                label = @short ? $"To {DockName(d)}" : $"Send {y.id} to {DockName(d)}",
                hint = there ? "Already there" : "Wait beside this door",
                primary = primary,
                disabled = there,
                run = () => cmd.SendTractor(dockId),
            };
        }

        /// <summary>Orders for YT-1: back to the bay, or to a dock (`short` labels for the panel's buttons).</summary>
        public static List<YardOrder> TractorActions(GameState s, GameCommands cmd, bool @short = true)
        {
            var o = new List<YardOrder>();
            var y = s.yard?.tractor;
            if (y == null) return o;
            bool home = y.at == "bay" && y.leg == null;
            o.Add(new YardOrder
            {
                id = "tractorBay",
                label = "Return to bay",
                hint = home ? "Already in its bay" : y.dest == "bay" ? "On its way" : "Park until the next truck",
                disabled = home || y.dest == "bay",
                run = () => cmd.ReturnTractorToBay(),
            });
            foreach (var d in DocksByNumber(s))
            {
                var a = SendTractorAction(s, d.id, cmd, false, @short);
                if (a != null) o.Add(a);
            }
            return o;
        }
    }

    /// <summary>
    /// The pieces the truck, yard tractor and shipment panels are drawn with, after the original panels' common.tsx and
    /// Panel.module.css: the panel head (eyebrow, title, subtitle, status chip), hints, notes in a tone, the progress
    /// block, label and value rows, links, product swatches, the dock buttons and the order buttons.
    /// </summary>
    static class TruckUi
    {
        static readonly Color Eyebrow = Palette.Hex("#8fb1ff");
        static readonly Color Star = Palette.Hex("#f5a524");
        static readonly Color Recommended = Palette.Hex("#2554e8");
        static readonly Color Edge = new Color(1, 1, 1, 0.14f);

        static void Border(VisualElement e, float width, Color color)
        {
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = width;
            e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = color;
        }

        static Color Tint(Tone tone, float a)
        {
            var c = Ui.ToneColor(tone);
            return new Color(c.r, c.g, c.b, a);
        }

        /// <summary>The panel head: eyebrow, title (a star when prioritised), subtitle, small buttons on the right, then the status chip.</summary>
        public static void Head(VisualElement c, string eyebrow, string title, bool star, string subtitle, string chip, Tone chipTone, params VisualElement[] actions)
        {
            var head = Ui.Row(8, false);
            head.style.alignItems = Align.FlexStart;
            head.style.marginTop = 8;
            var col = new VisualElement();
            var eb = Ui.T(eyebrow.ToUpperInvariant(), 10, Eyebrow, true);
            eb.style.letterSpacing = 1;
            col.Add(eb);
            var line = Ui.Row(6);
            line.style.marginTop = 2;
            Label mark = null;
            if (star)
            {
                mark = Ui.T("★", 15, Star, false, false);
                mark.tooltip = "Prioritized";
            }
            Ui.Kids(line, Ui.T(title, 17, Ui.Ink, true, false), mark);
            col.Add(line);
            if (!string.IsNullOrEmpty(subtitle)) col.Add(Ui.T(subtitle, 12, Ui.Muted));
            Ui.Kids(head, Ui.Grow(col));
            foreach (var a in actions) Ui.Kids(head, a);
            c.Add(head);
            if (string.IsNullOrEmpty(chip)) return;
            var status = Ui.Row(8);
            status.style.marginTop = 10;
            Ui.Kids(status, Ui.Chip(chip, chipTone));
            c.Add(status);
        }

        /// <summary>A line of small grey text (the panels' `hint`).</summary>
        public static Label Hint(VisualElement c, string text)
        {
            var l = Ui.T(text, 12, Ui.Muted);
            l.style.marginTop = 8;
            c.Add(l);
            return l;
        }

        /// <summary>A note in a box: blue by default, amber for a warning, red for something wrong.</summary>
        public static Label Note(VisualElement c, string text, Tone tone = Tone.info)
        {
            var l = Ui.T(text, 12, Color.Lerp(Ui.Ink, Ui.ToneColor(tone), 0.45f));
            l.style.backgroundColor = Tint(tone, 0.14f);
            Ui.Round(l, 6);
            Ui.Pad(l, 9, 11);
            l.style.marginTop = 10;
            c.Add(l);
            return l;
        }

        /// <summary>A panel that has nothing to show: a note that says why.</summary>
        public static void Gone(VisualElement c, string text) => Note(c, text);

        /// <summary>A shaded block with a line above its bar ("Unloading" on the left, "3/8 pallets · 38%" on the right).</summary>
        public static void ProgressBlock(VisualElement c, string label, string figure, double value)
        {
            var box = new VisualElement();
            box.style.backgroundColor = Ui.Card;
            Ui.Round(box, 6);
            Ui.Pad(box, 10, 12);
            box.style.marginTop = 12;
            var r = Ui.Row();
            Ui.Kids(r, Ui.Grow(Ui.T(label, 12, Ui.Muted, false, false)), Ui.T(figure, 12, Ui.Ink, true, false));
            box.Add(r);
            var bar = Ui.Bar(value, Tone.good, -1, 6);
            bar.style.marginTop = 6;
            box.Add(bar);
            c.Add(box);
        }

        /// <summary>A block of label and value rows, a hairline between them.</summary>
        public static VisualElement Kvs(VisualElement parent)
        {
            var k = new VisualElement();
            k.style.marginTop = 4;
            parent.Add(k);
            return k;
        }

        static VisualElement KvRow(VisualElement parent, string label)
        {
            var r = Ui.Row(12);
            r.style.alignItems = Align.FlexStart;
            Ui.Pad(r, 6, 0);
            if (parent.childCount > 0)
            {
                r.style.borderTopWidth = 1;
                r.style.borderTopColor = Ui.Line;
            }
            var l = Ui.T(label, 12, Ui.Muted, false, false);
            l.style.flexShrink = 0;
            r.Add(l);
            parent.Add(r);
            return r;
        }

        /// <summary>A label and its value on one line; a long value ends in an ellipsis, or with `wrap` (a sentence) wraps.</summary>
        public static Label Kv(VisualElement parent, string label, string value, Tone? tone = null, bool wrap = false)
        {
            var r = KvRow(parent, label);
            var v = Ui.T(value ?? "", 12, tone != null ? Ui.ToneColor(tone.Value) : Ui.Ink, true, wrap);
            v.style.unityTextAlign = TextAnchor.UpperRight;
            if (!wrap)
            {
                v.style.overflow = Overflow.Hidden;
                v.style.textOverflow = TextOverflow.Ellipsis;
            }
            Ui.Kids(r, Ui.Grow(v));
            return v;
        }

        /// <summary>A row whose value is a link to another thing (the panels' EntityLink).</summary>
        public static void KvLink(VisualElement parent, string label, string text, Action open)
        {
            var r = KvRow(parent, label);
            Ui.Kids(r, Ui.Spacer(), Link(text, open));
        }

        /// <summary>Blue bold text that opens what it names.</summary>
        public static Label Link(string text, Action open)
        {
            var info = Ui.ToneColor(Tone.info);
            var l = Ui.T(text, 12, info, true, false);
            l.RegisterCallback<PointerEnterEvent>(_ => l.style.color = Ui.Ink);
            l.RegisterCallback<PointerLeaveEvent>(_ => l.style.color = info);
            l.RegisterCallback<ClickEvent>(_ => open());
            return l;
        }

        /// <summary>A product's colour in a small square (the panels' ProductSwatch).</summary>
        public static VisualElement Swatch(string sku, float size)
        {
            var e = new VisualElement();
            e.style.width = size;
            e.style.height = size;
            e.style.flexShrink = 0;
            Ui.Round(e, Mathf.Max(3, size / 4));
            e.style.backgroundColor = Palette.Hex(sku != null && Products.SKU_COLORS.TryGetValue(sku, out var hex) ? hex : "#c99a5b");
            return e;
        }

        /// <summary>A button styled as a danger: its text red, a red edge.</summary>
        public static void Danger(Button b, bool enabled)
        {
            var bad = Ui.ToneColor(Tone.bad);
            b.style.backgroundColor = Ui.ButtonBg;
            b.style.color = enabled ? bad : Tint(Tone.bad, 0.5f);
            Border(b, 1, Tint(Tone.bad, enabled ? 0.55f : 0.25f));
        }

        /// <summary>
        /// One dock's button in the "Assign dock" grid: its name in the colour of its state and a line on it; the dock it
        /// is assigned to shows in green, the recommended free one has a blue edge. Off (offline or already assigned)
        /// buttons take no click.
        /// </summary>
        public static VisualElement DockButton(DockOption d, float width, Action press)
        {
            bool off = d.state == DockOptionState.offline || d.state == DockOptionState.assigned;
            var box = new VisualElement();
            box.style.width = Length.Percent(width);
            box.style.marginTop = 6;
            Ui.Round(box, 8);
            Ui.Pad(box, 8, 9);
            box.style.backgroundColor = Ui.Card;
            Border(box, 1, Edge);
            Color name = d.state == DockOptionState.free ? Ui.ToneColor(Tone.good) : d.state == DockOptionState.busy ? Ui.ToneColor(Tone.warn) : d.state == DockOptionState.offline ? Ui.ToneColor(Tone.bad) : Ui.Ink;
            if (d.state == DockOptionState.assigned)
            {
                Border(box, 1, Ui.ToneColor(Tone.good));
                box.style.backgroundColor = Tint(Tone.good, 0.16f);
            }
            else if (d.recommended && d.state == DockOptionState.free)
            {
                Border(box, 2, Recommended);
                box.style.backgroundColor = new Color(Recommended.r, Recommended.g, Recommended.b, 0.2f);
                Ui.Pad(box, 7, 8);
            }
            if (d.state == DockOptionState.offline) box.style.opacity = 0.6f;
            box.Add(Ui.T(d.action.label, 12, name, true));
            var detail = Ui.T(d.detail, 11, Ui.Muted);
            detail.style.marginTop = 2;
            box.Add(detail);
            box.tooltip = $"{d.action.label}: {d.detail}";
            return off ? box : Ui.Clickable(box, press);
        }
    }

    /// <summary>
    /// The truck, yard tractor and shipment panels (the original TruckPanel with its TripDone, TractorPanel and
    /// MiscPanels' ShipmentPanel): the same sections, figures and words, the dock assignment with its recommendation and
    /// the guided shift's note, and the orders with what they cost.
    /// </summary>
    public sealed partial class Hud
    {
        static readonly Dictionary<TruckKind, string> TRUCK_KIND_LABEL = new Dictionary<TruckKind, string>
        {
            [TruckKind.van] = "Van", [TruckKind.box] = "Lorry", [TruckKind.semi] = "Artic (articulated lorry)",
        };

        /// <summary>Follow a link in a panel (the original selectAndFocus): a shipment opens on the tracker, anything else the camera glides to.</summary>
        void FollowYardLink(EntityRef r)
        {
            if (r.kind == EntityKind.shipment)
            {
                trackedShipment = r.id;
                Select(r, false);
            }
            else Select(r);
        }

        /// <summary>"View shipment #id": its panel, and the tracker on it.</summary>
        void ViewTruckShipment(string id)
        {
            trackedShipment = id;
            Select(new EntityRef(EntityKind.shipment, id), false);
        }

        /// <summary>"Show in shipment tracking (Overview)": the Overview page with the tracker on it.</summary>
        void TrackShipmentOnOverview(string id)
        {
            trackedShipment = id;
            ShowTab(HudTab.overview);
            if (panelScroll != null) panelScroll.scrollOffset = Vector2.zero;
        }

        Button YardFocusButton(EntityRef r) => Ui.Btn("Focus", () =>
        {
            var s = runner.Net.Active.state;
            var p = Describe.EntityWorldPos(s, GetLayout(s), r);
            if (p != null) Camera.main?.GetComponent<CameraRig>()?.Focus(p.Value.x, p.Value.z);
        }, false, true, "Focus camera (F)", 11);

        /// <summary>Run an order unless it is off (the original perform).</summary>
        void RunYardOrder(YardOrder a)
        {
            if (a == null || a.disabled || a.run == null) return;
            Run(a.run);
        }

        /// <summary>
        /// Buttons for a list of orders built from live state, two to a row (a long label takes the row); a press builds
        /// the list again and runs that order as it stands now. The second click of a double-click is dropped.
        /// </summary>
        void YardOrderButtons(VisualElement parent, Func<List<YardOrder>> build, int columns = 2)
        {
            var list = build();
            if (list.Count == 0) return;
            var grid = new VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.justifyContent = Justify.SpaceBetween;
            grid.style.marginTop = 2;
            foreach (var a in list)
            {
                string id = a.id;
                var b = Ui.Btn(a.label, null, a.primary && !a.danger, !a.disabled, string.IsNullOrEmpty(a.hint) ? a.label : $"{a.label}: {a.hint}");
                if (a.danger) TruckUi.Danger(b, !a.disabled);
                bool wide = columns == 1 || a.label.Length > 20;
                b.style.width = Length.Percent(wide ? 100 : 49);
                b.style.height = 26;
                b.style.marginTop = 6;
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                b.style.overflow = Overflow.Hidden;
                b.style.textOverflow = TextOverflow.Ellipsis;
                b.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.clickCount > 1) return;
                    RunYardOrder(build().Find(x => x.id == id));
                });
                grid.Add(b);
            }
            parent.Add(grid);
        }

        /// <summary>A truck selected: its state, the dock to give it, its details and its orders; once it has left, how its trip ended.</summary>
        void TruckPanel(VisualElement c, GameState s, GameCommands cmd)
        {
            string id = selected.id;
            var t = s.trucks[id];
            if (t == null)
            {
                TripDonePanel(c, s, id);
                return;
            }
            var sh = s.shipments[t.shipmentId];
            bool inbound = t.direction == TruckDirection.inbound;
            bool docked = Helpers.IsDockedStatus(t);
            double since = Format.IsSet(t.waitStartAt) ? t.waitStartAt : Format.NOT_SET;
            // an outbound truck counts down to when it must leave, not to delivery at the customer a road trip later
            var clock = sh != null ? Describe.Clock(s, sh) : null;
            string carrier = Carriers.Carrier(t.carrierId).name;
            string destination = inbound ? $"{s.siteName}{(!string.IsNullOrEmpty(t.assignedDock) ? $" · {Describe.DoorName(s, t.assignedDock)}" : "")}" : t.destination;
            var priorityClass = sh?.priority ?? Sim.Priority.standard;
            string arrivedAt = Format.IsSet(t.gateInAt) ? Format.ClockString(t.gateInAt) : "";
            double speed = JsMath.Round(Math.Abs(t.speed) * 10) / 10;
            // what the client ordered: cages of mail and parcels, pallets of goods
            string carries = sh != null ? Products.FreightWords(sh.lines) : "";
            int total = sh?.totalPallets ?? t.cargo.Count;
            int done = sh != null ? (inbound ? sh.totalPallets - t.cargo.Count : t.cargo.Count) : 0;
            double? progress = docked ? JsMath.Round(TruckSystem.TruckProgress(s, t) * 100) / 100 : (double?)null;
            double waitMin = Format.IsSet(since) ? JsMath.Round(Format.GameMinutes(s.time - since)) : 0;
            string lost = sh != null ? DelayViews.ShipmentDelayText(sh) : "";
            double minsLeft = clock?.left ?? 0;
            bool overdue = clock?.late ?? false;
            bool finished = sh != null && (sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled);
            string plannedDock = t.direction == TruckDirection.outbound && !string.IsNullOrEmpty(sh?.plannedDock) && string.IsNullOrEmpty(t.assignedDock) ? Describe.Slice(sh.plannedDock, 1) : "";
            bool stagedReady = t.direction == TruckDirection.outbound && sh != null && sh.picked >= sh.totalPallets - sh.@short;
            bool tutorialAssign = s.tutorial != null && s.tutorial.active && s.tutorial.step == Tutorial.TUTORIAL_STEP.dock && t.id == Tutorial.TUTORIAL_TRUCK && string.IsNullOrEmpty(t.assignedDock);
            string dock1Truck = s.docks["D1"]?.truckId;
            bool canDock = YardOrders.CanTakeDock(t);
            double condition = JsMath.Round(t.condition);

            TruckUi.Head(c, $"{(inbound ? "Inbound" : "Outbound")} · {TRUCK_KIND_LABEL[t.kind]}", t.id, t.priority, $"{carrier} · {t.plate}",
                Describe.TRUCK_STATUS_LABEL[t.status], Describe.TRUCK_STATUS_TONE[t.status], YardFocusButton(new EntityRef(EntityKind.truck, id)));
            TruckUi.Hint(c, $"{Describe.TruckActivity(s, t)}{(t.hold ? " · on hold" : "")}").style.marginTop = 6;

            if (progress != null) TruckUi.ProgressBlock(c, inbound ? "Unloading" : "Loading", $"{done}/{total} pallets · {Js.S(JsMath.Round(progress.Value * 100))}%", progress.Value);

            if (tutorialAssign)
                TruckUi.Note(c, !string.IsNullOrEmpty(dock1Truck)
                    ? $"Dock 1 is busy loading {dock1Truck}. Click “Assign Dock 2” below, or right-click Dock 2 in the yard."
                    : "Click the highlighted “Assign Dock” button below (that dock is free), or right-click a free dock in the yard.");
            if (plannedDock != "" && canDock) TruckUi.Note(c, $"This order is staged at Dock {plannedDock}{(stagedReady ? " and ready to load" : "")}. Docking there saves the forklifts a trip.");
            if (t.status == TruckStatus.waiting && !string.IsNullOrEmpty(t.note)) TruckUi.Note(c, t.note, Tone.warn);

            var docks = canDock ? YardOrders.DockOptionsForTruck(s, t, cmd) : new List<DockOption>();
            if (canDock && docks.Count > 0)
            {
                var body = Ui.Section(c, "Assign dock", !string.IsNullOrEmpty(t.assignedDock) ? $"{Describe.DoorName(s, t.assignedDock)} booked" : "pick a dock");
                var grid = new VisualElement();
                grid.style.flexDirection = FlexDirection.Row;
                grid.style.flexWrap = Wrap.Wrap;
                grid.style.marginTop = 2;
                for (int i = 0; i < docks.Count; i++)
                {
                    string dockId = docks[i].dockId;
                    var b = TruckUi.DockButton(docks[i], 32, () =>
                    {
                        var st = runner.Net.Active.state;
                        var tt = st.trucks[id];
                        if (tt == null) return;
                        RunYardOrder(YardOrders.DockOptionsForTruck(st, tt, runner.Commands).Find(o => o.dockId == dockId)?.action);
                    });
                    if (i % 3 != 2) b.style.marginRight = Length.Percent(2);
                    grid.Add(b);
                }
                body.Add(grid);
            }

            var kv = TruckUi.Kvs(Ui.Section(c, "Details"));
            TruckUi.Kv(kv, "Carrier", carrier);
            TruckUi.Kv(kv, "Driver", t.driver);
            if (sh != null)
            {
                string shipmentId = sh.id;
                TruckUi.KvLink(kv, "Shipment", $"#{sh.id}", () => FollowYardLink(new EntityRef(EntityKind.shipment, shipmentId)));
            }
            else TruckUi.Kv(kv, "Shipment", "—");
            TruckUi.Kv(kv, inbound ? "From" : "Destination", inbound ? t.origin : destination);
            if (inbound) TruckUi.Kv(kv, "Deliver to", destination);
            TruckUi.Kv(kv, arrivedAt != "" ? "Arrived" : "ETA", arrivedAt != "" ? arrivedAt : Format.ClockString(t.eta));
            TruckUi.Kv(kv, clock?.label ?? "Deadline", clock?.text ?? "—", overdue ? Tone.bad : !finished && minsLeft < 15 ? Tone.warn : (Tone?)null);
            if (!string.IsNullOrEmpty(clock?.due)) TruckUi.Kv(kv, "Due at customer", clock.due);
            TruckUi.Kv(kv, "Speed", t.spawned ? $"{Format.FmtSpeedKmh(speed)}{(Helpers.IsOnSite(t) ? " inside facility" : "")}" : "Not on site yet");
            if (carries != "") TruckUi.Kv(kv, inbound ? "Delivering" : "Order", carries, null, true);
            TruckUi.Kv(kv, "Cargo", $"{t.cargo.Count} / {t.capacity} pallets");
            if (waitMin > 0) TruckUi.Kv(kv, "Waiting", Format.FmtDuration(waitMin), waitMin > 25 ? Tone.warn : (Tone?)null);
            if (!string.IsNullOrEmpty(lost)) TruckUi.Kv(kv, "Time lost", lost, overdue ? Tone.bad : (Tone?)null, true);
            TruckUi.Kv(kv, "Priority", t.priority ? "Prioritized by you" : priorityClass == Sim.Priority.standard ? "Standard" : priorityClass == Sim.Priority.rush ? "Rush order" : "Express");
            TruckUi.Kv(kv, "Vehicle condition", $"{Js.S(condition)}%", condition < 60 ? Tone.warn : (Tone?)null);

            var actions = Ui.Section(c, "Actions");
            YardOrderButtons(actions, () =>
            {
                var st = runner.Net.Active.state;
                var tt = st.trucks[id];
                return tt != null ? YardOrders.TruckActions(st, tt, runner.Commands, ViewTruckShipment) : new List<YardOrder>();
            });
        }

        /// <summary>A truck selected as it left: how its trip ended, from its shipment, with the way to follow that shipment on.</summary>
        void TripDonePanel(VisualElement c, GameState s, string id)
        {
            var v = Views.Trip(s, id);
            if (v == null)
            {
                TruckUi.Gone(c, "This truck has left the site.");
                return;
            }
            TruckUi.Head(c, v.inbound ? "Inbound · left the site" : "Outbound · left the site", id, false, null, v.outcome, v.tone);
            var kv = TruckUi.Kvs(Ui.Section(c, "Trip"));
            string shipmentId = v.shipmentId;
            TruckUi.KvLink(kv, "Shipment", $"#{v.shipmentId}", () => FollowYardLink(new EntityRef(EntityKind.shipment, shipmentId)));
            TruckUi.Kv(kv, "From", v.from);
            TruckUi.Kv(kv, "To", v.to);
            TruckUi.Kv(kv, v.inbound ? "Unloaded" : "Loaded", $"{v.moved} / {v.total} pallets", v.moved < v.total ? Tone.warn : (Tone?)null);
            if (v.earned != 0) TruckUi.Kv(kv, "Earned", Format.FmtMoney(v.earned, true), Tone.good);
            if (v.charged != 0) TruckUi.Kv(kv, "Penalties and claims", Format.FmtMoney(-v.charged), Tone.bad);
            if (!string.IsNullOrEmpty(v.lost)) TruckUi.Kv(kv, "Time lost", v.lost, null, true);
        }

        static string TractorCap(string t) => string.IsNullOrEmpty(t) ? t : char.ToUpperInvariant(t[0]) + t.Substring(1);

        /// <summary>The yard tractor (YT-1) selected: what it is doing, the help it has given today, and its orders.</summary>
        void TractorPanel(VisualElement c, GameState s, GameCommands cmd)
        {
            var y = s.yard?.tractor;
            if (y == null)
            {
                TruckUi.Gone(c, "This site has no yard tractor. Buy one under Upgrades (Fleet).");
                return;
            }
            var truck = !string.IsNullOrEmpty(y.truckId) ? s.trucks[y.truckId] : null;
            string where = TractorCap(!string.IsNullOrEmpty(y.at) ? Describe.TractorSpotText(s, y.at) : !string.IsNullOrEmpty(y.dest) ? $"heading {Describe.TractorSpotText(s, y.dest)}" : "in the yard");
            string dockId = !string.IsNullOrEmpty(y.dockId) && s.docks[y.dockId] != null ? y.dockId : null;
            string truckId = truck != null && truck.spawned ? truck.id : null;
            double saved = Format.GameMinutes(y.savedToday);
            double speed = JsMath.Round(y.speed * 10) / 10;
            double blocked = JsMath.Round(y.blockedFor);

            TruckUi.Head(c, "Yard tractor · terminal tractor", y.id, false, "Guides trucks onto the docks", Describe.TRACTOR_STATUS_LABEL[y.status], Describe.TRACTOR_STATUS_TONE[y.status],
                YardFocusButton(new EntityRef(EntityKind.tractor, y.id)));
            TruckUi.Hint(c, Describe.TractorActivity(s, y)).style.marginTop = 6;
            if (y.status == TractorStatus.yielding && blocked > 6) TruckUi.Note(c, $"Waiting {Js.S(blocked)}s for trucks to pass. It backs off if it is in a truck's way.", Tone.warn);

            var today = TruckUi.Kvs(Ui.Section(c, "Today"));
            TruckUi.Kv(today, "Trucks guided in", Js.S(y.helpedToday));
            TruckUi.Kv(today, "Docking time saved", saved < 0.05 ? "—" : saved < 1 ? $"{Js.S(JsMath.Round(saved * 60))} s" : Format.FmtDuration(saved), saved >= 0.05 ? Tone.good : (Tone?)null);

            var kv = TruckUi.Kvs(Ui.Section(c, "Details"));
            TruckUi.Kv(kv, "Position", where);
            if (dockId != null) TruckUi.KvLink(kv, "Dock", $"Dock {Describe.Slice(dockId, 1)}", () => FollowYardLink(new EntityRef(EntityKind.dock, dockId)));
            if (truckId != null) TruckUi.KvLink(kv, y.status == TractorStatus.assisting ? "Guiding" : "Expecting", truckId, () => FollowYardLink(new EntityRef(EntityKind.truck, truckId)));
            TruckUi.Kv(kv, "Speed", Format.FmtSpeedKmh(speed));
            TruckUi.Kv(kv, "Control", y.manual ? "Your orders" : "Automatic");

            var orders = Ui.Section(c, "Orders");
            YardOrderButtons(orders, () => YardOrders.TractorActions(runner.Net.Active.state, runner.Commands));
            TruckUi.Hint(orders, "With YT-1 selected, right-click a dock to send it there. It still drives off to help any truck that heads for another dock.");
        }

        /// <summary>A shipment selected: its route and deadline, what it carries and how far it has got, and what it pays.</summary>
        void ShipmentPanel(VisualElement c, GameState s)
        {
            var sh = s.shipments[selected.id];
            if (sh == null)
            {
                TruckUi.Gone(c, "Unknown shipment.");
                return;
            }
            // an outbound load at the site counts down to its leave-by time; the delivery deadline is the second line
            var clock = Describe.Clock(s, sh);
            string here = Sites.SiteDef(s.siteId).@short;
            bool inbound = sh.type == ShipmentType.inbound;
            string truckId = !string.IsNullOrEmpty(sh.truckId) && s.trucks[sh.truckId] != null ? sh.truckId : null;
            string dockRef = !string.IsNullOrEmpty(sh.dockId) ? sh.dockId : sh.plannedDock;
            string dockName = !string.IsNullOrEmpty(dockRef) ? (s.docks[dockRef] != null ? DockName(s.docks[dockRef]) : $"Dock {Describe.Slice(dockRef, 1)}") : null;
            bool done = sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled;
            string id = sh.id;

            var track = Ui.Btn("Tracking", () => TrackShipmentOnOverview(id), false, true, "Show in shipment tracking (Overview)", 11);
            TruckUi.Head(c, sh.collection ? "Collection of stock left behind" : $"{(inbound ? "Inbound" : "Outbound")} shipment · {sh.priority}", $"#{sh.id}", false, sh.customer,
                Describe.ShipmentStatusText(sh, s), Describe.ShipmentTone(sh, s), track);
            if (sh.@short > 0 && !done) TruckUi.Note(c, $"{sh.@short} pallet{(sh.@short == 1 ? "" : "s")} could not be allocated: not enough stock.", Tone.warn);

            var route = TruckUi.Kvs(Ui.Section(c, "Route"));
            TruckUi.Kv(route, "From", inbound ? sh.origin : here);
            TruckUi.Kv(route, "To", inbound ? here : sh.destination);
            TruckUi.Kv(route, "Carrier", Carriers.Carrier(sh.carrierId).name);
            if (truckId != null) TruckUi.KvLink(route, "Truck", truckId, () => FollowYardLink(new EntityRef(EntityKind.truck, truckId)));
            else TruckUi.Kv(route, "Truck", "—");
            TruckUi.Kv(route, "Dock", dockName ?? "Not assigned");
            TruckUi.Kv(route, "ETA", Format.ClockString(sh.eta));
            TruckUi.Kv(route, clock.label, clock.text, clock.late ? Tone.bad : (Tone?)null);
            if (!string.IsNullOrEmpty(clock.due)) TruckUi.Kv(route, "Due at customer", clock.due);

            var products = Ui.Section(c, "Products", Format.Plural(sh.totalPallets, "pallet"));
            var lines = new VisualElement();
            lines.style.marginTop = 6;
            foreach (var l in sh.lines)
            {
                var r = Ui.Row(8);
                r.style.marginTop = 4;
                Ui.Kids(r, TruckUi.Swatch(l.sku, 18), Ui.Grow(Ui.T(Products.Product(l.sku).name, 12, Ui.Ink, false, false)), Ui.T($"{l.pallets} pallet{(l.pallets == 1 ? "" : "s")}", 12, Ui.Ink, true, false));
                lines.Add(r);
            }
            products.Add(lines);
            var counts = TruckUi.Kvs(products);
            counts.style.marginTop = 8;
            if (!inbound)
            {
                TruckUi.Kv(counts, "Picked", $"{Math.Min(sh.picked, sh.totalPallets)} / {sh.totalPallets}");
                TruckUi.Kv(counts, "Loaded", $"{sh.loaded} / {sh.totalPallets}");
            }
            else
            {
                TruckUi.Kv(counts, "Unloaded", $"{sh.picked} / {sh.totalPallets}");
                TruckUi.Kv(counts, "Put away", $"{sh.loaded} / {sh.totalPallets}");
            }

            var contract = TruckUi.Kvs(Ui.Section(c, "Contract"));
            TruckUi.Kv(contract, "Value", Format.FmtMoney(sh.revenue));
            if (sh.revenueEarned != 0) TruckUi.Kv(contract, "Earned", Format.FmtMoney(sh.revenueEarned, true), Tone.good);
            if (sh.penaltyCharged != 0) TruckUi.Kv(contract, "Penalties", Format.FmtMoney(-sh.penaltyCharged), Tone.bad);
        }
    }
}
