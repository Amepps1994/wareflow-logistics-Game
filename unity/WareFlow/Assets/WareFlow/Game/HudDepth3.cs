using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>The floor orders gameplay depth round 3 adds to FloorOrders' lists (the forklift panel and its right-click menu).</summary>
    public static class DepthOrders
    {
        /// <summary>A hired forklift's one order: hand it back to the hire company (once it stands free).</summary>
        public static FloorOrders.Order HandBack(GameState s, Forklift f, Sim.Commands.GameCommands cmd)
        {
            string id = f.id;
            string block = Sim.Systems.HireSystem.ReturnBlock(s, f);
            return new FloorOrders.Order
            {
                id = "hire-return",
                label = "Hand back to the hire company",
                hint = block ?? $"On hire at {Format.FmtMoney(Sim.Config.Hire.HIRE.perDay)} a day, paid to {Sim.Systems.MoraleSystem.When(s, f.hirePaidTo ?? s.time)}",
                disabled = block != null,
                run = () => cmd.ReturnForklift(id),
            };
        }
    }

    /// <summary>
    /// The HUD for gameplay depth, round 3 (PolicySystem and its views): Staff tab → Pay and bonus. Each section is drawn
    /// from a Sim/UiModel view and called from its page with one line, so the pages themselves barely change.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>
        /// The batch pictures' steps for this round (HudShotHooks "depth:…"): "pay:below|market|above", "bonus:day|evening|night",
        /// "course:first" (the first operator selected, booked on a course), "select:first-operator", "hire" (a forklift taken on
        /// hire), "ask" (the first client asking for a third more, as VolumeSystem asks), "key:first", "tariff:timeOfUse",
        /// "charge:nightTopUp|avoidPeak", "cash:N". What came of each to the log.
        /// </summary>
        void ShotDepth3(string arg)
        {
            var cmd = runner.Commands;
            var s = runner.Net.Active.state;
            var p = arg.Split(':');
            string what = p[0], val = p.Length > 1 ? p[1] : "";
            Sim.Commands.CommandResult r = null;
            StaffMember FirstOperator() => s.staff.Values.FirstOrDefault(m => m.role == StaffRole.@operator && !m.dismissed && m.status != StaffStatus.offsite) ?? s.staff.Values.FirstOrDefault(m => m.role == StaffRole.@operator);
            switch (what)
            {
                case "pay":
                    r = System.Enum.TryParse<PayLevel>(val, out var level) ? cmd.SetPay(level) : null;
                    break;
                case "bonus":
                    r = System.Enum.TryParse<ShiftId>(val, out var shift) ? cmd.SetBonus(shift, true) : null;
                    break;
                case "select":
                {
                    var m = FirstOperator();
                    if (m != null) Select(new EntityRef(EntityKind.staff, m.id));
                    Debug.Log($"WareFlow HUD shot: depth:{arg} -> {m?.id ?? "nobody"}");
                    return;
                }
                case "course":
                {
                    var m = FirstOperator();
                    var c = m != null ? Sim.Systems.CourseSystem.CoursesFor(m).FirstOrDefault() : null;
                    r = c != null ? cmd.SendOnCourse(m.id, c.teaches) : null;
                    if (m != null) Select(new EntityRef(EntityKind.staff, m.id));
                    break;
                }
                case "hire":
                    r = cmd.HireForklift();
                    break;
                case "ask":
                {
                    var c = s.contracts.active.Values.FirstOrDefault(x => x.status == ContractStatus.active && x.ask == null);
                    if (c != null)
                    {
                        c.ask = new VolumeAsk { share = 0.3, at = s.time, until = s.time + Sim.Config.Volume.VOLUME.answerHours * 60 * Sim.Config.Balance.SIM_SECONDS_PER_GAME_MINUTE };
                        r = Sim.Commands.CommandResult.Ok($"{c.client} asks for 30% more");
                    }
                    break;
                }
                case "key":
                {
                    var c = s.contracts.active.Values.FirstOrDefault(x => x.status == ContractStatus.active);
                    r = c != null ? cmd.SetKeyAccount(c.id, true) : null;
                    break;
                }
                case "tariff":
                    r = System.Enum.TryParse<EnergyTariff>(val, out var tariff) ? cmd.SetTariff(tariff) : null;
                    break;
                case "charge":
                    r = System.Enum.TryParse<ChargeRule>(val, out var rule) ? cmd.SetChargeRule(rule) : null;
                    break;
                case "cash":
                    if (double.TryParse(val, out var cash)) s.economy.cash = cash;
                    r = Sim.Commands.CommandResult.Ok($"cash {cash}");
                    break;
                case "slow":
                {
                    // the running clients' product with the most pallets free in the racks made slow: in two days, no picks
                    var L = Sim.Layout.Site.GetLayout(s);
                    var skus = new System.Collections.Generic.HashSet<string>();
                    foreach (var c in s.contracts.active.Values) foreach (var k in c.skus) skus.Add(k);
                    bool Free(Pallet q) => skus.Contains(q.sku) && string.IsNullOrEmpty(q.shipmentId) && string.IsNullOrEmpty(q.taskId) && q.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack;
                    var best = s.pallets.Values.Where(Free).GroupBy(q => q.sku).OrderByDescending(g => g.Count()).FirstOrDefault();
                    if (best != null)
                    {
                        foreach (var q in best) q.receivedAt = s.time - 2 * Sim.Config.Balance.DAY_SIM_SECONDS;
                        s.slotting.demand[best.Key] = 0;
                        r = Sim.Commands.CommandResult.Ok($"{best.Key}: {best.Count()} pallets made slow");
                    }
                    break;
                }
            }
            panelDirty = true;
            Debug.Log($"WareFlow HUD shot: depth:{arg} -> {(r == null ? "nothing to do" : (r.ok ? "ok" : "refused"))}: {r?.message}");
        }

        /// <summary>Staff tab → Pay and bonus: the site's pay against the market, and the pallet bonus shift by shift.</summary>
        void PaySection(VisualElement c, GameState s)
        {
            var cmd = runner.Commands;
            var v = PolicyViews.PayAndBonus(s);
            var body = Ui.Section(c, "Pay and bonus", v.bonusToday > 0 ? $"bonus today {Format.FmtMoney(v.bonusToday)}" : null);
            var current = v.options.First(o => o.current);
            var seg = Ui.Segmented(current.id, v.options.Select(o => (o.id, o.label)).ToArray(), level => Ping(cmd.SetPay(level)));
            seg.style.alignSelf = Align.Stretch;
            body.Add(seg);
            // a day's rostered wages at each level, the one in force bold (what it does is the hint under them)
            var days = Ui.Row(12);
            days.style.marginTop = 6;
            foreach (var o in v.options)
            {
                var l = StylePa.Text($"{o.label}: {Format.FmtMoney(o.perDay)}/day", Theme.FsCaption, o.current ? Theme.Ink900 : Theme.Ink500, o.current ? 700 : 500, false);
                Ui.Kids(days, l);
            }
            body.Add(days);
            Hint(body, $"{v.summary} A cut takes effect at once and your Experts take it badly: each is strained a step for every level it falls.");

            // the pallet bonus: a switch per shift, the shift on duty tinted
            var head = StylePa.Text("Pallet bonus", Theme.FsMeta, Theme.Ink900, 700);
            head.style.marginTop = 12;
            body.Add(head);
            foreach (var b in v.bonus)
            {
                var row = Ui.Row(8);
                row.style.marginTop = 4;
                row.style.minHeight = 28;
                Ui.Pad(row, 2, 6);
                if (b.current)
                {
                    row.style.backgroundColor = Theme.Blue50;
                    Ui.Round(row, 7);
                }
                var label = StylePa.Text($"{b.label} shift{(b.current ? " · on duty" : "")}", Theme.FsMeta, Theme.Ink800, 600, false);
                var state = StylePa.Text(b.on ? "Bonus" : "Wages only", Theme.FsCaption, b.on ? Theme.Green700 : Theme.Ink500, 600, false);
                var shift = b.shift;
                bool on = b.on;
                var toggle = StylePa.Switch(on, () => Quiet(() => cmd.SetBonus(shift, !on)), $"Pallet bonus on the {b.label.ToLowerInvariant()} shift");
                Ui.Kids(row, Ui.Grow(label), state, toggle);
                body.Add(row);
            }
            Hint(body, v.bonusText);
        }

        /// <summary>Upgrades → Fleet: hire a forklift by the day, and the ones on hire with how long and paid to when.</summary>
        void HireCard(VisualElement parent, GameState s, double cash)
        {
            var cmd = runner.Commands;
            var v = PolicyViews.Hire(s);
            var box = Ui.CardBox();
            var head = Ui.Row(8);
            var title = StylePa.Text("Hire a forklift", Theme.FsMeta, Theme.Ink900, 700, false);
            bool affordable = cash - Sim.Config.Balance.CREDIT_LIMIT >= v.perDay;
            bool can = v.block == null && affordable;
            var b = StylePa.Btn($"Hire · {Format.FmtMoney(v.perDay)}/day", () => Order(() => cmd.HireForklift()), can ? StylePa.Kind.Secondary : StylePa.Kind.Ghost, can, v.block ?? (affordable ? null : "Past the credit line"));
            Ui.Kids(head, Ui.Grow(title), b);
            box.Add(head);
            var t = StylePa.Text(v.text, Theme.FsCaption, Theme.Ink500);
            t.style.marginTop = 4;
            box.Add(t);
            foreach (var r in v.hired)
            {
                var row = Ui.Row(8);
                row.style.marginTop = 6;
                string id = r.id;
                var name = StylePa.Text($"{r.id} · {r.text}", Theme.FsCaption, Theme.Ink800, 600);
                var back = StylePa.Btn("Hand back", () => Order(() => cmd.ReturnForklift(id)), r.block == null ? StylePa.Kind.Secondary : StylePa.Kind.Ghost, r.block == null, r.block);
                Ui.Kids(row, Ui.Grow(name), back);
                box.Add(row);
            }
            parent.Add(box);
        }

        /// <summary>Upgrades → Warehouse: the energy contract and the charging rule, with what the chargers' power cost today.</summary>
        void EnergyCard(VisualElement parent, GameState s)
        {
            var cmd = runner.Commands;
            var v = PolicyViews.Energy(s);
            var box = Ui.CardBox();
            var head = Ui.Row(8);
            Ui.Kids(head, Ui.Grow(StylePa.Text("Energy and charging", Theme.FsMeta, Theme.Ink900, 700, false)), StylePa.Text(v.now, Theme.FsCaption, Theme.Ink500, 600, false));
            box.Add(head);
            var tariff = Ui.Segmented(v.tariff, new[] { (EnergyTariff.flat, "Flat rate"), (EnergyTariff.timeOfUse, "Time-of-use") }, t => Ping(cmd.SetTariff(t)));
            tariff.style.marginTop = 6;
            if (v.tariffBlock != null) tariff.tooltip = v.tariffBlock;
            box.Add(tariff);
            var tt = StylePa.Text(v.tariffText, Theme.FsCaption, Theme.Ink500);
            tt.style.marginTop = 4;
            box.Add(tt);
            var rule = Ui.Segmented(v.rule, new[] { (ChargeRule.asNeeded, "As needed"), (ChargeRule.nightTopUp, "Night top-up"), (ChargeRule.avoidPeak, "Avoid the peak") }, r => Ping(cmd.SetChargeRule(r)));
            rule.style.marginTop = 8;
            box.Add(rule);
            var rt = StylePa.Text(v.ruleText, Theme.FsCaption, Theme.Ink500);
            rt.style.marginTop = 4;
            box.Add(rt);
            string today = v.tariff == EnergyTariff.flat
                ? $"Charging today: {Format.FmtMoney(v.flatToday)} at the flat rate."
                : v.deltaToday == 0 ? $"Charging today: {Format.FmtMoney(v.flatToday)}, the same as on the flat rate so far." : $"Charging today: {Format.FmtMoney(v.flatToday + v.deltaToday)}, {(v.deltaToday < 0 ? $"{Format.FmtMoney(-v.deltaToday)} less" : $"{Format.FmtMoney(v.deltaToday)} more")} than on the flat rate.";
            var td = StylePa.Text(today, Theme.FsCaption, v.deltaToday > 0 ? Theme.Amber700 : Theme.Ink800, 600);
            td.style.marginTop = 6;
            box.Add(td);
            parent.Add(box);
        }

        /// <summary>Stock tab → Slow stock: a running client's products sitting unordered in the racks, and asking for them back.</summary>
        void SlowStockSection(VisualElement c, GameState s)
        {
            var rows = PolicyViews.Slow(s);
            if (rows.Count == 0) return;
            var cmd = runner.Commands;
            var body = Ui.Section(c, "Slow stock", $"{rows.Count} product{(rows.Count == 1 ? "" : "s")}");
            foreach (var r in rows)
            {
                var row = Ui.Row(9);
                StylePa.ListRow(row, body, 40);
                row.tooltip = r.hint;
                var name = new VisualElement();
                name.Add(StylePa.Text(r.name, Theme.FsMeta, Theme.Ink800, 600));
                name.Add(StylePa.Text(r.text, Theme.FsCaption, Theme.Ink500, 500));
                string sku = r.sku;
                VisualElement end = r.action != null
                    ? StylePa.Btn(r.action, () => Order(() => cmd.ReturnSlowStock(sku)), StylePa.Kind.Secondary, true, r.hint)
                    : (VisualElement)Ui.Chip("Truck booked", Tone.info);
                Ui.Kids(row, Ui.Grow(name), end);
                body.Add(row);
            }
            Hint(body, "Products a running client keeps here that have sat in the racks a day or more with next to no orders. Asking the client to take them back frees rack positions and earns the handling fee; the risk is the client ordering them again before its next delivery.");
        }

        /// <summary>A client card's key account switch: on, or how many of the site's key accounts are named.</summary>
        void KeyAccountLine(VisualElement box, string contractId)
        {
            var v = PolicyViews.KeyAccount(runner.Net.Active.state, contractId);
            if (v == null) return;
            var cmd = runner.Commands;
            var row = Ui.Row(8);
            row.style.marginTop = 8;
            row.tooltip = v.hint;
            var text = StylePa.Text(v.text, Theme.FsCaption, v.on ? Theme.Blue700 : Theme.Ink500, v.on ? 700 : 500, false);
            bool on = v.on;
            var toggle = StylePa.Switch(on, () => Ping(cmd.SetKeyAccount(contractId, !on)), v.can ? "Key account" : "Every key account is named: drop one first");
            toggle.SetEnabled(v.can);
            Ui.Kids(row, Ui.Grow(text), toggle);
            box.Add(row);
        }

        /// <summary>A client's open ask for more on its card (Contracts tab): what it brings, the busiest hour with it, and the three answers.</summary>
        void VolumeAskBox(VisualElement box, string contractId)
        {
            var s = runner.Net.Active.state;
            var v = PolicyViews.Ask(s, contractId);
            if (v == null) return;
            var cmd = runner.Commands;
            var note = NoteBox(box, Tone.info, v.text);
            var load = StylePa.Text(v.load, Theme.FsCaption, StylePa.TextInk(v.tone), 600);
            load.style.marginTop = 4;
            note.Add(load);
            var row = Ui.Row(6);
            row.style.marginTop = 8;
            row.style.flexWrap = Wrap.Wrap;
            var yes = StylePa.Btn("Take it on", () => Ping(cmd.AnswerVolumeAsk(contractId, "yes")), StylePa.Kind.Primary);
            var better = StylePa.Btn(v.betterLabel, () => Ping(cmd.AnswerVolumeAsk(contractId, "better")), StylePa.Kind.Secondary, true, v.betterHint);
            var no = StylePa.Btn("Not this term", () => Ping(cmd.AnswerVolumeAsk(contractId, "no")), StylePa.Kind.Ghost);
            Ui.Kids(row, yes, better, no);
            note.Add(row);
            var time = StylePa.Text($"{v.time}. {v.betterHint}", Theme.FsCaption, Theme.Ink500);
            time.style.marginTop = 6;
            note.Add(time);
        }

        /// <summary>A hired forklift's panel: its hire (since when, paid to when) in place of the service section. False for one the site owns.</summary>
        bool HiredSection(VisualElement c, GameState s, Forklift f)
        {
            if (!Sim.Systems.HireSystem.Hired(f)) return false;
            var sec = Ui.Section(c, "On hire");
            var row = PolicyViews.Hire(s).hired.FirstOrDefault(r => r.id == f.id);
            FloorUi.Note(sec, $"<b>{f.id}</b> is {row?.text ?? "on hire"}, at {Format.FmtMoney(Sim.Config.Hire.HIRE.perDay)} a day billed a day ahead.", Tone.info);
            FloorUi.Hint(sec, "The hire company services its own forklifts, so no worn part fails on it and it needs no service from you. Hand it back from Orders once it stands free: the day it is paid to is not refunded.");
            return true;
        }

        /// <summary>The person panel's Courses section: the course they took, or the ones open to them with their prices.</summary>
        void CourseSection(VisualElement c, GameState s, Sim.Commands.GameCommands cmd, string staffId)
        {
            var v = PolicyViews.Courses(s, staffId);
            if (v == null) return;
            var sec = Ui.Section(c, "Courses", v.taken != null ? "one taken" : null);
            if (v.taken != null) FloorUi.Note(sec, v.taken, Tone.good);
            if (v.away != null) FloorUi.Note(sec, v.away, Tone.info);
            double cash = JsMath.Round(s.economy.cash);
            foreach (var o in v.options)
            {
                bool affordable = cash >= o.cost;
                bool can = o.block == null && affordable;
                var teaches = o.teaches;
                string tip = o.block ?? (affordable ? $"{o.label}: {o.text}" : $"Need {Format.FmtMoney(o.cost - cash)} more");
                var b = StyleRp.Act($"{o.label} · {Format.FmtMoney(o.cost)}", null, can ? StyleRp.Variant.primary : StyleRp.Variant.secondary, can, tip);
                b.style.marginTop = 6;
                Pad(b, 4, 9);
                b.clickable.clickedWithEventInfo += evt =>
                {
                    if (evt is IPointerEvent pe && pe.clickCount > 1) return;
                    if (!FloorOnce($"course:{staffId}")) return;
                    Run(() => Warned(cmd.SendOnCourse(staffId, teaches)));
                };
                sec.Add(b);
                FloorUi.Hint(sec, o.text, 3);
            }
            if (v.options.Count > 0) FloorUi.Hint(sec, v.note, 6);
        }
    }
}
