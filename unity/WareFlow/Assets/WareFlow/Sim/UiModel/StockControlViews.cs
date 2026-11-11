using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.StockControl;

namespace WareFlow.Sim.UiModel
{
    public sealed partial class DayReport
    {
        /// <summary>
        /// The day's stock control and racking across the company (Config/StockControl): goods in and how many were counted at
        /// the door, cycle counts and what they put right, pallets shipped short, knocks to the racking. Null for a day before them.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string stock;
    }

    /// <summary>One damaged bay of racking on the Stock tab.</summary>
    public sealed class RackRow
    {
        public string id;
        public string label;
        /// <summary>"Amber", "Red", "Collapsed", or "Not found yet" (only in the debug view: the game's own list shows found damage).</summary>
        public string grade;
        public string text;
        public Tone tone;
        /// <summary>A position of the bay, for the row to point at in the world.</summary>
        public string slotId;
    }

    /// <summary>The Stock tab's Stock control section (StockControlViews.Of).</summary>
    public sealed class StockControlView
    {
        /// <summary>"98.7%" (null with no goods in the racks), what it means, and its tone against WERC's benchmarks.</summary>
        public string accuracy;
        public string accuracyText;
        public Tone accuracyTone;
        /// <summary>Cycle counts run here, and what they did today.</summary>
        public bool countsOn;
        public bool countsHere;
        public int countsToday;
        public string countsText;
        /// <summary>Goods in today: received, unchecked at the door, noted on delivery notes; and pallets shipped short.</summary>
        public string goodsIn;
        public Tone goodsInTone;
        public string shortShipped;
        /// <summary>The site has racking (a parcel hub's holding rows stand on the floor), its damaged bays found and not yet repaired, and a line about it.</summary>
        public bool racked;
        public List<RackRow> racking = new List<RackRow>();
        public string rackingText;
        /// <summary>The real books: this month's stock losses here against the clients' allowances; null on a classic career.</summary>
        public string allowance;
        public Tone allowanceTone;
        public string hint;
    }

    /// <summary>
    /// Stock control and the racking on screen (round 5, Config/StockControl): the Stock tab's section, the day report's
    /// line and the pallet panel's notes. Pure: building them changes nothing in the game.
    /// </summary>
    public static class StockControlViews
    {
        const double HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

        static string Pct(double share) => $"{Format.ToFixed(share * 100, 1)}%";

        /// <summary>"06:30" for an hour of the clock.</summary>
        static string ClockOfHour(double h) => $"{(int)Math.Floor(h):00}:{(int)JsMath.Round((h - Math.Floor(h)) * 60):00}";

