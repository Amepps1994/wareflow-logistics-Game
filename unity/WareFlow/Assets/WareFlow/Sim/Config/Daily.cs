using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Config
{
    public struct DailyProgressInfo
    {
        public int shipments;
        public int late;
        public double net;
        /// <summary>The day's revenue, and its penalties, claims and detention.</summary>
        public double revenue;
        public double penalties;
    }

    /// <summary>
    /// The daily target (the original `config/daily.ts`), a different challenge each day in turn: complete enough shipments
    /// with enough of them on time, fewer shipments but more of them on time, or a day's net result. It follows the clients
    /// under contract, is scaled to the hours left in the day when it is set, and pays at midnight. Days met in a row build
    /// a streak that raises the reward. The network sets and judges it (Network.CheckDaily).
    /// </summary>
    public static class Daily
    {
        public static class DAILY
        {
            /// <summary>On-time share a shipments day needs.</summary>
            public const double onTime = 0.9;
            /// <summary>Share of the clients' booked shipments a day the shipments target asks for.</summary>
            public const double share = 0.9;
            /// <summary>On-time share a punctual day needs, and the part of a shipments day's count it asks for.</summary>
            public const double punctualOnTime = 0.97;
            public const double punctualShare = 0.7;
            /// <summary>A profit day's net result, as a share of what the clients pay in a day.</summary>
            public const double profitShare = 0.45;
            /// <summary>The same in a career that keeps the real books (Config/Business), whose margins are thinner.</summary>
            public const double realProfitShare = 0.18;
            /// <summary>Never fewer shipments than this (for a whole day).</summary>
            public const double min = 6;
            /// <summary>Reward per shipment of a shipments day's count, before the kind's and the streak's bonus.</summary>
            public const double perShipment = 25;
            /// <summary>Each day of the streak adds this share to the reward, up to streakCap days.</summary>
            public const double streakStep = 0.25;
            public const int streakCap = 4;
            /// <summary>XP for a target met.</summary>
            public const double xp = 50;
            /// <summary>A clean day: penalties, claims and detention at most this share of the day's revenue, with a punctual day's count of shipments.</summary>
            public const double cleanShare = 0.03;
            /// <summary>A takings day: revenue of at least this share of what the clients pay in a day.</summary>
            public const double revenueShare = 0.9;
        }

        /// <summary>
        /// The kinds in the order the days take them: day 1 (the first after the guided shift) asks for shipments. The clean
        /// day and the takings day (2.3) come after the first three, so days 1 to 3 ask what they always did.
        /// </summary>
        public static readonly DailyKind[] DAILY_KINDS = { DailyKind.shipments, DailyKind.punctual, DailyKind.profit, DailyKind.clean, DailyKind.revenue };

        /// <summary>What each kind is called on the card and in its notices.</summary>
        public static readonly Dictionary<DailyKind, string> DAILY_KIND_NAME = new Dictionary<DailyKind, string>
        {
            [DailyKind.shipments] = "Shipments day", [DailyKind.punctual] = "Punctual day", [DailyKind.profit] = "Profit day",
            [DailyKind.clean] = "Clean day", [DailyKind.revenue] = "Takings day",
        };

        /// <summary>Every kind but a shipments day is the harder ask, so it pays more.</summary>
        static double KindReward(DailyKind k) => k == DailyKind.shipments ? 1 : 1.25;

        /// <summary>The day's kind, in turn.</summary>
        public static DailyKind DailyKindOf(double day)
        {
            int n = DAILY_KINDS.Length;
            int i = (int)((((Math.Max(1, Math.Floor(day)) - 1) % n) + n) % n);
            return DAILY_KINDS[i];
        }

        /// <summary>A target's kind (one from before kinds asks for shipments).</summary>
        public static DailyKind KindOf(DailyTarget t) => t.kind ?? DailyKind.shipments;

        /// <summary>Shipments a day the clients book across the company (orders, and most of their deliveries).</summary>
        public static double BookedShipments(IEnumerable<GameState> states)
        {
            double n = 0;
            foreach (var s in states)
                foreach (var c in s.contracts.active.ValuesInPlace)
                    if (c.status == ContractStatus.active) n += c.terms.outPerDay + c.terms.inPerDay * 0.8;
            return n;
        }

        /// <summary>What the clients under contract across the company pay in a day, as their offers stated it.</summary>
        public static double BookedValue(IEnumerable<GameState> states)
        {
            double v = 0;
            foreach (var s in states)
                foreach (var c in s.contracts.active.ValuesInPlace)
                    if (c.status == ContractStatus.active) v += ContractSystem.DailyValue(c.terms);
            return v;
        }

        /// <summary>The streak bonus on a reward: +25% a day, up to +100%.</summary>
        public static double StreakMultiplier(int streak) => 1 + DAILY.streakStep * Math.Min(Math.Max(0, streak), DAILY.streakCap);

        /// <summary>A day's target, set with `hoursLeft` of the day to go and `streak` days met before it; its kind follows the day.</summary>
        public static DailyTarget MakeDailyTarget(IEnumerable<GameState> states, int day, double hoursLeft, int streak, int best, DailyKind? kindArg = null)
        {
            var list = new List<GameState>(states);
            var kind = kindArg ?? DailyKindOf(day);
            double left = Math.Max(0, Math.Min(24, hoursLeft)) / 24;
            double least = Math.Ceiling(DAILY.min * left);
            double @base = Math.Max(least, JsMath.Round(BookedShipments(list) * DAILY.share * left));
            double reward = JsMath.Round((@base * DAILY.perShipment * KindReward(kind) * StreakMultiplier(streak)) / 50) * 50;
            if (kind == DailyKind.profit)
            {
                // the real books' margins are thinner (Config/Business): the target asks for a share they can make
                double share = list.Count > 0 && Business.On(list[0]) ? DAILY.realProfitShare : DAILY.profitShare;
                double net = Math.Max(250, JsMath.Round((BookedValue(list) * share * left) / 250) * 250);
                return new DailyTarget { day = day, kind = kind, shipments = 0, onTime = 0, net = net, reward = reward, streak = streak, best = best };
            }
            if (kind == DailyKind.punctual) return new DailyTarget { day = day, kind = kind, shipments = (int)Math.Max(least, JsMath.Round(@base * DAILY.punctualShare)), onTime = DAILY.punctualOnTime, reward = reward, streak = streak, best = best };
            if (kind == DailyKind.clean) return new DailyTarget { day = day, kind = kind, shipments = (int)Math.Max(least, JsMath.Round(@base * DAILY.punctualShare)), onTime = 0, penaltyShare = DAILY.cleanShare, reward = reward, streak = streak, best = best };
            if (kind == DailyKind.revenue)
            {
                double takings = Math.Max(500, JsMath.Round((BookedValue(list) * DAILY.revenueShare * left) / 250) * 250);
                return new DailyTarget { day = day, kind = kind, shipments = 0, onTime = 0, revenue = takings, reward = reward, streak = streak, best = best };
            }
            return new DailyTarget { day = day, kind = kind, shipments = (int)@base, onTime = DAILY.onTime, reward = reward, streak = streak, best = best };
        }

        /// <summary>What the company has done towards a day's target: shipments completed, how many were late, and the net result.</summary>
        public static DailyProgressInfo DailyProgress(IEnumerable<GameState> states, int day)
        {
            int shipments = 0, late = 0;
            double net = 0, revenue = 0, penalties = 0;
            foreach (var s in states)
            {
                if (s.day == day)
                {
                    shipments += s.metrics.completedToday;
                    late += s.metrics.lateToday;
                    net += s.economy.revenueToday - s.economy.costsToday - s.economy.penaltiesToday;
                    revenue += s.economy.revenueToday;
                    penalties += s.economy.penaltiesToday;
                    continue;
                }
                var rec = s.economy.days.FindFirst(d => d.day == day);
                if (rec != null)
                {
                    shipments += rec.shipments;
                    late += rec.late;
                    net += rec.revenue - rec.costs - rec.penalties;
                    revenue += rec.revenue;
                    penalties += rec.penalties;
                }
            }
            return new DailyProgressInfo { shipments = shipments, late = late, net = JsMath.Round(net), revenue = JsMath.Round(revenue), penalties = JsMath.Round(penalties) };
        }

        /// <summary>Was the target met: enough shipments with enough of them on time, or (a profit day) the net result.</summary>
        public static bool DailyMet(DailyTarget t, DailyProgressInfo p)
        {
            var kind = KindOf(t);
            if (kind == DailyKind.profit) return p.net >= (t.net ?? 0);
            if (kind == DailyKind.revenue) return p.revenue >= (t.revenue ?? 0);
            if (kind == DailyKind.clean) return p.shipments >= t.shipments && p.penalties <= (t.penaltyShare ?? DAILY.cleanShare) * p.revenue + 1e-9;
            return p.shipments >= t.shipments && (p.shipments - p.late) / (double)Math.Max(1, p.shipments) >= t.onTime - 1e-9;
        }

        /// <summary>A daily target from a save, or null when it does not read right.</summary>
        public static DailyTarget ReadDaily(JToken v)
        {
            if (!(v is JObject d)) return null;
            bool Num(string k) => d[k] != null && (d[k].Type == JTokenType.Integer || d[k].Type == JTokenType.Float) && Js.Finite((double)d[k]);
            foreach (var k in new[] { "day", "shipments", "onTime", "reward", "streak", "best" }) if (!Num(k)) return null;
            var o = new DailyTarget { day = (int)(double)d["day"], shipments = (int)(double)d["shipments"], onTime = (double)d["onTime"], reward = (double)d["reward"], streak = (int)(double)d["streak"], best = (int)(double)d["best"] };
            // a target from before kinds asks for shipments, as it did
            var kind = d["kind"];
            if (kind == null || kind.Type == JTokenType.Null) return o;
            if (kind.Type != JTokenType.String || !Enum.TryParse<DailyKind>((string)kind, out var k2) || !Enum.IsDefined(typeof(DailyKind), k2)) return null;
            o.kind = k2;
            if (k2 == DailyKind.profit)
            {
                if (!Num("net")) return null;
                o.net = (double)d["net"];
            }
            if (k2 == DailyKind.revenue)
            {
                if (!Num("revenue")) return null;
                o.revenue = (double)d["revenue"];
            }
            if (k2 == DailyKind.clean)
            {
                if (!Num("penaltyShare")) return null;
                o.penaltyShare = (double)d["penaltyShare"];
            }
            return o;
        }

        /// <summary>A daily target already read (the network's own record): kept if it reads right as JSON.</summary>
        public static DailyTarget ReadDaily(DailyTarget t) => t == null ? null : ReadDaily(JToken.FromObject(t, Newtonsoft.Json.JsonSerializer.Create(Json.Settings)));
    }
}
