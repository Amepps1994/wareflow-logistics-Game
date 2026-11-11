using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Staff;
using E = WareFlow.Sim.Config.Energy.ENERGY;

namespace WareFlow.Sim.UiModel
{
    /// <summary>One pay level as the Staff tab offers it: what a day's rostered crews would cost at it.</summary>
    public sealed class PayOption
    {
        public PayLevel id;
        public string label;
        public string blurb;
        public double perDay;
        public bool current;
    }

    /// <summary>One shift's pallet bonus switch.</summary>
    public sealed class BonusShiftRow
    {
        public ShiftId shift;
        public string label;
        public bool on;
        /// <summary>The shift on duty now.</summary>
        public bool current;
    }

    /// <summary>Staff tab → Pay and bonus (PolicySystem, Config.Pay).</summary>
    public sealed class PayView
    {
        public List<PayOption> options = new List<PayOption>();
        /// <summary>What the pay does now, in a line.</summary>
        public string summary;
        public List<BonusShiftRow> bonus = new List<BonusShiftRow>();
        /// <summary>The pallet bonus paid today.</summary>
        public double bonusToday;
        /// <summary>What a shift's bonus costs at the site's pace now, roughly (the pallets moved in the last hour, over a shift).</summary>
        public double bonusPerShift;
        /// <summary>The bonus explained, with that estimate.</summary>
        public string bonusText;
    }

    /// <summary>One course a person could be sent on, with its price here and why not, if not.</summary>
    public sealed class CourseOption
    {
        public StaffTraitId teaches;
        public string label;
        /// <summary>The strength it teaches, in plain words.</summary>
        public string text;
        public double cost;
        /// <summary>Why they cannot go now (null when they can).</summary>
        public string block;
    }

    /// <summary>The person panel's Courses section (Config.Courses).</summary>
    public sealed class CourseView
    {
        /// <summary>The course they took ("Eco driving: the battery lasts a third longer."), or null.</summary>
        public string taken;
        /// <summary>Away on it now, and until when; null otherwise.</summary>
        public string away;
        public List<CourseOption> options = new List<CourseOption>();
        /// <summary>Where the courses are run and what that costs the crew.</summary>
        public string note;
    }

    /// <summary>A forklift on hire, as the Upgrades tab lists it.</summary>
    public sealed class HiredRow
    {
        public string id;
        /// <summary>"on hire 2 days, paid to tomorrow 09:40".</summary>
        public string text;
        /// <summary>Why it cannot go back now (null when it can).</summary>
        public string block;
    }

    /// <summary>Upgrades → Fleet → Hire a forklift (Config.Hire).</summary>
    public sealed class HireView
    {
        public double perDay;
        /// <summary>A day of hire with its running cost and an operator on every shift (when Crew every forklift is on).</summary>
        public double dayCost;
        public List<HiredRow> hired = new List<HiredRow>();
        /// <summary>Why another cannot be hired now (null when it can; the cash is the HUD's check).</summary>
        public string block;
        public string text;
    }

    /// <summary>A client's open ask for more on its card in the Contracts tab (VolumeSystem).</summary>
    public sealed class VolumeAskView
    {
        public string contractId;
        public string client;
        /// <summary>"Brightway wants to send 30% more…" with what it brings a day.</summary>
        public string text;
        /// <summary>The busiest hour now and with the extra work ("busiest hour 74% → 91% of what the forklifts can move").</summary>
        public string load;
        public Tone tone;
        /// <summary>"answer within 2 h 40 min".</summary>
        public string time;
        public string betterLabel;
        public string betterHint;
    }

    /// <summary>Upgrades → Warehouse → Energy and charging (Config.Energy).</summary>
    public sealed class EnergyView
    {
        public EnergyTariff tariff;
        public ChargeRule rule;
        /// <summary>The price of power now, as a share of the flat rate, in words ("night rate, 55%").</summary>
        public string now;
        /// <summary>The chargers' power today at the flat rate, and what the contract made of it (+ dearer, − cheaper).</summary>
        public double flatToday;
        public double deltaToday;
        /// <summary>Why the contract cannot change now (once a day), or null.</summary>
        public string tariffBlock;
        public string tariffText;
        public string ruleText;
    }

