using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Volume;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Clients who ask for more (Config.Volume): once a day may bring one client at a site asking to grow its volume for
    /// the rest of the term. The ask waits on the client's contract (Contract.ask) in the Contracts tab, not on a decision
    /// card, so it holds up nothing else; the player takes it on, asks a better rate for it, or lets it pass. Whether a day
    /// brings one, when, which client and how much come from hashes of the site's seed and the day; a client's answer to a
    /// better rate from its contract's id and the day. Nothing is drawn from the game's random stream, and a site where
    /// no ask is taken on books exactly as before. Runs with the contracts, once a sim second.
    /// </summary>
    public static class VolumeSystem
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        static double Roll(GameState s, int day, int salt) => WarningSystem.Roll(s.seed ^ 0x6a09e667, day, salt);

        /// <summary>The ask open at this site now, if any.</summary>
        public static Contract OpenAsk(GameState s)
        {
            foreach (var c in s.contracts.active.ValuesInPlace)
                if (c.status == ContractStatus.active && c.ask != null && c.ask.answer == null) return c;
            return null;
        }

        /// <summary>A client that may ask now: well served, in good standing, judged on enough shipments, with a day of its term left, not asked yet this term.</summary>
        public static bool MayAsk(GameState s, Contract c) =>
            c.status == ContractStatus.active && c.ask == null && !ContractSystem.InStarterGrace(s, c) && c.warnedAt < 0 && !ContractSystem.BelowService(c)
            && c.record.Count >= Contracts.SLA.minShipments && c.endsAt - s.time >= VOLUME.minDaysLeft * DAY_SIM_SECONDS;

        /// <summary>The hour of the clock a site's ask comes on a day (in office hours, by quarter-hours).</summary>
        public static double AskHour(GameState s, int day) =>
            VOLUME.fromHour + Math.Floor(Roll(s, day, 2) * ((VOLUME.toHour - VOLUME.fromHour) * 4 + 1)) / 4;

        /// <summary>Does this site have an ask coming today?</summary>
        public static bool AskDay(GameState s, int day) => day >= VOLUME.firstDay && Roll(s, day, 1) < VOLUME.perDay;

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tick % 30 != 19 || s.gameOver || s.tutorial.active) return;
            Lapse(ctx);
            int day = Format.DayOf(s.time);
            if (!AskDay(s, day) || s.time < WarningSystem.TimeAt(day, AskHour(s, day)) || s.time >= WarningSystem.TimeAt(day, VOLUME.toHour + 2)) return;
            if (OpenAsk(s) != null) return;
            // one ask a day at a site
            foreach (var c in s.contracts.active.ValuesInPlace) if (c.ask != null && Format.DayOf(c.ask.at) == day) return;
            Ask(ctx, day);
        }

        /// <summary>A client asks for more now: one of those that may, picked by the day's roll. Null when none may.</summary>
        public static Contract Ask(SimContext ctx, int day)
        {
            var s = ctx.s;
            var may = new List<Contract>();
            foreach (var c in s.contracts.active.Values) if (MayAsk(s, c)) may.Add(c);
            if (may.Count == 0) return null;
            var k = may[(int)Math.Min(may.Count - 1, Math.Floor(Roll(s, day, 3) * may.Count))];
            int steps = (int)JsMath.Round((VOLUME.growMax - VOLUME.growMin) / 0.05);
            double share = VOLUME.growMin + Math.Floor(Roll(s, day, 4) * (steps + 1)) * 0.05;
            share = JsMath.Round(share * 100) / 100;
            k.ask = new VolumeAsk { share = share, at = s.time, until = s.time + VOLUME.answerHours * HOUR };
            Helpers.Notify(ctx, NotificationSeverity.info, $"{k.client} wants to send more",
                $"Business is growing: {Js.S(JsMath.Round(share * 100))}% more deliveries and orders for the rest of the term, about {Format.FmtMoney(ExtraPerDay(k))} a day more at the same rates. Answer in the Contracts tab within {Js.S(VOLUME.answerHours)} h.",
                null, true, NotificationLink.contracts);
            return k;
        }

        /// <summary>The extra work as terms of its own (for the workload forecast and the value): the share of the contract's flows.</summary>
        public static ContractTerms Extra(Contract c)
        {
            var t = c.terms.Copy();
            double share = c.ask?.share ?? 0;
            t.inPerDay = c.terms.inPerDay * share;
            t.outPerDay = c.terms.outPerDay * share;
            return t;
        }

        /// <summary>What the extra work brings a day at the contract's rates.</summary>
        public static double ExtraPerDay(Contract c) => JsMath.Round(ContractSystem.DailyValue(Extra(c)) / 10) * 10;

        /// <summary>The chance the client agrees to a better rate for the extra work (as it meets a counter-offer).</summary>
        public static double BetterChance(GameState s, Contract c) => ContractSystem.CounterChance(s, c.client);

        /// <summary>The client's answer to a better rate: a number in [0, 1) from the game's seed, its contract and the day it asked.</summary>
        static double BetterRoll(GameState s, Contract c)
        {
            int h = s.seed ^ 0x3c6ef372;
            foreach (char ch in c.id) h = unchecked(h * 31 + ch);
            return WarningSystem.Roll(h, Format.DayOf(c.ask.at), 7);
        }

        static ContractTerms Grown(Contract c, double rate)
        {
            var t = c.terms.Copy();
            double k = 1 + c.ask.share;
            t.inPerDay = JsMath.Round(c.terms.inPerDay * k * 10) / 10;
            t.outPerDay = JsMath.Round(c.terms.outPerDay * k * 10) / 10;
            if (rate != 1)
            {
                t.rateIn = JsMath.Round(c.terms.rateIn * rate);
                t.rateOut = JsMath.Round(c.terms.rateOut * rate);
            }
            return t;
        }

        /// <summary>
        /// Answer an open ask: "yes" takes the work on at the same rates; "better" asks for VOLUME.betterRate more a pallet on
        /// the whole contract (the client agrees with BetterChance, else takes the work elsewhere); "no" lets it pass.
        /// </summary>
        public static ServiceResult Answer(SimContext ctx, string contractId, string answer)
        {
            var s = ctx.s;
            var c = s.contracts.active[contractId ?? ""];
            if (c == null || c.status != ContractStatus.active) return new ServiceResult { ok = false, message = "That contract has ended." };
            if (c.ask == null || c.ask.answer != null) return new ServiceResult { ok = false, message = $"{c.client} is not asking for anything now." };
            string pct = $"{Js.S(JsMath.Round(c.ask.share * 100))}%";
            switch (answer)
            {
                case "yes":
                    c.terms = Grown(c, 1);
                    c.ask.answer = "yes";
                    Helpers.Record(ctx, NotificationSeverity.success, $"{c.client}: {pct} more work", $"{Js.S(ContractSystem.PerDay(c.terms.inPerDay))} deliveries and {Js.S(ContractSystem.PerDay(c.terms.outPerDay))} orders a day to the end of the term.", null, NotificationLink.contracts);
                    return new ServiceResult { ok = true, message = $"Taken on: {c.client} sends {pct} more for the rest of the term." };
                case "better":
                {
                    if (BetterRoll(s, c) < BetterChance(s, c))
                    {
                        c.terms = Grown(c, VOLUME.betterRate);
                        c.ask.answer = "better";
                        string more = Js.S(JsMath.Round((VOLUME.betterRate - 1) * 100));
                        Helpers.Record(ctx, NotificationSeverity.success, $"{c.client} agreed: {pct} more at {more}% more", $"{more}% more a pallet on the whole contract for the rest of the term.", null, NotificationLink.contracts);
                        return new ServiceResult { ok = true, message = $"{c.client} agreed: {pct} more work and {more}% more a pallet." };
                    }
                    c.ask.answer = "refused";
                    return new ServiceResult { ok = true, message = $"{c.client} would not pay more: the extra work goes to another warehouse." };
                }
                case "no":
                    c.ask.answer = "no";
                    return new ServiceResult { ok = true, message = $"{c.client}'s extra work goes elsewhere this term. No hard feelings." };
                default:
                    return new ServiceResult { ok = false, message = "Unknown answer." };
            }
        }

        /// <summary>An ask nobody answered in time lapses: the client takes the extra work elsewhere.</summary>
        static void Lapse(SimContext ctx)
        {
            var s = ctx.s;
            foreach (var c in s.contracts.active.ValuesInPlace)
            {
                if (c.ask == null || c.ask.answer != null || s.time < c.ask.until) continue;
                c.ask.answer = "lapsed";
                Helpers.Record(ctx, NotificationSeverity.info, $"{c.client} sent its extra work elsewhere", "Nobody answered its ask in time.", null, NotificationLink.contracts);
            }
        }
    }
}
