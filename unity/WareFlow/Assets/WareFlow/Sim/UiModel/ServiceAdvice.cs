using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;

namespace WareFlow.Sim.UiModel
{
    public enum ServiceVerdict { advise, weigh, none }

    public sealed class ServicePick
    {
        public string id;
        /// <summary>Tonight, at the night rate, from SERVICE.nightHour once it is free (the advice never takes a forklift off now).</summary>
        public double night;
        /// <summary>Game hours of cover it has left (0: none).</summary>
        public double coverLeft;
        /// <summary>Faults likely to fall on it over the cover a service would add, and how many of them a service would catch (estimates).</summary>
        public double faults;
        public double caught;
        /// <summary>What those caught faults would save: call-outs in dollars (if paid for), or game minutes of stoppage (if waited out).</summary>
        public double savedCash;
        public double savedMinutes;
        public string why;
    }

    /// <summary>The night shift with one forklift off for a service: its crew and load (0 with nobody on at night).</summary>
    public sealed class ServiceNightLoad
    {
        public int crew;
        public double load;
    }

    public sealed class ServiceAdvice
    {
        public ServiceVerdict verdict;
        /// <summary>One line: what to do.</summary>
        public string headline;
        /// <summary>Why, in a sentence or two, with the figures it rests on.</summary>
        public string reason;
        /// <summary>The forklifts to book, in order (one a night, two on a big fleet), with the next one's turn after.</summary>
        public List<ServicePick> picks = new List<ServicePick>();
        /// <summary>How busy the rest of the fleet would be at the rush with one forklift down (null with no work in the forecast).</summary>
        public double? oneDown;
        /// <summary>The shift whose rush that is.</summary>
        public ShiftId? shift;
        /// <summary>Crewed forklifts on that shift.</summary>
        public int crew;
        /// <summary>The night shift with one forklift off for a service: its crew and load (0 with nobody on at night).</summary>
        public ServiceNightLoad night;
        /// <summary>Breakdown call-outs paid in the ledger's recent lines (the player's habit the savings rest on).</summary>
        public int callOuts;
        /// <summary>What the figures leave out.</summary>
        public List<string> caveats = new List<string>();
    }

    /// <summary>One forklift's line for its panel: where it stands in the advice (tone good, warn or info).</summary>
    public sealed class ServicePriorityLine
    {
        public Tone tone;
        public string text;
    }

    /// <summary>
    /// Service advice (the original `ui-model/serviceAdvice.ts`): which forklift, if any, is worth sending for its
    /// preventive service (systems/maintenance), when, and why, read from the site as it is. Pure and read-only: no
    /// random draw, no state changed, nothing saved; the buttons it offers are the forklift's own Service commands, which
    /// check again before they spend anything.
    ///
    /// What the game itself says a service buys: for two days after it, half of the breakdowns that fall on that forklift
    /// are caught first (SERVICE.catchShare, on a random stream of its own). Breakdowns come from the decision stream at a
    /// site's own pace, about a quarter of one a game hour whatever the fleet, and fall on a forklift that is free at the
    /// time, picked at random: so a forklift's share of them is about one in the fleet's size. What a caught breakdown
    /// saves depends on how the player answers one: waited out (free) it would have stopped the forklift for 15 game
    /// minutes; paid for, it would have cost the call-out (FORKLIFT_REPAIR). Hence the rules below: the call-outs the
    /// player paid lately (the ledger) decide whether there is money to save at all, and the night shift's load with one
    /// forklift off decides whether tonight is free. Figures are estimates, and the advice says so.
    /// </summary>
    public static class ServiceAdviceViews
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        public static class ADVICE
        {
            /// <summary>Breakdowns a site sees a game hour, measured.</summary>
            public const double faultsPerHour = 0.25;
            /// <summary>The share of a forklift's even share of them that falls on it in fact (a working fleet spares some).</summary>
            public const double faultShare = 0.8;
            /// <summary>Game minutes a breakdown waited out stops a forklift for (eventSystem: 90 sim seconds).</summary>
            public const double stopMinutes = 15;
            /// <summary>
            /// Load (with one forklift off) from which a shift is too busy to spare one: the night for a service, the rush for a
            /// fault. Settable, as a member of the original's ADVICE object is (tests/advice.test.ts tries a busy night).
            /// </summary>
            public static double busyFrom = 0.8;
            /// <summary>Call-outs saved against the fee: from this many times the fee a service is advised, from `weighFrom` worth weighing (settable, as busyFrom is).</summary>
            public const double adviseFrom = 2;
            public static double weighFrom = 1.2;
            /// <summary>A forklift whose cover has this many game hours left counts as covered.</summary>
            public const double coveredHours = 24;
            /// <summary>Cash to keep in hand after the fee (no advice to spend below it).</summary>
            public const double cashFloor = 4000;
            /// <summary>Fleets of this size or more take two services a night; smaller ones one.</summary>
            public const double twoANightFrom = 6;
        }