    /// <summary>A client card's key account line (Config.KeyAccounts).</summary>
    public sealed class KeyAccountView
    {
        public bool on;
        /// <summary>Another can be named now (a free slot), or this one is named.</summary>
        public bool can;
        public string text;
        public string hint;
    }

    /// <summary>One slow product in the Stock tab (Config.SlowStock).</summary>
    public sealed class SlowRow
    {
        public string sku;
        public string name;
        /// <summary>"Brightway · 14 pallets, the oldest in 2 days, next to no orders".</summary>
        public string text;
        /// <summary>The button's words, or null once its collection is booked.</summary>
        public string action;
        public string hint;
    }

    /// <summary>The views of how the player runs a site (gameplay depth, round 3). Read-only.</summary>
    public static class PolicyViews
    {
        /// <summary>The Stock tab's slow stock, and what asking for it back does.</summary>
        public static List<SlowRow> Slow(GameState s)
        {
            var o = new List<SlowRow>();
            foreach (var l in SlowStockSystem.Lines(s))
            {
                string name = Data.Products.Product(l.sku)?.name ?? l.sku;
                o.Add(new SlowRow
                {
                    sku = l.sku,
                    name = name,
                    text = l.booked ? $"{l.client} · going back: its truck is booked" : $"{l.client} · {Format.Plural(l.pallets, "pallet")} free in the racks, the oldest in {Js.S(System.Math.Floor(l.days))} day{(System.Math.Floor(l.days) == 1 ? "" : "s")}, next to no orders",
                    action = l.booked ? null : $"Ask {l.client} to take {l.back} back",
                    hint = $"Frees {Format.Plural(l.back, "rack position")}; {l.client} pays ${Js.S(COLLECTION.feePerPallet)} a pallet for the handling and {Js.S(SlowStock.SLOW.keep)} stay for the odd order. If it orders {name} again before its next delivery, those orders may leave short.",
                });
            }
            return o;
        }

        /// <summary>The key account line for a running contract, or null.</summary>
        public static KeyAccountView KeyAccount(GameState s, string contractId)
        {
            var c = s.contracts.active[contractId ?? ""];
            if (c == null || c.status != ContractStatus.active) return null;
            int slots = KeyAccountSystem.Slots(s), named = KeyAccountSystem.Named(s);
            bool on = c.key == true;
            return new KeyAccountView
            {
                on = on,
                can = on || named < slots,
                text = on ? "Key account: its work goes first" : $"Key accounts {named}/{slots}",
                hint = $"A key account's picks, loads and unloads go ahead of other clients' work at the same urgency (+{Js.S(KeyAccounts.KEY.boost)} in dispatch, where an express order gets +10): protect a strict or unhappy client, at the cost of the others' work waiting on a busy evening. {Format.Plural(slots, "key account")} here{(slots < KeyAccounts.KEY.max ? "; each account manager in the office adds one" : "")}.",
            };
        }

