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
            var header = Ui.Row(10);
            header.style.marginTop = 8;
            var head = new VisualElement();
            head.Add(Ui.T($"{size.ToUpperInvariant()} · {site.code}", 11, Ui.Muted, true));
            head.Add(Ui.T(site.name, 18, Ui.Ink, true));
            head.Add(Ui.T($"{site.address} · Network level {s.progress.level} {lvl.name}", 12, Ui.Muted));
            if (s.building != null) head.Add(Ui.T($"Takes {Warehouse.SizeNames(Warehouse.SiteTrucks(s))}", 12, Ui.Muted));
            Ui.Kids(header, IconTile("warehouse", Tone.info), Ui.Grow(head));
            c.Add(header);

            var status = Ui.Row();
            status.style.marginTop = 8;
            var counts = Ui.Row(0);
            counts.Add(Ui.T($"<b>{w.docked}</b> docked · <b>{w.arriving}</b> arriving · <b>{w.staged}</b> staged", 12, Ui.Muted, false, false));
            if (k.trucksWaiting > 0)
            {
                counts.Add(Ui.T(" · ", 12, Ui.Muted, false, false));
                var waiting = Ui.T($"{k.trucksWaiting} waiting", 12, k.trucksWaiting >= 3 ? Ui.ToneColor(Tone.warn) : Ui.Ink, true, false);
                waiting.tooltip = "Trucks at the gate or in staging without a dock";
                counts.Add(waiting);
            }
            Ui.Kids(status, Ui.Chip(w.status, w.statusTone), counts);
            c.Add(status);

            var tiles = Ui.Tiles();
            string zones = (w.coldCapacity > 0 ? $" · cold {w.coldUsed}/{w.coldCapacity}" : "") + (w.hazardUsed > 0 ? $" · hazard {w.hazardUsed}/{w.hazardCapacity}" : "");
            string id = s.siteId;
            tiles.Add(OverviewTile("Stock on hand", AnimatedNumber($"{id}:stock", w.stockUnits, Format.FmtInt), Unit("units"), $"{w.used}/{w.capacity} positions · {Js.S(JsMath.Round(w.utilization * 100))}%{zones}", null, () => OpenTab(HudTab.stock), "Units in rack storage, and how full the racks are. Opens the Stock tab.", w.utilization, w.utilization > 0.9 ? Tone.warn : Tone.info));
            tiles.Add(OverviewTile("Truck bays", Ui.T($"{w.docksBusy} / {w.docksTotal}", 20, Ui.Ink, true, false), Unit("busy"), w.docksOffline > 0 ? $"{w.docksOffline} offline" : $"{w.stallsUsed}/{w.stallsTotal} staging bays used", null, null, "Docks with a truck docked or on its way.", w.docksTotal > 0 ? (double)w.docksBusy / w.docksTotal : 0, Tone.good));
            double delta = System.Math.Abs(k.onTimeDelta) >= 0.05 ? k.onTimeDelta : 0;
            tiles.Add(OverviewTile("On-time delivery", AnimatedNumber($"{id}:onTime", k.onTime, n => $"{Js.Fixed(n, 1)}%"), delta != 0 ? Unit($"{Format.FmtSigned(delta, 1)}%", Ui.ToneColor(delta > 0 ? Tone.good : Tone.bad)) : null, "last 56 shipments", k.onTime < 85 ? Tone.bad : k.onTime < 92 ? Tone.warn : (Tone?)null, () => OpenTab(HudTab.performance), "Share of recent shipments completed before their deadline. Opens the Performance tab."));
            tiles.Add(OverviewTile("Active shipments", AnimatedNumber($"{id}:active", k.activeShipments, Format.FmtInt, 20, false), k.late > 0 ? Unit($"{k.late} late", Ui.ToneColor(Tone.bad)) : null, $"{k.inboundShipments} in · {k.outboundShipments} out", k.late > 0 ? Tone.bad : (Tone?)null, () =>
            {
                fleetTab = "trucks";
                panelDirty = true;
            }, "Orders and deliveries not yet completed. Shows the trucks below."));
            tiles.Add(OverviewTile("Outbound today", AnimatedNumber($"{id}:outbound", w.outboundToday, Format.FmtInt, 20, false), Unit("trucks"), $"{w.inboundToday} inbound received"));
            tiles.Add(OverviewTile("Put-aways today", AnimatedNumber($"{id}:putaway", w.putawayToday, Format.FmtInt, 20, false), Unit("pallets"), "stored in racks"));
            c.Add(tiles);

            Attention(c, s);
            PeakSection(c, s);
            DailyTargetSection(c, s);
            Fleet(c, s);
            Tracking(c, s);
            GoalsCard(c);
        }

        static Label Unit(string text, Color? color = null) => Ui.T(text, 11, color ?? Ui.Muted, color != null, false);

        /// <summary>A number tile of the Overview (Ui.Tile with an eased value and a unit that can carry a tone).</summary>
        static VisualElement OverviewTile(string label, VisualElement value, VisualElement unit, string sub, Tone? tone = null, System.Action onClick = null, string tooltip = null, double? bar = null, Tone barTone = Tone.info)
        {
            var t = new VisualElement();
            t.style.backgroundColor = Ui.Card;
            Ui.Round(t, 6);
            Ui.Pad(t, 8, 10);
            t.style.width = new Length(48.5f, LengthUnit.Percent);
            t.style.marginTop = 6;
            if (tone != null)
            {
                t.style.borderLeftWidth = 3;
                t.style.borderLeftColor = Ui.ToneColor(tone.Value);
            }
            t.Add(Ui.T(label, 11, Ui.Muted, false, false));
            var v = Ui.Row(4, false);
            v.style.alignItems = Align.FlexEnd;
            Ui.Kids(v, value, unit);
            v.style.marginTop = 2;
            t.Add(v);
            if (bar != null)
            {
                var b = Ui.Bar(bar.Value, barTone, -1, 4);
                b.style.marginTop = 4;
                t.Add(b);
            }
            if (!string.IsNullOrEmpty(sub))
            {
                var sl = Ui.T(sub, 11, Ui.Faint);
                sl.style.marginTop = 3;
                t.Add(sl);
            }
            if (onClick == null && !string.IsNullOrEmpty(tooltip)) t.tooltip = tooltip;
            return Ui.Clickable(t, onClick, tooltip);
        }

        /// <summary>The Fix and Open buttons' hints (the original's FIX_TITLE).</summary>
        static string FixTitle(Views.IssueTab t) => t == Views.IssueTab.staff ? "Open the Staff tab" : t == Views.IssueTab.contracts ? "Open the Contracts tab" : t == Views.IssueTab.schedule ? "Open the Dock schedule (B)" : "Open upgrades";

        static HudTab TabOf(Views.IssueTab t) => t == Views.IssueTab.staff ? HudTab.staff : t == Views.IssueTab.contracts ? HudTab.contracts : t == Views.IssueTab.schedule ? HudTab.schedule : HudTab.upgrades;

        void Attention(VisualElement c, GameState s)
        {
            var items = Views.Bottlenecks(s);
            if (items.Count == 0) return;
            var body = Ui.Section(c, "Needs attention", $"{items.Count} issue{(items.Count == 1 ? "" : "s")}");
            foreach (var b in items)
            {
                var box = Ui.CardBox(b.tone);
                var r = Ui.Row(8, false);
                var text = new VisualElement();
                text.Add(Ui.T(b.title, 13, Ui.Ink, true));
                text.Add(Ui.T(b.detail, 12, Ui.Muted));
                var fix = Views.BottleneckTab(b);
                Button fixButton = null;
                if (fix != null)
                {
                    var tabTo = TabOf(fix.Value);
                    // its own click only: the card behind it selects the thing
                    fixButton = Own(Ui.Btn(b.contracts == true ? "Open" : "Fix", () => OpenTab(tabTo), false, true, FixTitle(fix.Value)));
                }
                // a circle for a problem, a triangle for a warning, an i for the rest (the original's ALERT_ICON)
                var icon = Icon(b.tone == Tone.bad ? "circle-alert" : b.tone == Tone.warn ? "triangle-alert" : "info", 16, Ui.ToneColor(b.tone));
                icon.style.marginTop = 1;
                Ui.Kids(r, icon, Ui.Grow(text), fixButton);
                box.Add(r);
                var entity = b.entity;
                if (entity != null) Ui.Clickable(box, () => Select(entity), "Show it");
                else if (fix != null)
                {
                    var tabTo = TabOf(fix.Value);
                    Ui.Clickable(box, () => OpenTab(tabTo));
                }
                body.Add(box);
            }
        }

        void Fleet(VisualElement c, GameState s)
        {
            int busy = s.docks.CountWhere(d => !string.IsNullOrEmpty(d.truckId));
            int working = s.forklifts.CountWhere(f => !string.IsNullOrEmpty(f.taskId));
            int trucks = s.trucks.CountWhere(t => !(t.status == TruckStatus.inTransit && !t.spawned));
            var body = Ui.Section(c, "Docks, forklifts and trucks");
            var segments = Ui.Segmented(fleetTab, new[] { ("docks", $"Docks {busy}/{s.docks.Count}"), ("forklifts", $"Forklifts {working}/{s.forklifts.Count}"), ("trucks", $"Trucks {trucks}") }, v =>
            {
                fleetTab = v;
                panelDirty = true;
            });
            // each option's hint, as the original's Segmented titles
            string[] segmentHints = { "Each dock door and the truck at it", "Each forklift, its operator, work and battery", "Every truck on site or on its way" };
            for (int i = 0; i < segments.childCount && i < segmentHints.Length; i++) segments[i].tooltip = segmentHints[i];
            body.Add(segments);
            if (fleetTab == "forklifts") ServiceAdviceBox(body, s);
            if (fleetTab == "docks")
                foreach (var r in Views.DockRows(s))
                {
                    string id = r.id;
                    var main = r.truckId != null ? $"{r.truckId} · {r.carrier}" : r.queue > 0 ? $"{r.queue} truck{(r.queue == 1 ? "" : "s")} queued" : "No truck assigned";
                    string label = r.label.Contains(" · ") ? r.label.Substring(0, r.label.IndexOf(" · ")) : r.label;
                    ListRow(body, r.name + (r.mode != DockMode.any ? $" ({r.mode})" : ""), main, label, r.tone, r.progress, r.cargo, () => Select(new EntityRef(EntityKind.dock, id)), selected?.kind == EntityKind.dock && selected.id == id, Tone.good, r.truckId != null ? Ui.ToneColor(r.tone) : (Color?)null);
                }
            else if (fleetTab == "forklifts")
                foreach (var r in Views.ForkliftRows(s))
                {
                    string id = r.id;
                    // nobody aboard: said in bold amber, as the original's noCrew
                    string op = r.@operator == "No operator" ? $"<color=#{ColorUtility.ToHtmlStringRGB(Ui.ToneColor(Tone.warn))}>No operator</color>" : r.@operator.Split(' ')[0];
                    ListRow(body, $"{r.id} · {op}", r.activity, r.status, r.tone, r.battery / 100, $"{(r.status == "Charging" ? "⚡ " : "")}{r.battery}%", () => Select(new EntityRef(EntityKind.forklift, id)), selected?.kind == EntityKind.forklift && selected.id == id, r.battery < 20 ? Tone.bad : r.battery < 40 ? Tone.warn : Tone.good);
                }
            else
            {
                var truckRows = Views.TruckRows(s);
                if (truckRows.Count == 0 && s.yard?.tractor == null) Ui.Add(body, "No trucks on the books right now.", 12, Ui.Muted).style.marginTop = 6;
                // the yard tractor heads the list (HudPages3)
                TractorRow(body, s);
                foreach (var r in truckRows)
                {
                    string id = r.id;
                    ListRow(body, $"{r.id} {(r.direction == TruckDirection.inbound ? "↓" : "↑")}", $"{r.carrier} · {r.where}", r.status, r.tone, r.progress, r.eta, () => Select(new EntityRef(EntityKind.truck, id)), selected?.kind == EntityKind.truck && selected.id == id);
                }
                var link = Ui.Btn("Dock schedule: move booked arrivals", () => OpenTab(HudTab.schedule), false, true, "Booked arrivals you can move to quieter quarter-hours (B)");
                link.style.marginTop = 6;
                link.style.alignSelf = Align.FlexStart;
                body.Add(link);
            }
        }

        /// <summary>One row of a list: a name, a line beside it, a chip and a bar or a figure at the end.</summary>
        static void ListRow(VisualElement parent, string name, string main, string chip, Tone tone, double? bar, string end, System.Action onClick, bool on, Tone barTone = Tone.good, Color? dot = null, VisualElement lead = null)
        {
            var r = Ui.Row(8);
            Ui.Pad(r, 5, 6);
            r.style.marginTop = 2;
            Ui.Round(r, 5);
            if (on) r.style.backgroundColor = new Color(0.18f, 0.37f, 0.82f, 0.25f);
            var n = Ui.T(name, 12, Ui.Ink, true, false);
            n.style.width = 112;
            var m = Ui.T(main, 12, Ui.Muted, false, false);
            m.style.overflow = Overflow.Hidden;
            m.style.textOverflow = TextOverflow.Ellipsis;
            m.tooltip = main;
            var tail = new VisualElement();
            tail.style.width = 64;
            if (bar != null) tail.Add(Ui.Bar(bar.Value, barTone, 64, 4));
            if (!string.IsNullOrEmpty(end)) tail.Add(Ui.T(end, 10, Ui.Faint, false, false));
            VisualElement mainCell = m;
            if (dot != null)
            {
                // a dot in the docked truck's tone before its id (the original's dirDot)
                var d = new VisualElement();
                d.style.width = 7;
                d.style.height = 7;
                d.style.flexShrink = 0;
                Ui.Round(d, 3.5f);
                d.style.backgroundColor = dot.Value;
                lead = d;
            }
            if (lead != null)
            {
                var cell = Ui.Row(5);
                Ui.Kids(cell, lead, Ui.Grow(m));
                mainCell = cell;
            }
            Ui.Kids(r, n, Ui.Grow(mainCell), Ui.Chip(chip, tone), tail);
            parent.Add(Ui.Clickable(r, onClick));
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
        /// point (with an expedited reorder when it runs low), and the storage strategy that decides where put-aways go.
        /// </summary>
        void StockPage(VisualElement c, GameState s)
        {
            var w = Views.Summary(s);
            var rows = Views.InventoryRows(s);
            int low = rows.Count(r => r.active && (r.tone == Tone.bad || r.tone == Tone.warn));
            var tiles = Ui.Tiles();
            string zones = (w.coldCapacity > 0 ? $" · cold {w.coldUsed}/{w.coldCapacity}" : "") + (w.hazardUsed > 0 ? $" · hazard {w.hazardUsed}/{w.hazardCapacity}" : "");
            var stockTile = Ui.Tile("Stock on hand", Format.FmtInt(w.stockUnits), "units", $"{w.used}/{w.capacity} positions · {Js.S(JsMath.Round(w.utilization * 100))}%{zones}", null, null, null, w.utilization, w.utilization > 0.9 ? Tone.warn : Tone.info);
            stockTile.tooltip = "Units in rack storage, and how full the racks are.";
            tiles.Add(stockTile);
            var lowTile = Ui.Tile("Running low", Js.S(low), low == 1 ? "product" : "products", low > 0 ? "Reorder, or wait for the client’s next delivery" : "Everything is above its reorder point");
            lowTile.tooltip = "Products below their reorder point: orders for them may leave short.";
            tiles.Add(lowTile);
            c.Add(tiles);
            var explain = Ui.T("Stock rises when a delivery’s pallets land in the racks and falls as orders are picked. Each client keeps about eight hours of its orders here, so its deliveries follow what it sells.", 12, Ui.Muted);
            explain.style.marginTop = 12;
            c.Add(explain);

            var body = Ui.Section(c, "Products", "units");
            var cmd = runner.Commands;
            foreach (var r in rows)
            {
                var row = Ui.Row(8);
                Ui.Pad(row, 5, 6);
                row.style.marginTop = 2;
                Ui.Round(row, 5);
                row.tooltip = $"{r.sku} · {Format.Plural(r.pallets, "pallet")} in racks{(r.incoming > 0 ? $" · {Js.S(r.incoming)} incoming" : "")}{(r.reserved > 0 ? $" · {Format.Plural(r.reserved, "pallet")} reserved for orders" : "")}{(!string.IsNullOrEmpty(r.note) ? " · no client here orders it any more, so the client who left it takes it away" : "")}";
                var swatch = new VisualElement();
                swatch.style.width = 24;
                swatch.style.height = 24;
                swatch.style.flexShrink = 0;
                Ui.Round(swatch, 6);
                swatch.style.backgroundColor = Palette.Hex(Sim.Data.Products.SKU_COLORS.TryGetValue(r.sku, out var hex) ? hex : "#c99a5b");
                var name = new VisualElement();
                name.Add(Ui.T(r.name, 12, Ui.Ink, true));
                if (r.incoming > 0) name.Add(Ui.T($"+{Format.FmtInt(r.incoming)} arriving", 11, Ui.Faint));
                if (r.reserved > 0) name.Add(Ui.T($"{r.reserved} pallets reserved for orders", 11, Ui.Faint));
                if (!string.IsNullOrEmpty(r.note)) name.Add(Ui.T(r.note, 11, Ui.Faint));
                var qty = Ui.T(Format.FmtInt(r.qty), 13, Ui.Ink, true, false);
                VisualElement end;
                if (!r.active || (r.tone != Tone.bad && r.tone != Tone.warn))
                    // in stock, already on its way, or nobody's product any more: nothing to book
                    end = Ui.Chip(r.status, r.tone);
                else
                {
                    string sku = r.sku;
                    end = Ui.Clickable(Ui.Chip($"{r.status} · reorder", r.tone), () =>
                    {
                        var res = cmd.ReorderSku(sku);
                        if (res.ok) Sound(SoundId.click);
                        Toast(res.message, "", res.ok ? NotificationSeverity.info : NotificationSeverity.warning);
                        panelDirty = true;
                    }, $"Book an expedited delivery (${Js.S(ECONOMY.reorderFee)} fee)");
                }
                Ui.Kids(row, swatch, Ui.Grow(name), qty, end);
                body.Add(row);
            }
            StorageSection(c, s);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Performance

        /// <summary>
        /// Operations KPIs with their trends, where the trucks' time went, forklift traffic and its heat map, the day's
        /// money and reputation, the site office, recent ledger lines and the previous days (the original PerformancePanel;
        /// the sections are in HudPages3).
        /// </summary>
        void PerformancePage(VisualElement c, GameState s)
        {
            var p = Views.Perf(s);
            OperationsSection(c, s, p);
            DelaySection(c, s);
            TrafficSection(c, s);
            FinancesSection(c, s, p);
            OfficeSection(c, s);
            TransactionsSection(c, s);
            PreviousDaysSection(c, s);
        }
    }
}