        /// <summary>Game hours of cover a forklift's last service has left (0 with none, or run out).</summary>
        public static double CoverLeft(GameState s, Forklift f)
        {
            if (f.servicedAt == null) return 0;
            double end = f.servicedAt.Value + SERVICE.coverHours * HOUR;
            return Math.Max(0, (end - s.time) / HOUR);
        }

        static string Pct(double u) => $"{Js.S(JsMath.Round(Math.Min(u, 9.99) * 100))}%";
        static string Money(double n) => $"${Js.Locale(JsMath.Round(n))}";
        static string One(double n) => n >= 10 ? Js.S(JsMath.Round(n)) : Js.Fixed(n, 1);

        /// <summary>Breakdown call-outs paid lately: the ledger's "Repair &lt;forklift&gt;" lines (it keeps its newest 80).</summary>
        static int CallOutsOf(GameState s) =>
            s.economy.ledger.Count(e => e.label.StartsWith("Repair ", StringComparison.Ordinal) && s.forklifts[e.label.Substring(7)] != null);

        /// <summary>The forecast's forklift load at the night shift's busiest hour with one forklift taken off (its moves model, forecastFrom).</summary>
        static ServiceNightLoad NightLoad(GameState s)
        {
            var sup = CapacityForecast.SupplyOf(s);
            int crew = Math.Min(sup.forklifts, sup.crew[ShiftId.night]);
            if (crew == 0) return new ServiceNightLoad { crew = crew, load = 0 };
            var d = CapacityForecast.DemandOf(s, sup);
            double conveyed = sup.sortingArea ? sup.conveyedShare : 0;
            double inMoves = conveyed + (1 - conveyed) * (sup.sortingArea ? WORKLOAD.sortedInboundMoves : 1);
            double demand = (d.inPallets * inMoves + d.outPallets * WORKLOAD.outboundMoves) * CapacityForecast.ShiftPeak(ShiftId.night);
            if (demand <= 0) return new ServiceNightLoad { crew = crew, load = 0 };
            if (crew == 1) return new ServiceNightLoad { crew = crew, load = 9.99 };
            return new ServiceNightLoad { crew = crew, load = demand / (WORKLOAD.movesPerHour * JsMath.Pow(crew - 1, WORKLOAD.fleetExponent) * sup.speed) };
        }