        public static EnergyView Energy(GameState s)
        {
            var v = new EnergyView { tariff = s.policy?.tariff ?? EnergyTariff.flat, rule = s.policy?.charging ?? ChargeRule.asNeeded };
            double rate = PolicySystem.EnergyRate(s);
            v.now = v.tariff == EnergyTariff.flat ? "flat rate" : rate < 1 ? $"night rate now, {Js.S(JsMath.Round(rate * 100))}%" : rate > 1 ? $"peak rate now, {Js.S(JsMath.Round(rate * 100))}%" : "day rate now, 100%";
            double units = 0;
            foreach (var c in s.chargers.ValuesInPlace) units += c.energyToday;
            // the chargers count 0.24 of a unit a percent charged (ForkliftSystem), and a percent costs ECONOMY.energyPerPercent
            v.flatToday = JsMath.Round(units / 0.24 * ECONOMY.energyPerPercent);
            v.deltaToday = JsMath.Round(PolicySystem.EnergyDeltaToday(s));
            v.tariffBlock = s.policy?.tariffDay == Format.DayOf(s.time) ? "Changed today already: one change a day." : null;
            string pct(double x) => $"{Js.S(JsMath.Round(x * 100))}%";
            v.tariffText = $"Time-of-use: {pct(E.night)} of the flat rate from {Js.S(E.nightFrom)}:00 to 0{Js.S(E.nightTo)}:00, {pct(E.peak)} from {Js.S(E.peakFrom)}:00 to {Js.S(E.peakTo)}:00, the flat rate in between. It pays when the batteries are charged overnight and kept off the chargers at the evening peak; on as-needed charging it can cost more than the flat rate.";
            v.ruleText = $"As needed: below the threshold in Settings ({Js.S(s.settings.chargeThreshold)}%). Night top-up: as well, below {Js.S(E.topUpTo)}% from {Js.S(E.topUpFromHour)}:00 to 0{Js.S(E.topUpToHour)}:00 while the work is light. Avoid the peak: that, and from {Js.S(E.peakFrom)}:00 to {Js.S(E.peakTo)}:00 only below {Js.S(E.peakFloor)}%, so the evening rush runs on what the night left in the batteries.";
            return v;
        }

        /// <summary>The open ask on a contract, or null.</summary>
        public static VolumeAskView Ask(GameState s, string contractId)
        {
            var c = s.contracts.active[contractId ?? ""];
            if (c?.ask == null || c.ask.answer != null || c.status != ContractStatus.active) return null;
            string pct = $"{Js.S(JsMath.Round(c.ask.share * 100))}%";
            var now = ContractSystem.WorkloadOf(s);
            var with = ContractSystem.WorkloadOf(s, VolumeSystem.Extra(c));
            double a = JsMath.Round(now.peak * 100), b = JsMath.Round(with.peak * 100);
            string what = with.peakDocks >= with.peakForklifts ? "the doors" : "the forklifts";
            var tone = b >= 100 ? Tone.bad : b >= Capacity.LOAD_MARK * 100 ? Tone.warn : Tone.good;
            double left = Format.GameMinutes(c.ask.until - s.time);
            string more = Js.S(JsMath.Round((Volume.VOLUME.betterRate - 1) * 100));
            return new VolumeAskView
            {
                contractId = c.id,
                client = c.client,
                text = $"{c.client} wants to send {pct} more deliveries and orders for the rest of the term, about {Format.FmtMoney(VolumeSystem.ExtraPerDay(c))} a day more at the same rates.",
                load = $"Busiest hour {Js.S(a)}% → {Js.S(b)}% of what {what} can handle (estimate).{(b >= 100 ? " More than the site can take: trucks would queue and run late." : "")}",
                tone = tone,
                time = left >= 1 ? $"Answer within {Format.FmtDuration(left)}" : "Answer now",
                betterLabel = $"Ask {more}% more a pallet",
                betterHint = $"On the whole contract for the rest of the term. {c.client} agrees about {Js.S(JsMath.Round(VolumeSystem.BetterChance(s, c) * 100))}% of the time; if not, the extra work goes elsewhere.",
            };
        }

        public static HireView Hire(GameState s)
        {
            var v = new HireView { perDay = Config.Hire.HIRE.perDay, dayCost = HireSystem.DayCost(s), block = HireSystem.HireBlock(s) };
            foreach (var f in s.forklifts.Values)
            {
                if (!HireSystem.Hired(f)) continue;
                double days = System.Math.Max(1, System.Math.Round(((f.hirePaidTo ?? s.time) - f.hiredAt.Value) / Balance.DAY_SIM_SECONDS));
                v.hired.Add(new HiredRow { id = f.id, text = $"on hire {Format.Plural(days, "day")}, paid to {MoraleSystem.When(s, f.hirePaidTo ?? s.time)}", block = HireSystem.ReturnBlock(s, f) });
            }
            var buy = Upgrades.UPGRADE_BY_ID[UpgradeId.buyForklift];
            double price = Upgrades.UpgradeCost(buy, s.upgrades.Get(UpgradeId.buyForklift));
            v.text = $"{Format.FmtMoney(v.perDay)} a day to the hire company, billed a day ahead, on top of its running cost{(s.staffing?.roster?.autoCrew == true ? " and an operator on every shift" : "")}: about {Format.FmtMoney(v.dayCost)} a day in all. Buying one costs {Format.FmtMoney(price)} up front, so hire for a rush of a week or so and buy for good. The hire company services its own forklifts, and one goes back from its panel whenever it stands free (no refund for the day it is paid to).";
            return v;
        }

