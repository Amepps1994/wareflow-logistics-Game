using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// How the player runs a site (Model/Policy, gameplay depth round 3): its pay against the local market and the crews'
    /// pallet bonus (Config.Pay). Pay reaches the wages (Pay.Wage), staff welfare (StaffSystem.SiteWelfare), the warned sick
    /// calls (WarningSystem) and new hires; a cut strains the Experts at once (MoraleSystem's strain). The bonus is paid
    /// for every pallet a forklift sets down while a bonus shift is on, makes that crew faster (CrewPace) and shortens the
    /// time between someone's near misses (SafetySystem). Nothing here draws from the game's random stream, and a site
    /// left as built keeps nothing in its state.
    /// </summary>
    public static class PolicySystem
    {
        static ServiceResult Ok(string m) => new ServiceResult { ok = true, message = m };
        static ServiceResult Fail(string m) => new ServiceResult { ok = false, message = m };

        /// <summary>The site's policy record, made when the first thing is changed from as built.</summary>
        static SitePolicy Policy(GameState s) => s.policy ??= new SitePolicy();

        /// <summary>Drop the record again once everything in it is back as built (a site left as built saves as before).</summary>
        static void Tidy(GameState s)
        {
            var p = s.policy;
            if (p == null) return;
            if (p.bonus != null && p.bonus.Count == 0) p.bonus = null;
            if (p.pay == null && p.bonus == null && p.bonusToday == null && p.bonusDay == null && p.tariff == null && p.charging == null && p.energyDeltaToday == null && p.energyDay == null && p.tariffDay == null) s.policy = null;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Energy and charging (Config.Energy)
        // -------------------------------------------------------------------------------------------------------------

        static bool Between(double h, double from, double to) => from <= to ? h >= from && h < to : h >= from || h < to;

        /// <summary>The price of the chargers' power now against the flat rate (1 on the flat rate).</summary>
        public static double EnergyRate(GameState s)
        {
            if (s.policy?.tariff != EnergyTariff.timeOfUse) return 1;
            double h = Format.HourOf(s.time);
            if (Between(h, Energy.ENERGY.nightFrom, Energy.ENERGY.nightTo)) return Energy.ENERGY.night;
            if (Between(h, Energy.ENERGY.peakFrom, Energy.ENERGY.peakTo)) return Energy.ENERGY.peak;
            return 1;
        }

        /// <summary>
        /// What charging `percent` of a battery costs now (the flat rate times EnergyRate); off the flat rate the difference
        /// is kept for the day (SitePolicy.energyDeltaToday), for the Upgrades tab.
        /// </summary>
        public static double ChargeCost(GameState s, double percent)
        {
            double flat = percent * ECONOMY.energyPerPercent;
            double rate = EnergyRate(s);
            if (rate == 1 || s.policy == null) return flat;
            var p = s.policy;
            int day = Format.DayOf(s.time);
            if (p.energyDay != day)
            {
                p.energyDay = day;
                p.energyDeltaToday = 0;
            }
            p.energyDeltaToday = (p.energyDeltaToday ?? 0) + flat * (rate - 1);
            return flat * rate;
        }

        /// <summary>What the chargers' power cost today against the flat rate (+ dearer, − cheaper; 0 on the flat rate).</summary>
        public static double EnergyDeltaToday(GameState s) => s.policy?.energyDay == Format.DayOf(s.time) ? s.policy.energyDeltaToday ?? 0 : 0;

        /// <summary>
        /// Below what charge a free forklift goes to a charger, by the charging rule: the setting's threshold as needed; topped
        /// up overnight to ENERGY.topUpTo; and kept off the chargers through the evening peak unless below ENERGY.peakFloor.
        /// </summary>
        public static double RuleThreshold(GameState s, double threshold)
        {
            var rule = s.policy?.charging;
            if (rule == null || rule == ChargeRule.asNeeded) return threshold;
            double h = Format.HourOf(s.time);
            if (Between(h, Energy.ENERGY.topUpFromHour, Energy.ENERGY.topUpToHour)) return Math.Max(threshold, Energy.ENERGY.topUpTo);
            if (rule == ChargeRule.avoidPeak && Between(h, Energy.ENERGY.peakFrom, Energy.ENERGY.peakTo)) return Math.Min(threshold, Energy.ENERGY.peakFloor);
            return threshold;
        }

        /// <summary>Change the energy contract: once a game day.</summary>
        public static ServiceResult SetTariff(SimContext ctx, EnergyTariff tariff)
        {
            var s = ctx.s;
            var now = s.policy?.tariff ?? EnergyTariff.flat;
            if (now == tariff) return Fail($"The site is already on {(tariff == EnergyTariff.flat ? "the flat rate" : "time-of-use rates")}.");
            int day = Format.DayOf(s.time);
            if (s.policy?.tariffDay == day) return Fail("The energy contract was changed today already: the supplier allows one change a day.");
            var p = Policy(s);
            p.tariff = tariff == EnergyTariff.flat ? (EnergyTariff?)null : tariff;
            p.tariffDay = day;
            Tidy(s);
            return Ok(tariff == EnergyTariff.flat
                ? "Back on the flat rate: charging costs the same at any hour."
                : $"On time-of-use rates: charging costs {Js.S(JsMath.Round(Energy.ENERGY.night * 100))}% of the flat rate overnight and {Js.S(JsMath.Round(Energy.ENERGY.peak * 100))}% at the evening peak ({Js.S(Energy.ENERGY.peakFrom)}:00–{Js.S(Energy.ENERGY.peakTo)}:00).");
        }

        /// <summary>Change the charging rule (at any time).</summary>
        public static ServiceResult SetCharging(SimContext ctx, ChargeRule rule)
        {
            var s = ctx.s;
            if ((s.policy?.charging ?? ChargeRule.asNeeded) == rule) return Fail("That is the charging rule already.");
            Policy(s).charging = rule == ChargeRule.asNeeded ? (ChargeRule?)null : rule;
            Tidy(s);
            return Ok(rule == ChargeRule.asNeeded
                ? "Forklifts charge as needed again."
                : rule == ChargeRule.nightTopUp
                    ? $"Forklifts top up overnight: below {Js.S(Energy.ENERGY.topUpTo)}% from {Js.S(Energy.ENERGY.topUpFromHour)}:00 to 0{Js.S(Energy.ENERGY.topUpToHour)}:00 a free one goes to charge."
                    : $"Forklifts top up overnight and stay off the chargers from {Js.S(Energy.ENERGY.peakFrom)}:00 to {Js.S(Energy.ENERGY.peakTo)}:00 unless below {Js.S(Energy.ENERGY.peakFloor)}%.");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Pay
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Set the site's pay. A rise takes effect at once; so does a cut, and it stings: every Expert on the floor is
        /// strained Pay.cutStrain steps for each level it falls (they may hand in their notice: MoraleSystem).
        /// </summary>
        public static ServiceResult SetPay(SimContext ctx, PayLevel level)
        {
            var s = ctx.s;
            var before = Pay.Of(s);
            var after = Pay.Of(level);
            if (before.id == after.id) return Fail($"Pay is already {after.label.ToLowerInvariant()}.");
            Policy(s).pay = after.id == PayLevel.market ? (PayLevel?)null : after.id;
            Tidy(s);
            StaffSystem.WelfareChanged(s);
            int fall = (int)before.id - (int)after.id;
            int strained = 0;
            if (fall > 0 && s.staff != null)
            {
                foreach (var m in StaffSystem.Members(s))
                {
                    if (!MoraleSystem.Counts(m) || m.noticeUntil != null) continue;
                    m.strain = (m.strain ?? 0) + Pay.cutStrain * fall;
                    strained++;
                }
            }
            double perDay = DailyWages(s);
            string bill = $" The wage bill comes to about {Format.FmtMoney(perDay)} a day.";
            string sting = strained > 0 ? $" {Format.Plural(strained, "Expert")} on the floor took the cut badly: they are nearer handing in their notice." : "";
            Helpers.Record(ctx, fall > 0 ? NotificationSeverity.warning : NotificationSeverity.info, $"Pay: {after.label.ToLowerInvariant()}", $"{after.blurb}{bill}{sting}", null, NotificationLink.staff);
            return Ok($"Pay set to {after.label.ToLowerInvariant()}.{bill}{sting}");
        }

        /// <summary>What a full day's rostered crews cost at the site's pay now (every shift's hours at its rate).</summary>
        public static double DailyWages(GameState s)
        {
            if (s.staff == null || s.staffing == null) return 0;
            double sum = 0;
            foreach (var def in SHIFTS) sum += StaffSystem.ShiftWagePerHour(s, def.id) * ((def.end - def.start + 24) % 24);
            return JsMath.Round(sum);
        }

        /// <summary>The same day at another pay level (the Staff tab's comparison): own staff scaled, agency temps as they are.</summary>
        public static double DailyWagesAt(GameState s, PayLevel level)
        {
            double now = DailyWages(s);
            double from = Pay.Of(s).wages;
            double to = Pay.Of(level).wages;
            return from == to ? now : JsMath.Round(now / from * to);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The pallet bonus
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>This shift's crew earns the pallet bonus.</summary>
        public static bool BonusOn(GameState s, ShiftId shift) => s.policy?.bonus != null && s.policy.bonus.Contains(shift);

        /// <summary>The crew at work now earns the pallet bonus.</summary>
        public static bool BonusNow(GameState s) => s.policy?.bonus != null && BonusOn(s, ShiftAt(s.time));

        /// <summary>Turn the pallet bonus on or off for one shift's crew.</summary>
        public static ServiceResult SetBonus(SimContext ctx, ShiftId shift, bool on)
        {
            var s = ctx.s;
            string label = SHIFT_BY_ID[shift].label.ToLowerInvariant();
            if (BonusOn(s, shift) == on) return Fail($"The {label} shift {(on ? "already earns" : "does not earn")} the pallet bonus.");
            var p = Policy(s);
            if (on)
            {
                var list = p.bonus ?? new List<ShiftId>();
                list.Add(shift);
                // kept in shift order, so saves and the tab read alike
                list.Sort((a, b) => ((int)a).CompareTo((int)b));
                p.bonus = list;
            }
            else p.bonus?.Remove(shift);
            Tidy(s);
            return Ok(on
                ? $"The {label} shift earns ${Js.Fixed(Pay.BONUS.perPallet, 2)} a pallet moved: about {Js.S(JsMath.Round((Pay.BONUS.pace - 1) * 100))}% faster, and more near misses."
                : $"The {label} shift is back on plain wages.");
        }

        /// <summary>
        /// How fast the crew at work does its own work against the pace the game was built on: staff welfare, and the pallet
        /// bonus on a bonus shift.
        /// </summary>
        public static double CrewPace(GameState s) => StaffSystem.WelfarePace(s) * (BonusNow(s) ? Pay.BONUS.pace : 1);

        /// <summary>A forklift set a pallet down: on a bonus shift, the crew earns its bonus (paid with the wages).</summary>
        public static void PalletMoved(SimContext ctx)
        {
            var s = ctx.s;
            if (!BonusNow(s) || s.staffing == null) return;
            var p = s.policy;
            int day = Format.DayOf(s.time);
            if (p.bonusDay != day)
            {
                p.bonusDay = day;
                p.bonusToday = 0;
            }
            double amount = Pay.BONUS.perPallet;
            p.bonusToday = (p.bonusToday ?? 0) + amount;
            var st = s.staffing;
            st.wageAccumulator += amount;
            st.wagesToday += amount;
            st.wagesTotal += amount;
        }

        /// <summary>The pallet bonus paid today (0 on a day without one).</summary>
        public static double BonusToday(GameState s) => s.policy?.bonusDay == Format.DayOf(s.time) ? s.policy.bonusToday ?? 0 : 0;

        /// <summary>The time before someone on foot can be in another near miss: shorter while a bonus crew is rushing.</summary>
        public static double NearMissCooldown(GameState s) => SAFETY.cooldown * (BonusNow(s) ? Pay.BONUS.nearMissCooldown : 1);

        /// <summary>
        /// The same for one person: longer with a health and safety advisor in the office and, for the floor, while their
        /// shift's lead is on site (round 7), more so on a briefed shift (round 8; exactly NearMissCooldown(s) with none of them).
        /// </summary>
        public static double NearMissCooldown(GameState s, StaffMember m) => NearMissCooldown(s) * OfficeEffects.Of(s).nearMissCooldown * LeadSystem.NearMissFactor(s, m) * BriefingSystem.NearMissFactor(s, m);
    }
}