        /// <summary>The advice for site `s` now (see above).</summary>
        public static ServiceAdvice ServiceAdvice(GameState s)
        {
            var caveats = new List<string>
            {
                "Estimates: faults come at random, about a quarter of one a game hour at a site, on whichever forklift is free at the time; two days may bring none, or several.",
                "Whether you pay call-outs is read from your recent ledger. It leaves out what a stop costs on the day: one at the rush, or one that blocks an aisle, costs more than one in a quiet hour.",
            };
            var fl = s.forklifts.Values;
            var fc = CapacityForecast.Forecast(s);
            var dim = fc.dimensions.Find(d => d.id == CapacityId.forklifts);
            ShiftId? shift = dim?.shift;
            int crew = shift != null ? Math.Min(fl.Count, CapacityForecast.SupplyOf(s).crew[shift.Value]) : fl.Count(f => StaffSystem.Crewed(s, f));
            double demand = dim?.demandPerHour ?? 0;
            double cap = dim?.capacityPerHour ?? 0;
            // the rest of the fleet at the rush with one forklift down: the forecast's own fleet model, one fewer crewed
            double? oneDown = demand > 0 && cap > 0 && crew >= 2
                ? demand / (cap * JsMath.Pow((double)(crew - 1) / crew, WORKLOAD.fleetExponent))
                : demand > 0 && crew <= 1 ? double.PositiveInfinity : (double?)null;
            var night = NightLoad(s);
            int callOuts = CallOutsOf(s);
            bool payer = callOuts > 0;
            ServiceAdvice None(string headline, string reason, List<ServicePick> list = null) => new ServiceAdvice
            {
                verdict = ServiceVerdict.none,
                headline = headline,
                reason = reason,
                picks = list ?? new List<ServicePick>(),
                oneDown = oneDown,
                shift = shift,
                crew = crew,
                night = night,
                callOuts = callOuts,
                caveats = caveats,
            };
            if (fl.Count == 0) return None("No forklifts to service.", "The site has no forklifts yet.");
            // a fault never stops a site's last free forklift (eventSystem needs two free ones), so one forklift needs no cover
            if (fl.Count < 2) return None("No service needed with one forklift.", "Breakdowns only come to a fleet of two or more.");
            if (oneDown == null) return None("No service needed: no work in the forecast.", "With no contracts to work, a breakdown costs nothing to speak of.");
            // forklifts that could be booked: not in service, not booked already, not broken down
            var open = fl.Filter(f => !Maintenance.InService(s, f) && f.serviceAt == null && f.brokenUntil <= s.time);
            var booked = fl.Filter(f => f.serviceAt != null || Maintenance.InService(s, f));
            var uncovered = open.Filter(f => CoverLeft(s, f) < ADVICE.coveredHours);
            if (uncovered.Count == 0)
            {
                return None(
                    booked.Count > 0 ? "No more services needed for now." : "No service needed: your forklifts are covered.",
                    booked.Count > 0
                        ? $"{string.Join(", ", booked.Map(f => f.id))} {(booked.Count == 1 ? "is" : "are")} booked or in service; the rest are covered for at least {Js.S(ADVICE.coveredHours)} more hours."
                        : $"Every forklift was serviced in the last day; their cover runs {Js.S(ADVICE.coveredHours)} hours or more yet.");
            }
            // which first: no cover before some, then the least left; then the one free soonest (no job); then by number
            var order = uncovered.Sorted((a, b) =>
            {
                double c = CoverLeft(s, a) - CoverLeft(s, b);
                if (c != 0 && !double.IsNaN(c)) return c;
                double t = (string.IsNullOrEmpty(a.taskId) ? 0 : 1) - (string.IsNullOrEmpty(b.taskId) ? 0 : 1);
                if (t != 0) return t;
                return string.CompareOrdinal(a.id, b.id);
            });
            int perNight = fl.Count >= ADVICE.twoANightFrom ? 2 : 1;
            double start = NextNightStart(s);
            // forklifts already booked for tonight, in service now or serviced earlier tonight take tonight's turns: never the
            // fleet off at once, nor one after another through the night
            double from = NightWindowStart(s);
            int tonight = fl.Count(f =>
                Maintenance.InService(s, f)
                || (f.serviceAt != null && f.serviceAt.Value < start + 10 * HOUR)
                || (f.servicedAt != null && f.servicedAt.Value >= from && f.servicedAt.Value <= s.time));
            int slots = Math.Max(0, perNight - tonight);
            double share = 1.0 / fl.Count;
            var picks = new List<ServicePick>();
            for (int i = 0; i < order.Count && i < slots + 1; i++)
            {
                var f = order[i];
                double left = CoverLeft(s, f);
                // the faults likely to fall on it over the cover a service would add (its own share of the site's)
                double faults = ADVICE.faultsPerHour * ADVICE.faultShare * (SERVICE.coverHours - left) * share;
                double caught = faults * SERVICE.catchShare;
                string cover = left > 0 ? $"its cover runs out in about {Js.S(JsMath.Round(left))} h" : f.servicedAt == null ? "it has not been serviced" : "its cover has run out";
                picks.Add(new ServicePick
                {
                    id = f.id,
                    night = i < slots ? start : start + 24 * HOUR,
                    coverLeft = left,
                    faults = faults,
                    caught = caught,
                    savedCash = payer ? caught * EventSystem.ForkliftRepairCost(s) : 0,
                    savedMinutes = caught * (payer ? FORKLIFT_REPAIR.seconds / SIM_SECONDS_PER_GAME_MINUTE : ADVICE.stopMinutes),
                    why = $"{cover}; it would likely catch about {One(caught)} of the faults due on it over two days (an estimate).",
                });
            }
            var first = picks[0];
            double fee = SERVICE.feeNight;
            // what tonight's service is worth, both ways, in the player's own terms
            double ifPaid = first.caught * EventSystem.ForkliftRepairCost(s);
            double ifWaited = first.caught * ADVICE.stopMinutes;
            if (!payer)
            {
                // a service against stops waited out: forklift minutes for forklift minutes (and the fee); worth weighing only when
                // it saves more of them than it takes, at a rush with no room, from a night with nobody busy
                bool weigh = ifWaited > SERVICE.minutes && (oneDown ?? 0) >= ADVICE.busyFrom && night.load < ADVICE.busyFrom;
                string reason =
                    $"You wait breakdowns out (free; each stops a forklift for {Js.S(ADVICE.stopMinutes)} minutes). A service on {first.id} costs {Money(fee)} and {Js.S(SERVICE.minutes)} minutes off the floor and would save about {Js.S(JsMath.Round(ifWaited))} minutes of stops over two days (an estimate)" +
                    (weigh ? ", at a rush with no forklift to spare." : $", so it costs more than it saves. If you paid {Money(EventSystem.ForkliftRepairCost(s))} call-outs, it would save about {Money(ifPaid)}.");
                if (!weigh) return None("No service needed: it costs more than it saves.", reason, picks);
                if (s.economy.cash - fee < ADVICE.cashFloor) return None("No service advised: cash is tight.", $"A service at the night rate ({Money(fee)}) would leave less than {Money(ADVICE.cashFloor)} in hand.", picks);
                return WithTonight(s, ServiceVerdict.weigh, picks, reason, oneDown, shift, crew, night, callOuts, caveats, perNight);
            }
            if (s.economy.cash - fee < ADVICE.cashFloor) return None("No service advised: cash is tight.", $"A service at the night rate ({Money(fee)}) would leave less than {Money(ADVICE.cashFloor)} in hand.", picks);
            string value = $"You paid {Js.S(callOuts)} breakdown call-out{(callOuts == 1 ? "" : "s")} lately ({Money(EventSystem.ForkliftRepairCost(s))} each). A service on {first.id} ({Money(fee)}, {Js.S(SERVICE.minutes)} minutes off at night) would save about {Money(ifPaid)} in call-outs over two days (an estimate)";
            if (ifPaid < fee * ADVICE.weighFrom) return None("No service needed: too few faults to catch.", $"{value}: not enough to cover the fee on a fleet of {Js.S(fl.Count)}.", picks);
            if (night.load >= ADVICE.busyFrom)
            {
                return None(
                    "Not tonight: the night shift needs every forklift.",
                    $"{value}, but with one off at night the other {Js.S(night.crew - 1)} would be about {Pct(night.load)} busy, so it would cost work. Book one on a quiet night, or wait breakdowns out.",
                    picks);
            }
            var verdict = ifPaid >= fee * ADVICE.adviseFrom ? ServiceVerdict.advise : ServiceVerdict.weigh;
            string spare = night.crew != 0 ? $" (the other {Js.S(night.crew - 1)} about {Pct(night.load)} busy)" : " (nobody works it)";
            return WithTonight(s, verdict, picks, $"{value}, and the night has a forklift to spare{spare}.", oneDown, shift, crew, night, callOuts, caveats, perNight);
        }