        /// <summary>The Courses section for one person (null for nobody, or an agency temp).</summary>
        public static CourseView Courses(GameState s, string staffId)
        {
            var m = s.staff?[staffId ?? ""];
            if (m == null || m.agency == true) return null;
            var v = new CourseView();
            if (m.course != null)
            {
                var c = CourseSystem.Find(m.course.Value);
                v.taken = $"{c?.label ?? "A course"}: {TRAIT_BY_ID[m.course.Value].text}";
            }
            if (WarningSystem.Away(s, m) && m.off == StaffOff.course) v.away = $"Away on the course until {MoraleSystem.When(s, m.offUntil.Value)}.";
            else if (WarningSystem.OffBooked(s, m) && m.off == StaffOff.course && m.offFrom != null) v.away = $"At the college for the shift from {MoraleSystem.When(s, m.offFrom.Value)}.";
            if (m.course == null)
                foreach (var c in CourseSystem.CoursesFor(m))
                    v.options.Add(new CourseOption { teaches = c.teaches, label = c.label, text = TRAIT_BY_ID[c.teaches].text, cost = CourseSystem.Cost(s, c), block = CourseSystem.Block(s, m, c) });
            v.note = CourseSystem.OnSite(s)
                ? "Run in the training centre: a quarter off, and nobody misses a shift. One course each; the strength stacks on their own trait."
                : "At the college: they spend their next shift there and the crew runs a person short. The training centre (Upgrades) runs courses on site, a quarter cheaper. One course each; the strength stacks on their own trait.";
            return v;
        }

        static string Pct(double x) => $"{Js.S(JsMath.Round(x * 100))}%";

        public static PayView PayAndBonus(GameState s)
        {
            var v = new PayView();
            var now = Pay.Of(s);
            foreach (var def in Pay.LEVELS)
                v.options.Add(new PayOption { id = def.id, label = def.label, blurb = def.blurb, perDay = PolicySystem.DailyWagesAt(s, def.id), current = def.id == now.id });
            v.summary = now.id == PayLevel.market
                ? "At the market rate: welfare, sick calls and new hires as usual."
                : now.id == PayLevel.below
                    ? $"Below the market: {Pct(1 - now.wages)} off your own staff's wages, welfare {Js.S(now.welfare)}, more sick calls. A raise back costs nothing more than the wages."
                    : $"Above the market: {Pct(now.wages - 1)} more on your own staff's wages, welfare +{Js.S(now.welfare)}, fewer sick calls, new hires with {Js.S(now.hireXp)} hours' experience.";
            var cur = ShiftAt(s.time);
            foreach (var def in SHIFTS) v.bonus.Add(new BonusShiftRow { shift = def.id, label = def.label, on = PolicySystem.BonusOn(s, def.id), current = def.id == cur });
            v.bonusToday = JsMath.Round(PolicySystem.BonusToday(s));
            double perHour = MetricsSystem.ThroughputPerHour(s);
            v.bonusPerShift = JsMath.Round(perHour * 8 * Pay.BONUS.perPallet);
            string estimate = perHour > 0 ? $" At the last hour's pace a shift's bonus comes to about {Format.FmtMoney(v.bonusPerShift)}." : "";
            v.bonusText = $"${Js.Fixed(Pay.BONUS.perPallet, 2)} to the crew for every pallet a forklift sets down on a bonus shift: everyone on it works {Pct(Pay.BONUS.pace - 1)} faster, but people in a hurry get into near misses more often.{estimate} Worth it when the shift is the bottleneck; money thrown away on a quiet one.";
            return v;
        }
    }
}