        public static StockControlView Of(GameState s)
        {
            var L = Layout.Site.GetLayout(s);
            var st = s.stock;
            var t = st?.today ?? new StockDay();
            var v = new StockControlView { countsOn = StockSystem.CountsOn(s), countsHere = true, countsToday = t.counts };
            var (share, pallets, wrong) = StockSystem.Accuracy(s, L);
            if (share != null)
            {
                v.accuracy = Pct(share.Value);
                v.accuracyTone = share.Value >= ACCURACY.bestInClass ? Tone.good : share.Value >= ACCURACY.median ? Tone.info : Tone.warn;
                string where = L.hub ? "in the holding rows" : "in the racks";
                v.accuracyText = wrong == 0
                    ? $"Every one of the {Format.Plural(pallets, "pallet")} of goods {where} matches its records. Best in class is {Pct(ACCURACY.bestInClass)} or better."
                    : $"{Js.S(pallets - wrong)} of {Format.Plural(pallets, "pallet")} of goods {where} match their records. Best in class is {Pct(ACCURACY.bestInClass)} or better, the median {Pct(ACCURACY.median)}. A pallet whose records are wrong goes out short, and its customer claims for it.";
            }
            else v.accuracyText = L.hub ? "No goods in the holding rows yet." : "No goods in the racks yet.";
            v.countsText = !v.countsOn
                    ? "Cycle counts are off: the records are put right only when a pallet is recounted, or when its customer finds it short."
                    : t.counts == 0
                        ? $"The system books a count when the floor is quiet: a forklift scans the pallet of goods longest uncounted (the fast movers every {Js.S(COUNT.dueHours[0])} hours, the slowest every {Js.S(COUNT.dueHours[2])}), {Js.S(COUNT.perHour)} an hour at most. None yet today."
                        : $"{Format.Plural(t.counts, "count")} today{(t.found > 0 ? $", {Js.S(t.found)} put right ({UnitsWord(t.units)})" : ", every one matching its records")}. The system counts when the floor is quiet, {Js.S(COUNT.perHour)} an hour at most.";
            if (t.received > 0)
            {
                v.goodsIn = $"{Format.Plural(t.received, "pallet")} of goods in today: {(t.@unchecked == 0 ? "every one counted" : $"{Js.S(t.@unchecked)} signed for unchecked, with no dock checker at the door")}{(t.noted > 0 ? $"; {Format.Plural(t.noted, "pallet")} short or over noted on the delivery note" : "")}.";
                v.goodsInTone = t.@unchecked * 4 > t.received ? Tone.warn : Tone.neutral;
            }
            else v.goodsIn = Sorts(L) ? "No goods in yet today. Each pallet is counted against its advice note at the sort scan." : "No goods in yet today. A dock checker at the door counts each pallet against its advice note; without one it is signed for unchecked.";
            if (t.returns > 0) v.goodsIn += $" {Format.Plural(t.returns, "pallet")} of customer returns graded at the sort: {Js.S(t.scrapped)} unit{(t.scrapped == 1 ? "" : "s")} unsellable, to the client's disposal.";
            if (t.shortShipped > 0) v.shortShipped = $"{Format.Plural(t.shortShipped, "pallet")} went out short of {(t.shortShipped == 1 ? "its" : "their")} records today: the customers claimed for the missing units.";
            v.racked = L.rackSlotIds.Any(id => Systems.Racking.Racked(L, L.slots[id]));
            v.racking = Racking(s);
            v.rackingText = L.hub
                ? "The holding rows stand on the floor: no racking to knock."
                : $"Knocks today: {Js.S(t.strikes)}. The racks are walked each morning at {ClockOfHour(RACKING.walkHour)}; a red bay is unloaded and kept out of use, an amber one is not refilled, until the racking contractor repairs it.";
            if (Business.On(s))
            {
                var (lost, allowed) = BusinessSystem.ShrinkageMonth(s);
                v.allowance = $"Stock lost this month: {Format.FmtMoney(Math.Max(0, lost))} of {Format.FmtMoney(allowed)} allowed ({Format.FmtPct(ALLOWANCE.share * 100)} of the goods received). Past the allowance, the clients charge it off their invoices at the month's end.";
                v.allowanceTone = lost > allowed ? Tone.bad : lost > allowed * 0.75 ? Tone.warn : Tone.neutral;
            }
            v.hint = Sorts(L)
                ? "A pallet's records come from its advice note until someone counts it: here the sorter does at the scan. Counts in the holding rows catch what goes missing after that (the inventory mismatch cards left as they were), before an order goes out short."
                : "A pallet's records come from its advice note until someone counts it. A dock checker counts at the door; the cycle counts catch what slips through, before an order goes out short.";
            return v;
        }

        /// <summary>The site counts its goods in at the sort scan (it has a sorting area).</summary>
        static bool Sorts(Layout.SiteLayout L) => L.sortingArea;

        static string UnitsWord(double units) =>
            units > 0 ? $"{Js.S(units)} unit{(units == 1 ? "" : "s")} missing" : units < 0 ? $"{Js.S(-units)} unit{(units == -1 ? "" : "s")} found" : "no units net";