        /// <summary>The verdict for the picks due tonight (or, when tonight's turns are taken, who is next).</summary>
        static ServiceAdvice WithTonight(
            GameState s,
            ServiceVerdict verdict,
            List<ServicePick> picks,
            string reason,
            double? oneDown,
            ShiftId? shift,
            int crew,
            ServiceNightLoad night,
            int callOuts,
            List<string> caveats,
            int perNight)
        {
            double start = picks[0].night;
            var firsts = picks.Filter(p => p.night == start);
            if (start > NextNightStart(s))
            {
                return new ServiceAdvice
                {
                    oneDown = oneDown,
                    shift = shift,
                    crew = crew,
                    night = night,
                    callOuts = callOuts,
                    caveats = caveats,
                    verdict = ServiceVerdict.none,
                    headline = $"Tonight's service is booked; next in line: {picks[0].id}, tomorrow night.",
                    reason = $"One forklift a night{(perNight > 1 ? " (two on a fleet this size)" : "")}, so the fleet is never short more than that at once.",
                    picks = picks,
                };
            }
            string names = string.Join(" and ", firsts.Map(p => p.id));
            string after = picks.Count > firsts.Count ? $" Then {picks[picks.Count - 1].id} the night after, so the fleet is never short two at once." : "";
            return new ServiceAdvice
            {
                oneDown = oneDown,
                shift = shift,
                crew = crew,
                night = night,
                callOuts = callOuts,
                caveats = caveats,
                verdict = verdict,
                headline = verdict == ServiceVerdict.advise ? $"Book {names} for tonight." : $"Worth weighing: {names} tonight.",
                reason = reason + after,
                picks = picks,
            };
        }

