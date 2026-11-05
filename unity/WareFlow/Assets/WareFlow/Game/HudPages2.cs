using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The Contracts, Staff, Upgrades and Dock schedule pages (the original ContractsPanel, StaffPanel, UpgradesPanel and
    /// SchedulePanel), drawn from Sim/UiModel with their orders.
    /// </summary>
    public sealed partial class Hud
    {
        bool allLimits;

        // -------------------------------------------------------------------------------------------------------------
        // Contracts

        void CapacityBox(VisualElement parent, CapacityView v, bool showAll)
        {
            var box = Ui.CardBox(v.tone);
            var head = Ui.Row();
            Ui.Kids(head, Ui.Grow(Ui.T("Rush-hour load", 13, Ui.Ink, true)), Ui.Chip(v.overall != null ? $"{v.label} · {Js.S(v.overall.Value)}%" : v.label, v.tone));
            box.Add(head);
            if (!string.IsNullOrEmpty(v.headline)) box.Add(Ui.T(v.headline, 12, Ui.Ink));
            var rows = showAll ? v.rows : Capacity.ShortRows(v.rows);
            foreach (var r in rows)
            {
                var line = Ui.Row();
                line.style.marginTop = 4;
                var label = Ui.T(r.label + (r.bottleneck ? " ●" : ""), 12, r.bottleneck ? Ui.Ink : Ui.Muted, r.bottleneck, false);
                label.style.width = 104;
                double? shown = r.hasAfter ? r.after : r.pct;
                string figure = r.pct == null && (!r.hasAfter || r.after == null) ? "—" : r.hasAfter && r.after != r.pct ? $"{(r.pct == null ? "—" : Js.S(r.pct.Value))} → {(r.after == null ? "—" : Js.S(r.after.Value))}%" : $"{Js.S(shown ?? 0)}%";
                var fig = Ui.T(figure, 12, Ui.ToneColor(r.tone), true, false);
                fig.style.width = 76;
                var note = Ui.T(r.note, 10, Ui.Faint, false, false);
                Ui.Kids(line, label, Ui.Bar(System.Math.Min(1, (shown ?? 0) / 100), r.tone), fig);
                box.Add(line);
                note.style.marginLeft = 104;
                box.Add(note);
            }
            if (v.rows.Count > rows.Count || showAll)
            {
                var more = Ui.Btn(showAll ? "Fewer limits" : $"All limits ({v.rows.Count})", () => { allLimits = !allLimits; panelDirty = true; });
                more.style.alignSelf = Align.FlexStart;
                more.style.marginTop = 4;
                box.Add(more);
            }
            if (!string.IsNullOrEmpty(v.why)) box.Add(Ui.T(v.why, 12, Ui.Muted));
            if (!string.IsNullOrEmpty(v.advice)) box.Add(Ui.T(v.advice, 12, Ui.ToneColor(Tone.info)));
            foreach (var q in v.doorQueues) box.Add(Ui.T(q.text, 11, Ui.ToneColor(q.tone)));
            if (v.actions.Count > 0)
            {
                var a = Actions(box);
                foreach (var act in v.actions)
                {
                    var x = act;
                    ActionButton(a, x.label, () =>
                    {
                        if (x.kind == CapacityActionKind.look && x.entity != null) Select(x.entity);
                        else OpenTab(x.kind == CapacityActionKind.staff ? HudTab.staff : HudTab.upgrades);
                    });
                }
            }
            foreach (var r in v.risks) box.Add(Ui.T("· " + r, 11, Ui.Faint));
            box.Add(Ui.T(v.basis, 10, Ui.Faint));
            parent.Add(box);
        }

        void ContractsPage(VisualElement c, GameState s)
        {
            var v = ContractViews.View(s);
            var cmd = runner.Commands;
            Ui.Add(c, $"{v.reach} · {v.payNote}", 12, Ui.Muted).style.marginTop = 8;
            CapacityBox(c, v.load, allLimits);

            var ob = Ui.Section(c, "Offers", v.nextOffer != "" ? $"next {v.nextOffer}" : null);
            if (v.offers.Count == 0) Ui.Add(ob, "No offers waiting.", 12, Ui.Muted);
            foreach (var o in v.offers)
            {
                var box = Ui.CardBox(o.renewal ? Tone.accent : Tone.info);
                var head = Ui.Row();
                Ui.Kids(head, Ui.Grow(Ui.T($"{o.client} · {o.category}", 13, Ui.Ink, true)), Ui.Chip(o.badge, o.renewal ? Tone.accent : Tone.info));
                box.Add(head);
                box.Add(Ui.T(string.Join(", ", o.products), 12, Ui.Muted));
                box.Add(Ui.T($"{o.flows} · {o.pallets} · {o.trucks}", 12, Ui.Ink));
                box.Add(Ui.T(o.windows, 11, Ui.Faint));
                box.Add(Ui.T($"{o.pay} · {o.daily} a day · {o.xp}", 12, Ui.Ink));
                box.Add(Ui.T($"{o.sla} · {o.term} · expires in {o.expiresIn}", 11, o.expiring ? Ui.ToneColor(Tone.warn) : Ui.Faint));
                if (!string.IsNullOrEmpty(o.missing)) box.Add(Ui.T(o.missing, 12, Ui.ToneColor(Tone.bad)));
                if (!string.IsNullOrEmpty(o.impact)) box.Add(Ui.T((o.renewal ? "Renewed, rush-hour estimate: " : "If accepted, rush-hour estimate: ") + o.impact, 12, Ui.ToneColor(o.impactTone)));
                var a = Actions(box);
                string id = o.id;
                ActionButton(a, o.renewal ? "Renew" : "Accept", () => Run(() => cmd.AcceptOffer(id)), true, string.IsNullOrEmpty(o.missing));
                ActionButton(a, "Decline", () => Run(() => cmd.DeclineOffer(id)));
                ob.Add(box);
            }

            var ab = Ui.Section(c, "Clients", $"{v.active.Count} · {v.dailyTotal} a day");
            foreach (var k in v.active)
            {
                var box = Ui.CardBox(k.tone);
                var head = Ui.Row();
                Ui.Kids(head, Ui.Grow(Ui.T($"{k.client}{(k.starter ? " (opening client)" : "")}", 13, Ui.Ink, true)), Ui.Chip(k.status, k.tone));
                box.Add(head);
                box.Add(Ui.T($"{k.category} · {string.Join(", ", k.products)}", 12, Ui.Muted));
                box.Add(Ui.T($"{k.flows} · {k.pay} · {k.daily} a day", 12, Ui.Ink));
                var sla = Ui.Row();
                sla.style.marginTop = 3;
                Ui.Kids(sla, Ui.T("On time", 11, Ui.Muted, false, false), Ui.Bar(k.recentTotal > 0 ? k.recentShare / 100 : 0, k.tone), Ui.T(k.recentTotal > 0 ? $"{k.recentOnTime}/{k.recentTotal} · {Js.S(k.recentShare)}% (needs {Js.S(k.slaTarget)}%)" : $"needs {Js.S(k.slaTarget)}%", 11, Ui.Muted, false, false));
                box.Add(sla);
                if (k.judgedFrom != null) box.Add(Ui.T($"Judged from {k.judgedFrom}.", 11, Ui.Faint));
                if (k.warned) box.Add(Ui.T(k.staysTerm ? "Unhappy: put it right, or they will not renew." : $"Unhappy: {k.graceLeft} more shipment{(k.graceLeft == 1 ? "" : "s")} to put it right, or they leave.", 12, Ui.ToneColor(Tone.bad)));
                box.Add(Ui.T($"{k.shipments} shipments · {k.revenue} earned · {k.penalties} penalties · ends in {k.endsIn}{(k.renewalOffered ? " · renewal offered" : "")}", 11, Ui.Faint));
                if (k.offPeak != null)
                {
                    box.Add(Ui.T(k.offPeak.text + (k.offPeak.change != "" ? $" ({k.offPeak.change})" : ""), 11, Ui.Muted));
                    box.tooltip = k.offPeak.hint;
                }
                var a = Actions(box);
                string id = k.id;
                if (k.offPeak != null)
                {
                    bool wants = k.offPeak.wants;
                    ActionButton(a, wants ? "Deliveries any time" : "Off-peak deliveries", () => Run(() => cmd.SetContractOffPeak(id, !wants)), false, true, k.offPeak.hint);
                }
                if (confirmCancel == id)
                {
                    ActionButton(a, $"Cancel for {k.cancelFee}?", () => { confirmCancel = null; Run(() => cmd.CancelContract(id)); }, false);
                    ActionButton(a, "Keep", () => { confirmCancel = null; panelDirty = true; });
                }
                else if (!k.starter || !k.staysTerm) ActionButton(a, "Cancel contract", () => { confirmCancel = id; panelDirty = true; }, false, true, $"Ends it now for a fee of {k.cancelFee}");
                ab.Add(box);
            }
            if (v.past.Count > 0)
            {
                var pb = Ui.Section(c, "Past clients");
                foreach (var p in v.past)
                {
                    var r = Ui.Row();
                    r.style.marginTop = 3;
                    Ui.Kids(r, Ui.Grow(Ui.T(p.client, 12, Ui.Ink)), Ui.Chip(p.outcome, p.tone));
                    pb.Add(r);
                }
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Staff

        static readonly Dictionary<FloorRole, string> ROLE_SHORT_FLOOR = new Dictionary<FloorRole, string>
        {
            [FloorRole.@operator] = "Operators", [FloorRole.checker] = "Checkers", [FloorRole.clerk] = "Clerks", [FloorRole.sorter] = "Sorters",
        };

        void StaffPage(VisualElement c, GameState s)
        {
            var v = StaffViews.View(s);
            var cmd = runner.Commands;
            var head = Ui.Row();
            head.style.marginTop = 8;
            Ui.Kids(head, Ui.Grow(Ui.T($"{v.shiftLabel} ({v.hours}) · {v.onSite} on site · {Format.FmtMoney(v.rateNow)} an hour", 13, Ui.Ink, true)), Ui.T($"{v.nextLabel} in {v.nextIn}", 11, Ui.Muted, false, false));
            c.Add(head);
            Ui.Add(c, $"Wages today {Format.FmtMoney(v.wagesToday)}", 11, Ui.Faint);
            foreach (var i in v.issues)
            {
                var box = Ui.CardBox(i.tone);
                box.Add(Ui.T(i.text, 12, Ui.Ink));
                c.Add(box);
            }

            var rb = Ui.Section(c, "Roster", v.autoCrew ? "every forklift crewed" : null);
            var auto = Actions(rb);
            ActionButton(auto, v.autoCrew ? "Auto crew: on" : "Auto crew: off", () => Run(() => cmd.SetAutoCrew(!v.autoCrew)), v.autoCrew, true, "An operator for every forklift on every shift, hired as needed");
            var header = Ui.Row();
            header.style.marginTop = 6;
            var hl = Ui.T("", 11, Ui.Muted, false, false);
            hl.style.width = 110;
            header.Add(hl);
            foreach (var role in v.floorRoles)
            {
                var t = Ui.T(ROLE_SHORT_FLOOR[role], 11, Ui.Muted, true, false);
                t.style.width = 78;
                t.style.unityTextAlign = TextAnchor.MiddleCenter;
                header.Add(t);
            }
            rb.Add(header);
            foreach (var row in v.roster)
            {
                var r = Ui.Row();
                r.style.marginTop = 4;
                var name = new VisualElement();
                name.style.width = 110;
                name.Add(Ui.T($"{row.label}{(row.current ? " ●" : "")}", 12, row.current ? Ui.Ink : Ui.Muted, row.current, false));
                name.Add(Ui.T($"{row.hours} · {Format.FmtMoney(row.wagePerHour)}/h", 10, Ui.Faint, false, false));
                r.Add(name);
                foreach (var role in v.floorRoles)
                {
                    var cell = Ui.Row(2);
                    cell.style.width = 78;
                    cell.style.justifyContent = Justify.Center;
                    int n = row.counts.TryGetValue(role, out var cnt) ? cnt : 0;
                    int max = v.max.TryGetValue(role, out var m) ? m : 9;
                    var shift = row.shift;
                    var rl = role;
                    bool locked = role == FloorRole.@operator && v.autoCrew;
                    Ui.Kids(cell, Ui.Btn("−", () => Run(() => cmd.SetStaffCount(shift, rl, n - 1)), false, !locked && n > 0, null, 11), Ui.T(n.ToString(), 13, Ui.Ink, true, false), Ui.Btn("+", () => Run(() => cmd.SetStaffCount(shift, rl, n + 1)), false, !locked && n < max, null, 11));
                    r.Add(cell);
                }
                rb.Add(r);
            }

            var tb = Ui.Section(c, "Training", v.trainingCentre > 0 ? $"training centre level {v.trainingCentre}" : null);
            foreach (var crew in v.training)
            {
                var r = Ui.Row();
                r.style.marginTop = 4;
                var shift = crew.shift;
                Ui.Kids(r, Ui.Grow(Ui.T($"{crew.label}: {crew.rows.Count} people · {crew.skilled} skilled · {crew.experts} expert", 12, Ui.Ink)),
                    crew.trainable > 0 ? Ui.Btn($"Train all ({Format.FmtMoney(crew.total)})", () => Run(() => cmd.TrainShift(shift)), false, v.cash >= crew.total) : null);
                tb.Add(r);
            }

            var off = v.office;
            var ofb = Ui.Section(c, "Site office", off.level > 0 ? $"{off.name} · {off.used}/{off.desks} desks" : off.name);
            if (off.level == 0) Ui.Add(ofb, off.next != null ? $"Rent a {off.next.name.ToLowerInvariant()} (Upgrades → Site, {Format.FmtMoney(off.next.cost)}) to hire office staff." : "No office here.", 12, Ui.Muted);
            else
                foreach (var row in off.rows)
                {
                    var box = Ui.CardBox(row.count > 0 ? Tone.good : (Tone?)null);
                    var r = Ui.Row();
                    var role = row.role;
                    int n = row.count;
                    Ui.Kids(r, Ui.Grow(Ui.T(n == 1 ? row.label : row.plural, 13, Ui.Ink, true)), Ui.Btn("−", () => Run(() => cmd.SetOfficeCount(role, n - 1)), false, n > 0, null, 11), Ui.T(n.ToString(), 13, Ui.Ink, true, false), Ui.Btn("+", () => Run(() => cmd.SetOfficeCount(role, n + 1)), false, n < row.max, null, 11));
                    box.Add(r);
                    box.Add(Ui.T(row.text, 11, Ui.Muted));
                    ofb.Add(box);
                }

            var wb = Ui.Section(c, "Welfare and safety");
            Ui.Pair(wb, "Welfare", $"{Js.S(v.welfare.score)}/100 · pace {(v.welfare.pacePct >= 0 ? "+" : "")}{Js.S(v.welfare.pacePct)}%");
            foreach (var r in v.welfare.reasons) Ui.Add(wb, $"· {r.label} ({(r.delta >= 0 ? "+" : "")}{Js.S(r.delta)})", 11, Ui.Faint);
            Ui.Pair(wb, "Safety", $"{Js.S(v.safety.score)}/100 · {v.safety.nearMissesToday} near misses today · {v.safety.accidents} accidents");
            foreach (var r in v.safety.reasons) Ui.Add(wb, $"· {r.label} ({(r.delta >= 0 ? "+" : "")}{Js.S(r.delta)})", 11, Ui.Faint);
            Ui.Pair(wb, "Car park", $"{v.carPark.used}/{v.carPark.bays} bays{(v.carPark.onRoad > 0 ? $" · {v.carPark.onRoad} on the road" : "")}");

            foreach (var g in v.groups)
            {
                if (g.rows.Count == 0) continue;
                var gb = Ui.Section(c, g.label, $"{g.rows.Count} on site");
                foreach (var p in g.rows)
                {
                    string id = p.id;
                    var r = Ui.Row(8);
                    Ui.Pad(r, 4, 6);
                    Ui.Round(r, 5);
                    var dot = new VisualElement();
                    dot.style.width = 8;
                    dot.style.height = 8;
                    Ui.Round(dot, 4);
                    dot.style.backgroundColor = Palette.Hex(p.vest);
                    var n = Ui.T($"{p.name}{(p.agency ? " (agency)" : "")}", 12, Ui.Ink, true, false);
                    n.style.width = 130;
                    var act = Ui.T(p.activity, 11, Ui.Muted, false, false);
                    act.style.overflow = Overflow.Hidden;
                    act.style.textOverflow = TextOverflow.Ellipsis;
                    act.tooltip = p.activity;
                    Ui.Kids(r, dot, n, Ui.Grow(act), Ui.Chip(p.status, p.tone));
                    gb.Add(Ui.Clickable(r, () => Select(new EntityRef(EntityKind.staff, id))));
                }
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Upgrades

        void UpgradesPage(VisualElement c, GameState s)
        {
            var cmd = runner.Commands;
            double cash = JsMath.Round(s.economy.cash);
            var money = Ui.CardBox();
            money.Add(Ui.T("Available cash", 11, Ui.Muted));
            money.Add(Ui.T(Format.FmtMoney(cash), 20, Ui.Ink, true));
            money.Add(Ui.T("Upgrades take effect immediately and are kept in your save.", 11, Ui.Faint));
            c.Add(money);
            SizeCard(c, s, cmd, cash);
            foreach (var (cat, title) in new[] { (UpgradeCategory.warehouse, "Warehouse"), (UpgradeCategory.site, "Site"), (UpgradeCategory.fleet, "Fleet"), (UpgradeCategory.staff, "Staff") })
            {
                var body = Ui.Section(c, title);
                foreach (var def in Upgrades.UPGRADES)
                    if (def.category == cat) UpgradeCard(body, s, cmd, def, cash);
            }
        }

        void UpgradeCard(VisualElement parent, GameState s, Sim.Commands.GameCommands cmd, UpgradeDef def, double cash)
        {
            int level = s.upgrades.Get(def.id);
            int limit = Sites.UpgradeLimit(def, s);
            bool needsSize = Sites.NeedsBiggerSize(def, s);
            var sizeNeeded = needsSize ? Sites.SizeForNextLevel(def, s) : null;
            bool builtIn = limit == 0 && !needsSize;
            bool maxed = level >= limit;
            bool locked = s.progress.level < def.requiresLevel;
            double cost = Upgrades.UpgradeCost(def, level);
            bool affordable = cash >= cost;
            var box = Ui.CardBox(maxed ? Tone.good : locked ? Tone.neutral : Tone.info);
            var head = Ui.Row();
            Ui.Kids(head, Ui.Grow(Ui.T(def.name, 13, maxed || locked ? Ui.Muted : Ui.Ink, true)), limit > 1 ? Ui.T($"level {level}/{limit}", 11, Ui.Faint, false, false) : null);
            box.Add(head);
            box.Add(Ui.T(def.description, 12, Ui.Muted));
            if (!(maxed || locked || needsSize || builtIn))
            {
                var impact = GoalViews.Impact(s, def.id);
                if (impact.load != "") box.Add(Ui.T(impact.load, 11, impact.loadTone == Tone.bad || impact.loadTone == Tone.warn ? Ui.ToneColor(impact.loadTone) : Ui.Ink));
                if (impact.fit != "") box.Add(Ui.T(impact.fit, 11, Ui.ToneColor(impact.fitTone == Tone.neutral ? Tone.info : impact.fitTone)));
            }
            var bottom = Ui.Row();
            bottom.style.marginTop = 5;
            string note = needsSize
                ? (sizeNeeded != null ? $"{(def.levelNames != null && level < def.levelNames.Length ? def.levelNames[level] : "The next stage")} needs a {sizeNeeded.name.ToLowerInvariant()}: grow the building first" : level > 0 ? "Full for now: grow the warehouse for more room" : "No room yet: grow the warehouse first")
                : builtIn ? "Built into this site"
                : maxed ? (limit > 1 ? "Fully upgraded" : "Installed")
                : locked ? Blockers.LevelBlocker(s.progress.level, def.requiresLevel)
                : Sites.UpgradeEffectText(def, level + 1, s);
            var nl = Ui.T(note, 11, needsSize || locked ? Ui.ToneColor(Tone.warn) : maxed || builtIn ? Ui.ToneColor(Tone.good) : Ui.ToneColor(Tone.info));
            Ui.Kids(bottom, Ui.Grow(nl));
            if (!maxed && !locked && !needsSize)
            {
                var id = def.id;
                string name = def.name;
                Ui.Kids(bottom, Ui.T(Format.FmtMoney(cost), 12, affordable ? Ui.Ink : Ui.ToneColor(Tone.bad), true, false), Ui.Btn("Buy", () => Run(() => cmd.PurchaseUpgrade(id), $"{name} purchased"), affordable, affordable, Blockers.CashBlocker(cash, cost, name) ?? $"Buy for {Format.FmtMoney(cost)}"));
            }
            box.Add(bottom);
            parent.Add(box);
        }

        void SizeCard(VisualElement c, GameState s, Sim.Commands.GameCommands cmd, double cash)
        {
            var body = Ui.Section(c, "Warehouse size");
            var next = Warehouse.NextSize(s);
            var fx = Sites.EffectiveFixtures(s);
            int size = Warehouse.SiteSize(s);
            var current = Warehouse.SIZES[size - 1];
            var box = Ui.CardBox(Tone.info);
            box.Add(Ui.T(s.building == null ? "Distribution centre (original building)" : current.name, 13, Ui.Ink, true));
            box.Add(Ui.T($"{fx.docks} {(fx.inDocks > 0 ? "loading docks" : "docks")}{(fx.inDocks > 0 ? $" · {fx.inDocks} inbound door{(fx.inDocks == 1 ? "" : "s")}" : "")} · {fx.rackFaces} rack lines · takes {Warehouse.SizeNames(current.trucks)}", 12, Ui.Muted));
            var steps = Ui.Row(4);
            steps.style.marginTop = 4;
            foreach (var z in Warehouse.SIZES) Ui.Kids(steps, Ui.Chip(z.name, z.size < size ? Tone.good : z.size == size ? Tone.info : Tone.neutral));
            box.Add(steps);
            if (next != null)
            {
                string blocker = Warehouse.GrowBlocker(s, s.progress.level, s.reputation);
                box.Add(Ui.T($"Grow into a {next.name.ToLowerInvariant()}", 13, Ui.Ink, true));
                box.Add(Ui.T(next.blurb, 12, Ui.Muted));
                double rep = System.Math.Floor(s.reputation);
                box.Add(Ui.T($"{(s.progress.level >= next.requiresLevel ? "✓" : "✗")} Network level {next.requiresLevel}   {(rep >= next.requiresReputation ? "✓" : "✗")} {Js.S(next.requiresReputation)} reputation (you have {Js.S(rep)})", 12, Ui.Ink));
                bool hub = fx.inDocks > 0;
                string adds = $"+{(hub ? next.hub.addsDocks : next.adds.docks)} dock, {(hub ? $"+{next.hub.addsInDocks} inbound door, " : "")}+{next.adds.rackFaces} rack line{(next.adds.rackFaces == 1 ? "" : "s")}, {Warehouse.SizeNames(new[] { next.trucks[next.trucks.Length - 1] })} too";
                var bottom = Ui.Row();
                bottom.style.marginTop = 5;
                bool ready = blocker == null;
                bool affordable = cash >= next.cost;
                string nextName = next.name;
                Ui.Kids(bottom, Ui.Grow(Ui.T(adds, 11, Ui.ToneColor(Tone.info))), Ui.T(Format.FmtMoney(next.cost), 12, affordable ? Ui.Ink : Ui.ToneColor(Tone.bad), true, false),
                    Ui.Btn("Grow", () => Run(() => cmd.ExpandWarehouse(), $"Now a {nextName.ToLowerInvariant()}"), ready && affordable, ready && affordable, blocker ?? Blockers.CashBlocker(cash, next.cost, $"Growing into a {nextName.ToLowerInvariant()}") ?? $"Grow for {Format.FmtMoney(next.cost)}"));
                box.Add(bottom);
            }
            else box.Add(Ui.T(s.building == null ? "Built before warehouse sizes: it takes every truck." : "The largest size: artics, large and major contracts.", 11, Ui.ToneColor(Tone.good)));
            body.Add(box);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dock schedule

        void SchedulePage(VisualElement c, GameState s)
        {
            var v = Schedule.View(s);
            var cmd = runner.Commands;
            Ui.Add(c, $"{v.freeLeft} of {v.allowance} free changes left today · then {Format.FmtMoney(v.fee)} each{(v.feesToday > 0 ? $" · {Format.FmtMoney(v.feesToday)} paid today" : "")}", 12, Ui.Muted).style.marginTop = 8;
            Ui.Add(c, $"Doors: {v.doors.inbound} take deliveries, {v.doors.outbound} take orders{(v.doors.conveyor > 0 ? $", {v.doors.conveyor} with a conveyor" : "")}", 11, Ui.Faint);
            var yard = Ui.CardBox(v.yardTone);
            yard.Add(Ui.T($"Next hour: {v.yard}", 13, Ui.Ink, true));
            c.Add(yard);
            foreach (var spread in new[] { v.spread, v.spreadPaid })
            {
                if (spread == null) continue;
                var box = Ui.CardBox(Tone.info);
                box.Add(Ui.T($"Spread arrivals: saves {spread.saves}", 13, Ui.Ink, true));
                box.Add(Ui.T($"Now {spread.before}; after, {spread.after}.", 12, Ui.Muted));
                foreach (var m in spread.moves) box.Add(Ui.T($"· {m.label}: {m.from} → {m.to} (due {m.due}{(m.tight ? $", only {Js.S(m.spare)} min to spare" : "")})", 11, m.tight ? Ui.ToneColor(Tone.warn) : Ui.Ink));
                var a = Actions(box);
                bool paid = spread.charged > 0;
                var plan = DoorTimeline.PlanSpread(s, paid);
                ActionButton(a, paid ? $"Apply ({spread.free} free, {spread.charged} for {Format.FmtMoney(spread.fees)})" : $"Apply ({spread.free} free)", () => Run(() => cmd.ApplyArrivalPlan(plan.moves, paid)), true);
                c.Add(box);
            }
            foreach (var slot in v.slots)
            {
                var body = Ui.Section(c, slot.now ? $"{slot.at} (now)" : slot.at, $"{slot.inbound} in · {slot.outbound} out booked");
                if (slot.trucks.Count == 0) Ui.Add(body, "Room for more.", 11, Ui.Faint);
                foreach (var t in slot.trucks)
                {
                    var box = Ui.CardBox(t.waitTone);
                    var head = Ui.Row();
                    string id = t.id;
                    Ui.Kids(head, Ui.Grow(Ui.T($"{t.id} {(t.direction == TruckDirection.inbound ? "↓" : "↑")} · {t.who} · {Js.S(t.pallets)} pallets", 12, Ui.Ink, true)), Ui.Chip(t.wait, t.waitTone));
                    head.tooltip = t.waitLong;
                    box.Add(head);
                    box.Add(Ui.T($"Arrives {t.eta}{(t.moved != "" ? $" (first {t.firstEta}, {t.moved})" : "")} · done by {t.due}", 11, Ui.Muted));
                    if (t.note != "") box.Add(Ui.T(t.note, 11, Ui.ToneColor(Tone.warn)));
                    if (t.@fixed != "") box.Add(Ui.T(t.@fixed, 11, Ui.Faint));
                    if (t.moves.Count > 0 || t.canUndo)
                    {
                        var a = Actions(box);
                        foreach (var m in t.moves)
                        {
                            double minutes = m.minutes;
                            ActionButton(a, $"{m.label} min", () => Run(() => cmd.RebookArrival(id, minutes)), false, m.ok, m.tip);
                        }
                        if (t.canUndo) ActionButton(a, "Undo", () => Run(() => cmd.UndoRebooking(id)), false, true, "Back to its first booking");
                    }
                    Ui.Clickable(head, () => Select(new EntityRef(EntityKind.truck, id)));
                    body.Add(box);
                }
            }
            var bb = Ui.Section(c, "The rest of the day", "trucks an hour · estimate");
            foreach (var b in v.bands)
            {
                var r = Ui.Row();
                r.style.marginTop = 3;
                var risk = b.risk == QueueRisk.high ? Tone.bad : b.risk == QueueRisk.medium ? Tone.warn : Tone.good;
                Ui.Kids(r, Ui.T($"{b.hour}{(b.rush ? " rush" : "")}", 11, b.rush ? Ui.Ink : Ui.Muted, b.rush, false), Ui.Grow(Ui.T($"{Js.S(b.inbound)} in · {Js.S(b.outbound)} out", 11, Ui.Muted, false, false)), Ui.Chip(b.wait, risk));
                bb.Add(r);
            }
            foreach (var r in v.risks) Ui.Add(c, "· " + r, 10, Ui.Faint);
        }
    }
}