        /// <summary>The damaged bays found and not yet repaired (the debug panel passes `all` to see those nobody has found).</summary>
        public static List<RackRow> Racking(GameState s, bool all = false)
        {
            var o = new List<RackRow>();
            var list = s.stock?.racking;
            if (list == null) return o;
            foreach (var d in list)
            {
                if (d.foundAt == null && !all) continue;
                var row = new RackRow { id = d.id, label = d.label, slotId = d.slots.Count > 0 ? d.slots[0] : null };
                string when = d.repairAt != null ? Format.ClockString(d.repairAt.Value) : null;
                if (d.foundAt == null)
                {
                    row.grade = "Not found yet";
                    row.text = $"{d.grade}, knocked by {d.forkliftId}";
                    row.tone = Tone.neutral;
                }
                else if (d.grade == RackGrade.collapsed)
                {
                    row.grade = "Collapsed";
                    row.text = $"Being rebuilt: back in use about {when}";
                    row.tone = Tone.bad;
                }
                else if (d.grade == RackGrade.red)
                {
                    row.grade = "Red";
                    row.text = d.callout == true ? $"Contractor called out: repaired about {when}" : $"Unloaded and out of use until the contractor's visit, about {when}";
                    row.tone = Tone.bad;
                }
                else
                {
                    row.grade = "Amber";
                    row.text = $"Not refilled until the contractor's visit, about {when}";
                    row.tone = Tone.warn;
                }
                o.Add(row);
            }
            return o;
        }

        /// <summary>
        /// "Stock: 46 pallets of goods in (6 unchecked at the door, 2 noted short or over); 14 cycle counts, 2 put right; 1
        /// pallet shipped short. Racking: 2 knocks, 1 bay damaged." for the days' stock control, or null for days before it.
        /// </summary>
        public static string DayLine(List<StockDay> days)
        {
            int received = 0, uncheckedN = 0, noted = 0, counts = 0, found = 0, shortShipped = 0, strikes = 0, damaged = 0, returns = 0;
            bool any = false;
            foreach (var d in days)
            {
                if (d == null) continue;
                any = true;
                received += d.received;
                uncheckedN += d.@unchecked;
                noted += d.noted;
                counts += d.counts;
                found += d.found;
                shortShipped += d.shortShipped;
                strikes += d.strikes;
                damaged += d.damaged;
                returns += d.returns;
            }
            if (!any) return null;
            var parts = new List<string>();
            if (received > 0)
            {
                var inner = new List<string>();
                if (uncheckedN > 0) inner.Add($"{Js.S(uncheckedN)} unchecked at the door");
                if (noted > 0) inner.Add($"{Js.S(noted)} noted short or over");
                parts.Add($"{Format.Plural(received, "pallet")} of goods in{(inner.Count > 0 ? $" ({string.Join(", ", inner)})" : ", every one counted")}");
            }
            if (returns > 0) parts.Add($"{Format.Plural(returns, "pallet")} of customer returns graded");
            if (counts > 0) parts.Add($"{Format.Plural(counts, "cycle count")}{(found > 0 ? $", {Js.S(found)} put right" : ", all matching")}");
            if (shortShipped > 0) parts.Add($"{Format.Plural(shortShipped, "pallet")} shipped short");
            string stock = parts.Count > 0 ? $"Stock: {string.Join("; ", parts)}." : "";
            string racking = strikes > 0 || damaged > 0 ? $"{(stock.Length > 0 ? " " : "")}Racking: {Format.Plural(strikes, "knock")}{(damaged > 0 ? $", {Format.Plural(damaged, "bay")} found damaged" : "")}." : "";
            string line = stock + racking;
            return line.Length > 0 ? line : null;
        }

        /// <summary>The pallet panel's stock-control notes: where it was signed for unchecked, and when it was last counted (null when nothing to say).</summary>
        public static List<string> PalletNotes(GameState s, Pallet p)
        {
            var o = new List<string>();
            if (p == null) return o;
            if (p.uncheckedAt != null)
            {
                var d = s.docks[p.uncheckedAt];
                o.Add($"Signed for unchecked{(d != null ? $" at {Layout.Site.DockName(d)}" : "")}: nobody counted it against its advice note.");
            }
            if (p.returns == true) o.Add("A customer return: the sorter grades it at the scan, and the unsellable units go to the client's disposal.");
            if (p.countedAt != null) o.Add($"Last counted {Format.FmtRelative(p.countedAt.Value - s.time)}.");
            if (StockSystem.IsCycleCount(s, p.taskId != null ? s.tasks[p.taskId] : null)) o.Add("Booked for a cycle count.");
            var rack = p.loc is PalletInSlot ps ? Systems.Racking.DamageAt(s, ps.slotId) : null;
            if (rack?.foundAt != null) o.Add(rack.grade == RackGrade.amber ? "Its bay's racking is damaged (amber): not refilled until repaired." : "Its bay's racking is damaged: it is being moved out.");
            return o;
        }
    }
}