        /// <summary>The start of the night service window under way (from SERVICE.nightHour; before 06:00, last evening's), or the next one.</summary>
        static double NightWindowStart(GameState s)
        {
            double h = Format.HourOf(s.time);
            if (h >= SERVICE.nightHour) return s.time - (h - SERVICE.nightHour) * HOUR;
            if (h < 6) return s.time - (h + 24 - SERVICE.nightHour) * HOUR;
            return s.time + (SERVICE.nightHour - h) * HOUR;
        }

        /// <summary>The start of the next night service window from now (tonight from SERVICE.nightHour; now if it is night already).</summary>
        static double NextNightStart(GameState s)
        {
            double h = Format.HourOf(s.time);
            if (h >= SERVICE.nightHour || h < 6) return s.time;
            return s.time + (SERVICE.nightHour - h) * HOUR;
        }

        /// <summary>One forklift's line for its panel: where it stands in the advice.</summary>
        public static ServicePriorityLine ServicePriority(GameState s, Forklift f, ServiceAdvice advice = null)
        {
            advice ??= ServiceAdvice(s);
            if (Maintenance.InService(s, f)) return new ServicePriorityLine { tone = Tone.info, text = $"In service until {Format.ClockString(f.serviceUntil.Value)}." };
            if (f.serviceAt != null) return new ServicePriorityLine { tone = Tone.info, text = $"Booked for {Format.ClockString(f.serviceAt.Value)}." };
            int i = advice.picks.FindIndexOf(p => p.id == f.id);
            if (i >= 0 && advice.verdict != ServiceVerdict.none)
            {
                var p = advice.picks[i];
                string when = p.night > s.time + 20 * HOUR ? "tomorrow night" : "tonight";
                return new ServicePriorityLine
                {
                    tone = advice.verdict == ServiceVerdict.advise ? Tone.warn : Tone.info,
                    text = $"{(advice.verdict == ServiceVerdict.advise ? "Advised" : "Worth weighing")} {when}: {p.why}",
                };
            }
            double left = CoverLeft(s, f);
            if (left >= ADVICE.coveredHours) return new ServicePriorityLine { tone = Tone.good, text = $"Covered for another {Js.S(JsMath.Round(left))} h." };
            if (Maintenance.ServiceBlock(s, f) == null && advice.verdict == ServiceVerdict.none) return new ServicePriorityLine { tone = Tone.good, text = advice.headline };
            return new ServicePriorityLine
            {
                tone = Tone.info,
                text = advice.verdict == ServiceVerdict.none ? advice.headline : "Not first in line: faults fall on forklifts at random, so the advice takes one at a time.",
            };
        }
    }
}
