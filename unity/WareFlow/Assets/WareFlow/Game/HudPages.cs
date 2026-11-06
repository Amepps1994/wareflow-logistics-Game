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
            var head = new VisualElement();
            head.style.marginTop = 8;
            head.Add(Ui.T($"{size.ToUpperInvariant()} · {site.code}", 11, Ui.Muted, true));
            head.Add(Ui.T(site.name, 18, Ui.Ink, true));
            head.Add(Ui.T($"{site.address} · Network level {s.progress.level} {lvl.name}", 12, Ui.Muted));
            if (s.building != null) head.Add(Ui.T($"Takes {Warehouse.SizeNames(Warehouse.SiteTrucks(s))}", 12, Ui.Muted));
            c.Add(head);

            var status = Ui.Row();
            status.style.marginTop = 8;
            string counts = $"{w.docked} docked · {w.arriving} arriving · {w.staged} staged{(k.trucksWaiting > 0 ? $" · {k.trucksWaiting} waiting" : "")}";
            Ui.Kids(status, Ui.Chip(w.status, w.statusTone), Ui.T(counts, 12, k.trucksWaiting >= 3 ? Ui.ToneColor(Tone.warn) : Ui.Ink));
            c.Add(status);

            var tiles = Ui.Tiles();
            string zones = (w.coldCapacity > 0 ? $" · cold {w.coldUsed}/{w.coldCapacity}" : "") + (w.hazardUsed > 0 ? $" · hazard {w.hazardUsed}/{w.hazardCapacity}" : "");
            tiles.Add(Ui.Tile("Stock on hand", Format.FmtInt(w.stockUnits), "units", $"{w.used}/{w.capacity} positions · {Ui.Pct(w.utilization)}{zones}", null, () => OpenTab(HudTab.stock), "Units in rack storage, and how full the racks are. Opens the Stock tab.", w.utilization, w.utilization > 0.9 ? Tone.warn : Tone.info));
            tiles.Add(Ui.Tile("Truck bays", $"{w.docksBusy} / {w.docksTotal}", "busy", w.docksOffline > 0 ? $"{w.docksOffline} offline" : $"{w.stallsUsed}/{w.stallsTotal} staging bays used", null, null, "Docks with a truck docked or on its way.", w.docksTotal > 0 ? (double)w.docksBusy / w.docksTotal : 0, Tone.good));
            double delta = System.Math.Abs(k.onTimeDelta) >= 0.05 ? k.onTimeDelta : 0;
            tiles.Add(Ui.Tile("On-time delivery", $"{Js.Fixed(k.onTime, 1)}%", delta != 0 ? $"{Format.FmtSigned(delta, 1)}%" : null, "last 56 shipments", k.onTime < 85 ? Tone.bad : k.onTime < 92 ? Tone.warn : (Tone?)null, () => OpenTab(HudTab.performance), "Share of recent shipments completed before their deadline. Opens the Performance tab."));
            tiles.Add(Ui.Tile("Active shipments", Format.FmtInt(k.activeShipments), k.late > 0 ? $"{k.late} late" : null, $"{k.inboundShipments} in · {k.outboundShipments} out", k.late > 0 ? Tone.bad : (Tone?)null, () => fleetTab = "trucks", "Orders and deliveries not yet completed. Shows the trucks below."));
            tiles.Add(Ui.Tile("Outbound today", Format.FmtInt(w.outboundToday), "trucks", $"{w.inboundToday} inbound received"));
            tiles.Add(Ui.Tile("Put-aways today", Format.FmtInt(w.putawayToday), "pallets", "stored in racks"));
            c.Add(tiles);

            Attention(c, s);
            Fleet(c, s);
            Tracking(c, s);
            GoalsCard(c);
        }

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
                    var tabTo = fix.Value == Views.IssueTab.staff ? HudTab.staff : fix.Value == Views.IssueTab.contracts ? HudTab.contracts : fix.Value == Views.IssueTab.schedule ? HudTab.schedule : HudTab.upgrades;
                    fixButton = Ui.Btn(b.contracts == true ? "Open" : "Fix", () => OpenTab(tabTo));
                }
                Ui.Kids(r, Ui.Grow(text), fixButton);
                box.Add(r);
                var entity = b.entity;
                if (entity != null) Ui.Clickable(box, () => Select(entity), "Show it");
                body.Add(box);
            }
        }

        void Fleet(VisualElement c, GameState s)
        {
            int busy = s.docks.CountWhere(d => !string.IsNullOrEmpty(d.truckId));
            int working = s.forklifts.CountWhere(f => !string.IsNullOrEmpty(f.taskId));
            int trucks = s.trucks.CountWhere(t => !(t.status == TruckStatus.inTransit && !t.spawned));
            var body = Ui.Section(c, "Docks, forklifts and trucks");
            body.Add(Ui.Segmented(fleetTab, new[] { ("docks", $"Docks {busy}/{s.docks.Count}"), ("forklifts", $"Forklifts {working}/{s.forklifts.Count}"), ("trucks", $"Trucks {trucks}") }, v =>
            {
                fleetTab = v;
                panelDirty = true;
            }));
            if (fleetTab == "forklifts") ServiceAdviceBox(body, s);
            if (fleetTab == "docks")
                foreach (var r in Views.DockRows(s))
                {
                    string id = r.id;
                    var main = r.truckId != null ? $"{r.truckId} · {r.carrier}" : r.queue > 0 ? $"{r.queue} truck{(r.queue == 1 ? "" : "s")} queued" : "No truck assigned";
                    string label = r.label.Contains(" · ") ? r.label.Substring(0, r.label.IndexOf(" · ")) : r.label;
                    ListRow(body, r.name + (r.mode != DockMode.any ? $" ({r.mode})" : ""), main, label, r.tone, r.progress, r.cargo, () => Select(new EntityRef(EntityKind.dock, id)), selected?.kind == EntityKind.dock && selected.id == id);
                }
            else if (fleetTab == "forklifts")
                foreach (var r in Views.ForkliftRows(s))
                {
                    string id = r.id;
                    string op = r.@operator == "No operator" ? "No operator" : r.@operator.Split(' ')[0];
                    ListRow(body, $"{r.id} · {op}", r.activity, r.status, r.tone, r.battery / 100, $"{(r.status == "Charging" ? "⚡ " : "")}{r.battery}%", () => Select(new EntityRef(EntityKind.forklift, id)), selected?.kind == EntityKind.forklift && selected.id == id, r.battery < 20 ? Tone.bad : r.battery < 40 ? Tone.warn : Tone.good);
                }
            else
            {
                foreach (var r in Views.TruckRows(s))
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
        static void ListRow(VisualElement parent, string name, string main, string chip, Tone tone, double? bar, string end, System.Action onClick, bool on, Tone barTone = Tone.good)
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
            Ui.Kids(r, n, Ui.Grow(m), Ui.Chip(chip, tone), tail);
            parent.Add(Ui.Clickable(r, onClick));
        }

        void Tracking(VisualElement c, GameState s)
        {
            var list = Views.ShipmentList(s, trackedShipment);
            if (list.Count == 0) return;
            var next = Views.NextTracked(s, trackedShipment);
            if (next != null || trackedShipment == null || s.shipments[trackedShipment] == null) trackedShipment = next ?? list[0].id;
            int idx = list.FindIndex(x => x.id == trackedShipment);
            var sh = s.shipments[trackedShipment];
            if (sh == null) return;
            var nav = Ui.Row();
            nav.style.marginTop = 14;
            Ui.Kids(nav, Ui.Btn("‹", () => { trackedShipment = list[(idx - 1 + list.Count) % list.Count].id; panelDirty = true; }), Ui.Grow(Ui.T($"Shipment {idx + 1} of {list.Count}", 11, Ui.Muted, false, false)), Ui.Btn("›", () => { trackedShipment = list[(idx + 1) % list.Count].id; panelDirty = true; }));
            c.Add(nav);
            TrackingBlock(c, s, Views.Tracking(s, sh));
        }

        void GoalsCard(VisualElement c)
        {
            var v = GoalViews.View(runner.Net.States, runner.Net.progress);
            if (v.next.Count == 0) return;
            var body = Ui.Section(c, "Next goals", $"{v.done}/{v.total} · {v.chapter}");
            foreach (var g in v.next) GoalLine(body, g);
            var all = Ui.Btn("All goals (G)", () => OpenTab(HudTab.goals));
            all.style.marginTop = 6;
            all.style.alignSelf = Align.FlexStart;
            body.Add(all);
        }

        static void GoalLine(VisualElement parent, GoalRow g)
        {
            var box = Ui.CardBox(g.done ? Tone.good : g.state == GoalState.locked ? Tone.neutral : g.state == GoalState.active ? Tone.info : (Tone?)null);
            var r = Ui.Row();
            Ui.Kids(r, Ui.Grow(Ui.T(g.title, 13, g.state == GoalState.locked ? Ui.Muted : Ui.Ink, true)), Ui.T(Format.FmtMoney(g.reward), 12, Ui.ToneColor(Tone.good), true, false));
            box.Add(r);
            box.Add(Ui.T(g.detail, 12, Ui.Muted));
            if (!g.done && !string.IsNullOrEmpty(g.progress))
            {
                var p = Ui.Row();
                p.style.marginTop = 4;
                Ui.Kids(p, Ui.Bar(g.share, Tone.info), Ui.T(g.progress, 11, Ui.Muted, false, false));
                box.Add(p);
            }
            if (g.reason != null) box.Add(Ui.T(g.reason, 11, Ui.ToneColor(Tone.warn)));
            if (g.note != null) box.Add(Ui.T(g.note, 11, Ui.ToneColor(Tone.info)));
            if (g.done) box.Add(Ui.T(g.carried ? "Met before goals were kept: no reward" : "Done", 11, Ui.ToneColor(Tone.good)));
            parent.Add(box);
        }

        void GoalsPage(VisualElement c)
        {
            var v = GoalViews.View(runner.Net.States, runner.Net.progress);
            Ui.Add(c, $"{v.done} of {v.total} goals met · {Format.FmtMoney(v.earned)} earned in rewards", 13, Ui.Ink, true).style.marginTop = 8;
            for (int ch = 0; ch < Goals.GOAL_CHAPTERS.Length; ch++)
            {
                var rows = v.rows.Filter(r => r.chapter == ch);
                var body = Ui.Section(c, Goals.GOAL_CHAPTERS[ch], $"{rows.Count(r => r.done)}/{rows.Count}");
                foreach (var g in rows) GoalLine(body, g);
            }
        }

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

        void PerformancePage(VisualElement c, GameState s)
        {
            var p = Views.Perf(s);
            var tiles = Ui.Tiles();
            tiles.Add(Ui.Tile("On time", $"{Js.Fixed(p.onTime, 1)}%", null, $"{p.completed} done today · {p.late} late", p.onTime < 85 ? Tone.bad : p.onTime < 92 ? Tone.warn : (Tone?)null));
            tiles.Add(Ui.Tile("Throughput", Format.FmtInt(p.throughput), "pallets/h", $"{p.crossDocked} cross-docked today"));
            tiles.Add(Ui.Tile("Revenue today", Format.FmtMoney(p.revenueToday), null, $"costs {Format.FmtMoney(p.costsToday)} · penalties {Format.FmtMoney(p.penaltiesToday)}"));
            tiles.Add(Ui.Tile("Reputation", Js.S(p.reputation), null, "of 100"));
            tiles.Add(Ui.Tile("Turnaround", Js.S(p.turnaround), "min", $"average wait {Js.S(p.avgWait)} min"));
            tiles.Add(Ui.Tile("Dock-to-stock", p.dockToStock != null ? Js.S(p.dockToStock.Value) : "—", "min", "gate to the last pallet stocked"));
            tiles.Add(Ui.Tile("Utilisation", $"{Js.S(p.dockUtil)}%", "docks", $"forklifts {Js.S(p.forkliftUtil)}% · racks {Js.S(p.warehouseUtil)}%"));
            tiles.Add(Ui.Tile("Perfect orders", p.perfectRate != null ? $"{Js.S(p.perfectRate.Value)}%" : "—", null, p.movesPerLabourHour != null ? $"{Js.S(p.movesPerLabourHour.Value)} moves per labour hour" : "on time, in full, undamaged"));
            c.Add(tiles);

            var d = DelayViews.View(s);
            var body = Ui.Section(c, "Where time went today", d.totalMinutes > 0 ? $"{DelayViews.LostText(d.totalMinutes)} lost" : null);
            if (d.rows.Count == 0) Ui.Add(body, "No truck has lost time today.", 12, Ui.Muted);
            foreach (var r in d.rows)
            {
                var line = Ui.Row();
                line.style.marginTop = 4;
                var label = Ui.T($"{r.label}{(r.external ? " (outside)" : "")}", 12, Ui.Ink, false, false);
                label.style.width = 170;
                Ui.Kids(line, label, Ui.Bar(r.share, r.external ? Tone.neutral : Tone.warn), Ui.T($"{DelayViews.LostText(r.minutes)}{(r.late > 0 ? $" · {r.late} late" : "")}", 11, Ui.Muted, false, false));
                body.Add(line);
            }
            if (d.advice != null)
            {
                var box = Ui.CardBox(Tone.info);
                box.Add(Ui.T(d.advice.title, 13, Ui.Ink, true));
                box.Add(Ui.T(d.advice.detail, 12, Ui.Muted));
                if (d.advice.upgrade != null || d.advice.staff == true)
                {
                    var go = Ui.Btn(d.advice.staff == true ? "Staff tab" : "Upgrades", () => OpenTab(d.advice.staff == true ? HudTab.staff : HudTab.upgrades));
                    go.style.alignSelf = Align.FlexStart;
                    go.style.marginTop = 4;
                    box.Add(go);
                }
                body.Add(box);
            }

            var rep = Views.ReputationToday(s);
            if (rep.Count > 0)
            {
                var rb = Ui.Section(c, "Reputation today");
                foreach (var r in rep) Ui.Pair(rb, r.label, $"{(r.change > 0 ? "+" : "")}{Js.S(r.change)}", Ui.ToneColor(r.change >= 0 ? Tone.good : Tone.bad));
            }
            var office = StaffViews.OfficeSummary(StaffViews.OfficeOf(s));
            if (office != "") Ui.Add(Ui.Section(c, "The office today"), office, 12, Ui.Muted);
            var lb = Ui.Section(c, "Recent money");
            foreach (var l in Views.LedgerRows(s, 10))
            {
                var r = Ui.Row();
                r.style.marginTop = 3;
                Ui.Kids(r, Ui.T(l.t, 11, Ui.Faint, false, false), Ui.Grow(Ui.T(l.label, 12, Ui.Ink)), Ui.T(Format.FmtMoney(l.amount, true), 12, Ui.ToneColor(l.amount >= 0 ? Tone.good : Tone.bad), true, false));
                lb.Add(r);
            }
        }
    }
}
