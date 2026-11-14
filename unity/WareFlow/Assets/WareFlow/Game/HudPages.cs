using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The operations panel's pages (the original OverviewPanel, StockPanel, PerformancePanel and the Goals list): every
    /// figure and sentence comes from Sim/UiModel, which matches the TypeScript game's view models word for word.
    /// </summary>
    public sealed partial class Hud
    {
        void Page(VisualElement c, GameState s, HudTab t)
        {
            // a confirm step waiting on the Contracts tab goes when the tab does (the original card's own state)
            if (t != HudTab.contracts) askOffFor = null;
            switch (t)
            {
                case HudTab.overview: Overview(c, s); break;
                case HudTab.contracts: ContractsPage(c, s); break;
                case HudTab.stock: StockPage(c, s); break;
                case HudTab.staff: StaffPage(c, s); break;
                case HudTab.upgrades: UpgradesPage(c, s); break;
                case HudTab.performance: PerformancePage(c, s); break;
                case HudTab.goals: GoalsPage(c); break;
                case HudTab.schedule: SchedulePage(c, s); break;
                case HudTab.company: CompanyPage(c, s); break;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Overview

        void Overview(VisualElement c, GameState s)
        {
            var w = Views.Summary(s);
            var k = Views.KpisOf(s);
            var site = Sites.SiteDef(s.siteId);
            var lvl = Levels.LevelDef(s.progress.level);
            string size = s.building == null ? "Distribution center" : Warehouse.SizeDef(Warehouse.SiteSize(s)).name;
            // Panel.module.css .head: the icon tile, then the eyebrow in blue capitals, the name, and the lines under it
            var header = Ui.Row(11, false);
            header.style.marginTop = 8;
            var head = new VisualElement();
            var eyebrow = StylePa.Text($"{size.ToUpperInvariant()} · {site.code}", Theme.FsXs, Theme.Blue600, 700);
            eyebrow.style.letterSpacing = 1.1f;
            head.Add(eyebrow);
            var title = StylePa.Text(site.name, Theme.FsH2, Theme.Ink900, 800);
            title.style.marginTop = 2;
            head.Add(title);
            var sub = StylePa.Text($"{site.address} · Network level {s.progress.level} {lvl.name}", Theme.FsMeta, Theme.Ink500);
            sub.style.marginTop = 2;
            head.Add(sub);
            if (s.building != null)
            {
                var takes = StylePa.Text($"Takes {Warehouse.SizeNames(Warehouse.SiteTrucks(s))}", Theme.FsMeta, Theme.Ink500);
                takes.style.marginTop = 2;
                head.Add(takes);
            }
            Ui.Kids(header, IconTile("warehouse", Tone.info, 42, 22), Ui.Grow(head));
            c.Add(header);

            // .statusRow: the chip, then the counts in quiet ink with their figures bold and dark, the dots fainter
            var status = Ui.Row(8);
            status.style.marginTop = 11;
            status.style.flexWrap = Wrap.Wrap;
            var counts = Ui.Row(0);
            string dot = StylePa.Col("·", Theme.Ink400);
            counts.Add(StylePa.Text($"{StylePa.Strong($"{w.docked}", Theme.Ink800)} docked {dot} {StylePa.Strong($"{w.arriving}", Theme.Ink800)} arriving {dot} {StylePa.Strong($"{w.staged}", Theme.Ink800)} staged", Theme.FsMeta, Theme.Ink500, 400, false));
            if (k.trucksWaiting > 0)
            {
                counts.Add(StylePa.Text($" {dot} ", Theme.FsMeta, Theme.Ink500, 400, false));
                var waiting = StylePa.Text($"{k.trucksWaiting} waiting", Theme.FsMeta, k.trucksWaiting >= 3 ? Theme.Amber700 : Theme.Ink800, 700, false);
                waiting.tooltip = "Trucks at the gate or in staging without a dock";
                counts.Add(waiting);
            }
            Ui.Kids(status, Ui.Chip(w.status, w.statusTone), counts);
            c.Add(status);

            var tiles = Ui.Tiles();
            string zones = (w.coldCapacity > 0 ? $" · cold {w.coldUsed}/{w.coldCapacity}" : "") + (w.hazardUsed > 0 ? $" · hazard {w.hazardUsed}/{w.hazardCapacity}" : "");
            string id = s.siteId;
            tiles.Add(OverviewTile("Stock on hand", AnimatedNumber($"{id}:stock", w.stockUnits, Format.FmtInt, Theme.FsSub), Unit("units"), $"{w.used}/{w.capacity} positions · {Js.S(JsMath.Round(w.utilization * 100))}%{zones}", null, () => OpenTab(HudTab.stock), "Units in rack storage, and how full the racks are. Opens the Stock tab.", w.utilization, w.utilization > 0.9 ? Tone.warn : Tone.info));
            tiles.Add(OverviewTile("Truck bays", Ui.T($"{w.docksBusy} / {w.docksTotal}", Theme.FsSub, Theme.Ink900, true, false), Unit("busy"), w.docksOffline > 0 ? $"{w.docksOffline} offline" : $"{w.stallsUsed}/{w.stallsTotal} staging bays used", null, null, "Docks with a truck docked or on its way.", w.docksTotal > 0 ? (double)w.docksBusy / w.docksTotal : 0, Tone.good));
            double delta = System.Math.Abs(k.onTimeDelta) >= 0.05 ? k.onTimeDelta : 0;
            tiles.Add(OverviewTile("On-time delivery", AnimatedNumber($"{id}:onTime", k.onTime, n => $"{Js.Fixed(n, 1)}%", Theme.FsSub), delta != 0 ? StylePa.Delta($"{Format.FmtSigned(delta, 1)}%", delta > 0) : null, "last 56 shipments", k.onTime < 85 ? Tone.bad : k.onTime < 92 ? Tone.warn : (Tone?)null, () => OpenTab(HudTab.performance), "Share of recent shipments completed before their deadline. Opens the Performance tab."));
            tiles.Add(OverviewTile("Active shipments", AnimatedNumber($"{id}:active", k.activeShipments, Format.FmtInt, Theme.FsSub, false), k.late > 0 ? Unit($"{k.late} late", Theme.Red700) : null, $"{k.inboundShipments} in · {k.outboundShipments} out", k.late > 0 ? Tone.bad : (Tone?)null, () =>
            {
                fleetTab = "orders";
                panelDirty = true;
            }, "Orders and deliveries not yet completed. Lists them below, the most urgent first."));
            tiles.Add(OverviewTile("Outbound today", AnimatedNumber($"{id}:outbound", w.outboundToday, Format.FmtInt, Theme.FsSub, false), Unit("trucks"), $"{w.inboundToday} inbound received"));
            tiles.Add(OverviewTile("Put-aways today", AnimatedNumber($"{id}:putaway", w.putawayToday, Format.FmtInt, Theme.FsSub, false), Unit("pallets"), "stored in racks"));
            // .tiles: 8 px apart, 12 px under the status line
            tiles.style.marginTop = 4;
            c.Add(tiles);

            ChallengeCard(c, s);
            Attention(c, s);
            PeakSection(c, s);
            DailyTargetSection(c, s);
            // round 8: the board's month under the day's target (HudProgression8)
            BoardCard(c, s);
            Fleet(c, s);
            Tracking(c, s);
            GoalsCard(c);
        }

        /// <summary>A figure's unit beside it (Panel.module.css .tileValue small: semibold, quiet ink), or a coloured note in bold (.badText).</summary>
        static Label Unit(string text, Color? color = null) => StylePa.Text(text, Theme.FsCaption, color ?? Theme.Ink500, color != null ? 700 : 600, false);

        /// <summary>
        /// A number tile of the Overview and the Stock tab (Panel.module.css .tile): a pale card with a light line, the label,
        /// the figure in extra-bold with its unit, a thin bar, the line under it; a figure that needs a look takes its tone's
        /// wash (.tileWarn, .tileBad), and one that opens something turns pale blue under the pointer.
        /// </summary>
        static VisualElement OverviewTile(string label, VisualElement value, VisualElement unit, string sub, Tone? tone = null, System.Action onClick = null, string tooltip = null, double? bar = null, Tone barTone = Tone.info)
        {
            var t = new VisualElement();
            bool look = tone != null && (tone.Value == Tone.warn || tone.Value == Tone.bad);
            t.style.backgroundColor = look ? Theme.ToneWash(tone.Value) : Theme.Ink50;
            Theme.Border(t, look ? Theme.ToneSoft(tone.Value) : Theme.Ink100);
            Ui.Round(t, Theme.RadiusMd);
            StylePa.Pad(t, 9, 11, 10, 11);
            t.style.width = new Length(48.5f, LengthUnit.Percent);
            t.style.marginTop = 8;
            t.Add(StylePa.Ellipsis(StylePa.Text(label, Theme.FsCaption, Theme.Ink500)));
            if (value is Label figure) Theme.Weight(figure, 800);
            var v = Ui.Row(4, false);
            v.style.alignItems = Align.FlexEnd;
            Ui.Kids(v, value, unit);
            if (unit != null) unit.style.marginBottom = 1;
            v.style.marginTop = 3;
            t.Add(v);
            if (bar != null)
            {
                var b = Ui.Bar(bar.Value, barTone, -1, 4);
                b.style.marginTop = 6;
                t.Add(b);
            }
            if (!string.IsNullOrEmpty(sub))
            {
                var sl = StylePa.Text(sub, Theme.FsCaption, Theme.Ink400);
                sl.style.marginTop = 3;
                t.Add(sl);
            }
            if (onClick == null && !string.IsNullOrEmpty(tooltip)) t.tooltip = tooltip;
            // button.tile:hover: a pale blue face and a blue line
            return StylePa.Click(t, onClick, tooltip, Theme.Blue50, Theme.Blue200);
        }

        /// <summary>The Fix and Open buttons' hints (the original's FIX_TITLE).</summary>
        static string FixTitle(Views.IssueTab t) => t == Views.IssueTab.staff ? "Open the Staff tab" : t == Views.IssueTab.contracts ? "Open the Contracts tab" : t == Views.IssueTab.schedule ? $"Open the Dock schedule ({Keybinds.Cap("schedule")})" : "Open upgrades";

        static HudTab TabOf(Views.IssueTab t) => t == Views.IssueTab.staff ? HudTab.staff : t == Views.IssueTab.contracts ? HudTab.contracts : t == Views.IssueTab.schedule ? HudTab.schedule : HudTab.upgrades;

        void Attention(VisualElement c, GameState s)
        {
            var items = Views.Bottlenecks(s);
            if (items.Count == 0) return;
            var body = Ui.Section(c, "Needs attention", $"{items.Count} issue{(items.Count == 1 ? "" : "s")}");
            foreach (var b in items)
            {
                // Panel.module.css .alert: a card in its tone's tint (red, amber, else pale blue), no line, the icon in the
                // tone's ink, the title dark and bold, the detail in mid ink, and a white Fix button on the right
                Color face = b.tone == Tone.bad ? Theme.Red100 : b.tone == Tone.warn ? Theme.Amber100 : Theme.Blue50;
                Color ink = b.tone == Tone.bad ? Theme.Red700 : b.tone == Tone.warn ? Theme.Amber700 : Theme.Blue700;
                var box = Ui.Row(6);
                box.style.backgroundColor = face;
                Ui.Round(box, 9);
                box.style.marginTop = body.childCount > 0 ? 5 : 0;
                var r = Ui.Row(9, false);
                Ui.Pad(r, 8, 9);
                var text = new VisualElement();
                text.Add(StylePa.Text(b.title, Theme.FsMeta, Theme.Ink900, 700));
                var detail = StylePa.Text(b.detail, Theme.FsCaption, Theme.Ink600);
                detail.style.marginTop = 1;
                text.Add(detail);
                var fix = Views.BottleneckTab(b);
                Button fixButton = null;
                if (fix != null)
                {
                    var tabTo = TabOf(fix.Value);
                    // its own click only: the card behind it selects the thing (.alertFix: white at 85 %, bold blue, underlined under the pointer)
                    fixButton = Own(StylePa.Link(b.contracts == true ? "Open" : "Fix", () => OpenTab(tabTo), FixTitle(fix.Value), Theme.FsBody, 700, Theme.Blue700));
                    fixButton.style.alignSelf = Align.Center;
                    fixButton.style.minHeight = 24;
                    Ui.Pad(fixButton, 4, 8);
                    fixButton.style.marginRight = 8;
                    fixButton.style.backgroundColor = StylePa.FixFace;
                    Ui.Round(fixButton, 6);
                    var fb = fixButton;
                    fb.RegisterCallback<PointerEnterEvent>(_ => fb.style.backgroundColor = Theme.Paper);
                    fb.RegisterCallback<PointerLeaveEvent>(_ => fb.style.backgroundColor = StylePa.FixFace);
                }
                // a circle for a problem, a triangle for a warning, an i for the rest (the original's ALERT_ICON)
                var icon = Icon(b.tone == Tone.bad ? "circle-alert" : b.tone == Tone.warn ? "triangle-alert" : "info", 16, ink);
                icon.style.marginTop = 1;
                Ui.Kids(r, icon, Ui.Grow(text));
                Ui.Kids(box, Ui.Grow(r), fixButton);
                var entity = b.entity;
                // .alert:hover: a shade darker
                if (entity != null) StylePa.Click(box, () => Select(entity), "Show it", StylePa.Dim(face));
                else if (fix != null)
                {
                    var tabTo = TabOf(fix.Value);
                    StylePa.Click(box, () => OpenTab(tabTo), null, StylePa.Dim(face));
                }
                body.Add(box);
            }
        }

        void Fleet(VisualElement c, GameState s)
        {
            int busy = s.docks.CountWhere(d => !string.IsNullOrEmpty(d.truckId));
            int working = s.forklifts.CountWhere(f => !string.IsNullOrEmpty(f.taskId));
            int trucks = s.trucks.CountWhere(t => !(t.status == TruckStatus.inTransit && !t.spawned));
            // every open order, the most urgent first (OrderViews.Board), counted on its option as the others are
            var board = fleetTab == "orders" ? OrderViews.Board(s) : null;
            int orders = s.shipments.CountWhere(x => x.status != ShipmentStatus.delivered && x.status != ShipmentStatus.cancelled);
            var body = Ui.Section(c, "Docks, forklifts, trucks and orders");
            // FleetSection: each option's count in the faint ink beside its name
            string Count(string n) => StylePa.Col(n, Theme.Ink400);
            var segments = Ui.Segmented(fleetTab, new[] { ("docks", $"Docks {Count($"{busy}/{s.docks.Count}")}"), ("forklifts", $"Forklifts {Count($"{working}/{s.forklifts.Count}")}"), ("trucks", $"Trucks {Count($"{trucks}")}"), ("orders", $"Orders {Count($"{orders}")}") }, v =>
            {
                fleetTab = v;
                panelDirty = true;
            });
            // each option's hint, as the original's Segmented titles
            string[] segmentHints = { "Each dock door and the truck at it", "Each forklift, its operator, work and battery", "Every truck on site or on its way", "Every open order, the most urgent first: its time left and what holds it up" };
            for (int i = 0; i < segments.childCount && i < segmentHints.Length; i++) segments[i].tooltip = segmentHints[i];
            // the picker sits at the start as wide as its options (FleetSection's justify-self: start), 6 px over the rows
            segments.style.alignSelf = Align.FlexStart;
            for (int i = 0; i < segments.childCount; i++) segments[i].style.flexGrow = 0;
            segments.style.marginBottom = 6;
            body.Add(segments);
            if (fleetTab == "forklifts") ServiceAdviceBox(body, s);
            if (fleetTab == "docks")
                foreach (var r in Views.DockRows(s))
                {
                    string id = r.id;
                    var main = r.truckId != null ? $"{r.truckId} · {r.carrier}" : r.queue > 0 ? $"{r.queue} truck{(r.queue == 1 ? "" : "s")} queued" : "No truck assigned";
                    string label = r.label.Contains(" · ") ? r.label.Substring(0, r.label.IndexOf(" · ")) : r.label;
                    // the door's mode after its name, unless the name says it already ("Inbound door 1", not "Inbound door 1 (inbound)")
                    string mode = r.mode != DockMode.any && !r.name.StartsWith(r.mode.ToString(), System.StringComparison.OrdinalIgnoreCase) ? $" ({r.mode})" : "";
                    PointsAt(ListRow(body, r.name + mode, main, label, r.tone, r.progress, r.cargo, () => Select(new EntityRef(EntityKind.dock, id)), selected?.kind == EntityKind.dock && selected.id == id, Tone.good, r.truckId != null ? Theme.ToneFill(r.tone) : (Color?)null), new EntityRef(EntityKind.dock, id));
                }
            else if (fleetTab == "forklifts")
                foreach (var r in Views.ForkliftRows(s))
                {
                    string id = r.id;
                    // nobody aboard: said in bold amber, as the original's noCrew
                    string op = r.@operator == "No operator" ? StylePa.Strong("No operator", Theme.Amber700) : r.@operator.Split(' ')[0];
                    PointsAt(ListRow(body, $"{r.id} · {op}", r.activity, r.status, r.tone, r.battery / 100, $"{(r.status == "Charging" ? "⚡ " : "")}{r.battery}%", () => Select(new EntityRef(EntityKind.forklift, id)), selected?.kind == EntityKind.forklift && selected.id == id, r.battery < 20 ? Tone.bad : r.battery < 40 ? Tone.warn : Tone.good), new EntityRef(EntityKind.forklift, id));
                }
            else if (fleetTab == "orders") OrdersList(body, board);
            else
            {
                var truckRows = Views.TruckRows(s);
                if (truckRows.Count == 0 && s.yard?.tractor == null)
                {
                    // FleetSection .empty
                    var none = StylePa.Text("No trucks on the books right now.", Theme.FsMeta, Theme.Ink500);
                    Ui.Pad(none, 14, 6);
                    body.Add(none);
                }
                // the yard tractor heads the list (HudPages3)
                TractorRow(body, s);
                foreach (var r in truckRows)
                {
                    string id = r.id;
                    PointsAt(ListRow(body, $"{r.id} {(r.direction == TruckDirection.inbound ? "↓" : "↑")}", $"{r.carrier} · {r.where}", r.status, r.tone, r.progress, r.eta, () => Select(new EntityRef(EntityKind.truck, id)), selected?.kind == EntityKind.truck && selected.id == id), new EntityRef(EntityKind.truck, id));
                }
                // a link under the list (Panel.module.css .link: bold blue, underlined under the pointer)
                var link = StylePa.Link("Dock schedule: move booked arrivals", () => OpenTab(HudTab.schedule), $"Booked arrivals you can move to quieter quarter-hours ({Keybinds.Cap("schedule")})");
                link.style.marginTop = 6;
                body.Add(link);
            }
        }

        /// <summary>
        /// The Orders option of the fleet list: every open order, the most urgent first (OrderViews.Board), one row each
        /// with its direction, who it is for (or, in its tone's dot, what holds it up), its status, how many of its pallets
        /// have moved and the time left on its clock. A row opens the order's panel.
        /// </summary>
        void OrdersList(VisualElement body, OrderBoard board)
        {
            if (board == null || board.rows.Count == 0)
            {
                var none = StylePa.Text("No open orders right now.", Theme.FsMeta, Theme.Ink500);
                Ui.Pad(none, 14, 6);
                body.Add(none);
                return;
            }
            // the counts first, the late ones in red and the held-up ones in amber (the quiet ink when there are none)
            var counts = new List<string>();
            if (board.late > 0) counts.Add(StylePa.Strong($"{board.late} late", Theme.Red700));
            if (board.held > 0) counts.Add(StylePa.Strong($"{board.held} held up", Theme.Amber700));
            counts.Add($"{board.rows.Count} open");
            var head = StylePa.Text($"{string.Join(StylePa.Col(" · ", Theme.Ink400), counts)} {StylePa.Col("· most urgent first", Theme.Ink400)}", Theme.FsCaption, Theme.Ink500, 500, false);
            head.style.marginBottom = 4;
            body.Add(head);
            // a busy hub can have dozens open: the most urgent ORDERS_SHOWN, and a link for the rest, so the sections under
            // the list stay in reach
            int shown = ordersAll ? board.rows.Count : Mathf.Min(board.rows.Count, ORDERS_SHOWN);
            for (int i = 0; i < shown; i++)
            {
                var r = board.rows[i];
                string id = r.id;
                string rush = r.priority != Priority.standard ? $"{r.priority.ToString().ToUpperInvariant()} · " : "";
                string where = r.door != "" ? $" · {r.door}" : "";
                // the pallets first, so the count shows however narrow the row ("2/5 · Northgate Retail · Dock 2")
                string main = r.hold ?? $"{r.pallets} · {rush}{r.party}{where}";
                bool on = selected?.kind == EntityKind.shipment && selected.id == id;
                var row = ListRow(body, $"{id} {(r.inbound ? "↓" : "↑")}", main, r.status, r.tone, r.progress, r.clock, () => Select(new EntityRef(EntityKind.shipment, id)), on,
                    r.late ? Tone.bad : Tone.good, r.hold != null ? Theme.ToneFill(r.holdTone) : (Color?)null);
                // the pointer on an order marks its truck in the world, while it has one there
                if (r.truckId != null) PointsAt(row, new EntityRef(EntityKind.truck, r.truckId));
            }
            if (board.rows.Count > ORDERS_SHOWN)
            {
                var more = StylePa.Link(ordersAll ? $"Show the {ORDERS_SHOWN} most urgent only" : $"Show all {board.rows.Count} open orders", () =>
                {
                    ordersAll = !ordersAll;
                    panelDirty = true;
                }, ordersAll ? "Fewer rows, so the sections below stay in reach" : $"{board.rows.Count - ORDERS_SHOWN} more, less urgent");
                more.style.marginTop = 6;
                body.Add(more);
            }
        }

        /// <summary>Open orders the list shows before its "Show all" link.</summary>
        const int ORDERS_SHOWN = 12;

        /// <summary>The Orders list shows every open order, not only the most urgent ORDERS_SHOWN.</summary>
        bool ordersAll;

        /// <summary>A list row's name column: one width for every row, so the lines beside the names start in one column; a longer name ends in an ellipsis (its full text under the pointer).</summary>
        const float ListNameWidth = 140;

        /// <summary>
        /// One row of a list (FleetSection .row): a name, a line beside it, a chip and a bar or a figure at the end; 40 px
        /// tall, a hairline between rows, the pale ink face under the pointer and the chosen one in pale blue. The columns
        /// never overlap: the name is ListNameWidth wide in every row (a longer one ends in an ellipsis), the end keeps
        /// its whole figure ("waiting 1 h 40 min") however wide, and the line between them gives way, ending in an
        /// ellipsis, at any interface size.
        /// </summary>
        static VisualElement ListRow(VisualElement parent, string name, string main, string chip, Tone tone, double? bar, string end, System.Action onClick, bool on, Tone barTone = Tone.good, Color? dot = null, VisualElement lead = null)
        {
            var r = Ui.Row(6);
            StylePa.ListRow(r, parent, 40, on, false);
            // .cellId b: bold, the darkest ink; a fixed 112 px let a long name ("Inbound door 1") run under the next column
            var n = StylePa.Ellipsis(StylePa.Text(name, Theme.FsMeta, Theme.Ink900, 700, false));
            n.style.width = ListNameWidth;
            n.style.minWidth = ListNameWidth;
            n.style.maxWidth = ListNameWidth;
            n.style.flexShrink = 0;
            // (only a name long enough to be cut repeats itself under the pointer)
            if (name.Length > 16 && name.IndexOf('<') < 0) n.tooltip = name;
            // .cellMain .dim: the quieter line
            var m = StylePa.Ellipsis(StylePa.Text(main, Theme.FsCaption, Theme.Ink500, 500, false));
            m.tooltip = main;
            // .cellEnd: at least 52 px, the bar 52 wide and the figure under it, right-aligned; the figure never cut
            var tail = new VisualElement();
            tail.style.minWidth = 52;
            tail.style.flexShrink = 0;
            tail.style.alignItems = Align.FlexEnd;
            if (bar != null) tail.Add(Ui.Bar(bar.Value, barTone, 52, 4));
            if (!string.IsNullOrEmpty(end))
            {
                var e = bar != null ? StylePa.Text(end, Theme.FsCaption, Theme.Ink600, 600, false) : StylePa.Text(end, Theme.FsCaption, Theme.Ink500, 500, false);
                if (bar != null) e.style.marginTop = 3;
                e.style.flexShrink = 0;
                tail.Add(e);
            }
            VisualElement mainCell = m;
            if (dot != null)
            {
                // a dot in the docked truck's tone before its id (the original's dirDot)
                lead = StylePa.Dot(dot.Value, 7);
            }
            if (lead != null)
            {
                var cell = Ui.Row(5);
                Ui.Kids(cell, lead, Ui.Grow(m));
                mainCell = cell;
            }
            // .chip: at most 92 px, then an ellipsis
            var c = StylePa.Ellipsis(Ui.Chip(chip, tone));
            c.style.maxWidth = 92;
            Ui.Kids(r, n, Ui.Grow(mainCell), c, tail);
            parent.Add(StylePa.Click(r, onClick, null, on ? Theme.Blue50 : Theme.Ink50));
            return r;
        }

        /// <summary>The thing in the world each list row stands for (rows of the panel drawn now), so the pointer on a row marks it there.</summary>
        readonly Dictionary<VisualElement, EntityRef> rowPoints = new Dictionary<VisualElement, EntityRef>();

        /// <summary>A list row stands for this thing in the world: with the pointer on the row, the world marks it as it marks a thing under the pointer.</summary>
        void PointsAt(VisualElement row, EntityRef e)
        {
            if (row != null && e != null) rowPoints[row] = e;
        }

        /// <summary>
        /// The thing the list row under the pointer stands for, or null when the pointer is on no such row. Found by picking
        /// the panel every frame (as the hover hints are), not by enter and leave events, which a panel drawn again a few
        /// times a second would lose.
        /// </summary>
        EntityRef RowPointedAt()
        {
            if (rowPoints.Count == 0 || panel == null || panel.style.display == DisplayStyle.None) return null;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var p = doc != null && doc.rootVisualElement != null ? doc.rootVisualElement.panel : null;
            if (mouse == null || p == null) return null;
            var pos = mouse.position.ReadValue();
            var at = RuntimePanelUtils.ScreenToPanel(p, new Vector2(pos.x, Screen.height - pos.y));
            for (var e = p.Pick(at); e != null && e != panelBody; e = e.parent)
                if (rowPoints.TryGetValue(e, out var r)) return r;
            return null;
        }

        void Tracking(VisualElement c, GameState s)
        {
            // one the player did not pick moves on to the next shipment under way a little after it is done; the tracked
            // one stays in the list after it finishes, so the counter and arrows always have it to work from
            bool picked = trackPickedId != null && trackPickedId == trackedShipment;
            var next = picked ? null : Views.NextTracked(s, trackedShipment);
            var sh = !string.IsNullOrEmpty(trackedShipment) ? s.shipments[trackedShipment] : null;
            if (next != null) TrackShipment(next, false);
            else if (sh == null)
            {
                // fall back to the most relevant shipment if the tracked one disappeared
                var first = Views.ShipmentList(s, trackedShipment);
                if (first.Count > 0) TrackShipment(first[0].id, false);
            }
            var list = Views.ShipmentList(s, trackedShipment);
            sh = !string.IsNullOrEmpty(trackedShipment) ? s.shipments[trackedShipment] : null;
            TrackingSection(c, s, sh != null ? Views.Tracking(s, sh) : null, list);
        }

        // (GoalsCard and GoalsPage, the Overview's goals and the Goals tab, are in HudOverlays.cs with the achievements)

        // -------------------------------------------------------------------------------------------------------------
        // Stock

        /// <summary>
        /// Stock tab (the original StockPanel): how full the racks are, every product's units on hand against its reorder
        /// point (with an expedited reorder when it runs low, off with the reason when the command would refuse it), and
        /// the storage strategy that decides where put-aways go. A parcel hub's page speaks of its holding rows, where
        /// the sorters push the cages and the strategy steers only the forklifts (StockViews).
        /// </summary>
        void StockPage(VisualElement c, GameState s)
        {
            var w = Views.Summary(s);
            var rows = Views.InventoryRows(s);
            var words = StockViews.Words(s);
            int low = rows.Count(r => r.active && (r.tone == Tone.bad || r.tone == Tone.warn));
            // the same tiles as the Overview's (Panel.module.css .tile)
            var tiles = Ui.Tiles();
            string zones = (w.coldCapacity > 0 ? $" · cold {w.coldUsed}/{w.coldCapacity}" : "") + (w.hazardUsed > 0 ? $" · hazard {w.hazardUsed}/{w.hazardCapacity}" : "");
            var stockTile = OverviewTile("Stock on hand", Ui.T(Format.FmtInt(w.stockUnits), Theme.FsSub, Theme.Ink900, true, false), Unit("units"), $"{w.used}/{w.capacity} positions · {Js.S(JsMath.Round(w.utilization * 100))}%{zones}", null, null, null, w.utilization, w.utilization > 0.9 ? Tone.warn : Tone.info);
            stockTile.tooltip = words.stockTip;
            tiles.Add(stockTile);
            var lowTile = OverviewTile("Running low", Ui.T(Js.S(low), Theme.FsSub, Theme.Ink900, true, false), Unit(low == 1 ? "product" : "products"), low > 0 ? "Reorder, or wait for the client’s next delivery" : "Everything is above its reorder point");
            lowTile.tooltip = "Products below their reorder point: orders for them may leave short.";
            tiles.Add(lowTile);
            tiles.style.marginTop = 4;
            c.Add(tiles);
            // .explainLine: medium weight, quiet ink, 12 px under the tiles
            var explain = StylePa.Text(words.explain, Theme.FsMeta, Theme.Ink500, 500);
            explain.style.marginTop = 12;
            explain.style.marginLeft = 2;
            explain.style.marginRight = 2;
            c.Add(explain);

            var body = Ui.Section(c, "Products", "units");
            var cmd = runner.Commands;
            foreach (var r in rows)
            {
                // Panel.module.css .row: 34 px, a hairline between rows
                var row = Ui.Row(9);
                StylePa.ListRow(row, body, 34);
                row.tooltip =$"{r.sku} · {Format.Plural(r.pallets, words.unit)} {words.kept}{(r.incoming > 0 ? $" · {Js.S(r.incoming)} incoming" : "")}{(r.reserved > 0 ? $" · {Format.Plural(r.reserved, words.unit)} reserved for orders" : "")}{(!string.IsNullOrEmpty(r.note) ? " · no client here orders it any more, so the client who left it takes it away" : "")}";
                var swatch = new VisualElement();
                swatch.style.width = 24;
                swatch.style.height = 24;
                swatch.style.flexShrink = 0;
                Ui.Round(swatch, 6);
                // the product's own colour (a world colour: its cartons)
                swatch.style.backgroundColor = Palette.Hex(Sim.Data.Products.SKU_COLORS.TryGetValue(r.sku, out var hex) ? hex : "#c99a5b");
                // .rowName semibold in the row's ink, .rowSub medium and quieter under it
                var name = new VisualElement();
                name.Add(StylePa.Text(r.name, Theme.FsMeta, Theme.Ink800, 600));
                if (r.incoming > 0) name.Add(StylePa.Text($"+{Format.FmtInt(r.incoming)} arriving", Theme.FsCaption, Theme.Ink500, 500));
                if (r.reserved > 0) name.Add(StylePa.Text($"{Format.Plural(r.reserved, words.unit)} reserved for orders", Theme.FsCaption, Theme.Ink500, 500));
                if (!string.IsNullOrEmpty(r.note)) name.Add(StylePa.Text(r.note, Theme.FsCaption, Theme.Ink500, 500));
                // .rowQty: bold, right-aligned
                var qty = StylePa.Text(Format.FmtInt(r.qty), Theme.FsMeta, Theme.Ink800, 700, false);
                qty.style.unityTextAlign = TextAnchor.MiddleRight;
                VisualElement end;
                // the reorder command's own checks (the credit line, as the order panel's Reorder): no chip it would refuse
                string refusal = r.active && (r.tone == Tone.bad || r.tone == Tone.warn) ? StockViews.ReorderRefusal(s, r.sku) : null;
                if (!r.active || (r.tone != Tone.bad && r.tone != Tone.warn))
                    // in stock, already on its way, or nobody's product any more: nothing to book
                    end = Ui.Chip(r.status, r.tone);
                else if (refusal != null)
                {
                    // off at half strength, with why under the product's name (and on the chip)
                    var off = Ui.Chip($"{r.status} · reorder", r.tone);
                    off.style.opacity = 0.5f;
                    off.tooltip = refusal;
                    name.Add(StylePa.Text(refusal, Theme.FsCaption, Theme.Ink500, 500));
                    end = off;
                }
                else
                {
                    string sku = r.sku;
                    // the chip is a link: its words underlined under the pointer
                    string chipText = $"{r.status} · reorder";
                    var chip = Ui.Chip(chipText, r.tone);
                    chip.RegisterCallback<PointerEnterEvent>(_ => chip.text = $"<u>{chipText}</u>");
                    chip.RegisterCallback<PointerLeaveEvent>(_ => chip.text = chipText);
                    chip.RegisterCallback<ClickEvent>(_ =>
                    {
                        var res = cmd.ReorderSku(sku);
                        if (res.ok) Sound(SoundId.click);
                        Toast(res.message, "", res.ok ? NotificationSeverity.info : NotificationSeverity.warning);
                        panelDirty = true;
                    });
                    chip.tooltip = $"Book an expedited delivery (${Js.S(ECONOMY.reorderFee)} fee)";
                    end = chip;
                }
                Ui.Kids(row, swatch, Ui.Grow(name), qty, end);
                body.Add(row);
            }
            // round 7 (HudGameplay7): the products' reorder levels
            ReorderLevelsSection(c, s);
            // round 8 (HudGameplay8): the overflow store
            OverflowSection(c, s);
            // round 5 (HudSim5): record accuracy, goods in, cycle counts and the racking
            StockControlSection(c, s);
            // gameplay depth, round 3 (HudDepth3): a running client's products sitting unordered in the racks
            SlowStockSection(c, s);
            StorageSection(c, s);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Performance

        /// <summary>
        /// The career's rescue loan, once the bank has paid it in (Settings → Rescue loan): what is still owed and how it is
        /// repaid, or that it is paid off. Nothing for a career that has not needed one.
        /// </summary>
        void LoanSection(VisualElement c)
        {
            var loan = runner.Net.progress.loan;
            if (loan == null) return;
            bool owing = loan.owed > 0;
            var box = TintBlock(owing ? Theme.Amber500 : Theme.Green500);
            box.Add(Ui.T(owing ? "Rescue loan" : "Rescue loan repaid", Theme.FsMeta, Theme.Ink900, true));
            string text = owing
                ? $"{Format.FmtMoney(loan.owed)} of {Format.FmtMoney(loan.total)} still owed to the bank (lent {Format.FmtMoney(loan.amount)} on day {loan.day}). A quarter of each day's takings goes to it at midnight, never taking the account below zero. A career gets one: below the credit line again, it ends."
                : $"The {Format.FmtMoney(loan.total)} lent on day {loan.day} is paid off. A career gets one rescue: below the credit line again, it ends.";
            var t = StylePb.Text(text, Theme.FsCaption, Theme.Ink600, 500);
            t.style.marginTop = 4;
            box.Add(t);
            c.Add(box);
        }

        /// <summary>
        /// The way back to the last day report, operations KPIs with their trends, where the trucks' time went, forklift
        /// traffic and its heat map, the day's money, the rescue loan and reputation, the site office, recent ledger lines and
        /// the previous days (the original PerformancePanel; the sections are in HudPages3).
        /// </summary>
        void PerformancePage(VisualElement c, GameState s)
        {
            var p = Views.Perf(s);
            // the day report's card closes for good with its ×: here it opens again (HudOverlays.OpenDayReport)
            DayReportStrip(c);
            OperationsSection(c, s, p);
            DelaySection(c, s);
            TrafficSection(c, s);
            FinancesSection(c, s, p);
            LoanSection(c);
            OfficeSection(c, s);
            TransactionsSection(c, s);
            PreviousDaysSection(c, s);
        }

        /// <summary>
        /// The newest day report opened again in the left column, as midnight shows it (its card closes for good with its ×,
        /// and Settings can have it off): a button with the report's calendar, the line beside it saying what it opens, the
        /// report key in both; off, with the reason, before the first midnight.
        /// </summary>
        void DayReportStrip(VisualElement c)
        {
            // (the key named only when it opens the report: another shortcut may have it first)
            var link = DayReports.LastReportLink(runner.Net.States, Keybinds.CapIfFires("lastReport"), ReportOpenDay);
            int day = link.day;
            var row = Ui.Row(10);
            var open = IconBtn("calendar-clock", link.label, () => OpenDayReport(day), false, link.enabled, link.note);
            open.style.flexShrink = 0;
            var note = Ui.T(link.note, Theme.FsCaption, Theme.Ink500);
            Ui.Kids(row, open, Ui.Grow(note));
            c.Add(row);
        }
    }
}
