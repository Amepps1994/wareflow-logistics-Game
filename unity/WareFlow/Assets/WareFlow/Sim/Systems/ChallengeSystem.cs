using System;
using System.Collections.Generic;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Challenge careers (Config/Challenges): setting one up as its first morning, measuring it, and its stars. The network
    /// checks it once a sim second (Network.CheckChallenge); everything else plays as in any career.
    /// </summary>
    public static class ChallengeSystem
    {
        /// <summary>
        /// The challenge's site at 08:00 on its first day, as a site opened then would be, with the company's cash,
        /// reputation and level as the challenge sets them and the upgrades it has (bought with money that is taken back).
        /// The opening cost of a later site is not charged: the challenge starts with the site already the company's.
        /// </summary>
        public static GameState Create(ChallengeDef d, int seed)
        {
            double time = (d.day - 1) * DAY_SIM_SECONDS;
            var site = Sites.SiteDef(d.site);
            var progress = new Progress
            {
                level = d.level,
                xp = Levels.LevelXp(d.level),
                xpCurve = Levels.XP_CURVE.version,
                shipmentsCompleted = 0,
                goals = new List<string>(),
                devToolsUsed = false,
                difficulty = d.difficulty != null && d.difficulty != Difficulty.standard ? d.difficulty : null,
            };
            var s = InitialState.CreateSiteState(d.site, new SiteOpening
            {
                seed = seed,
                time = time,
                tick = (long)JsMath.Round(time / TICK),
                day = d.day,
                cash = d.cash + site.openCost,
                reputation = d.reputation,
                progress = progress,
            });
            // the site is the company's already: no opening cost in its books
            s.economy.ledger.RemoveAll(e => e.kind == LedgerKind.purchase && e.label == $"Opened {site.@short}");
            if (d.upgrades.Length > 0)
            {
                double cash = s.economy.cash;
                var sim = new Simulation(s);
                var cmd = new GameCommands(sim);
                foreach (var u in d.upgrades)
                {
                    s.economy.cash += 100000;
                    cmd.PurchaseUpgrade(u);
                }
                s.economy.cash = cash;
                s.economy.ledger.RemoveAll(e => e.kind == LedgerKind.purchase);
            }
            progress.challenge = new ChallengeRun
            {
                id = d.id,
                startedAt = time,
                startDay = d.day,
                endsAt = time + d.days * DAY_SIM_SECONDS,
                startCash = s.economy.cash,
                best = d.measure == ChallengeMeasure.reputation ? s.reputation : 0,
                stars = 0,
                over = false,
            };
            // round 5: certificates held, an audit booked, a specialist client signed (ChallengeFeatures)
            ChallengeFeatures.Prepare(s, d);
            // round 7: a busier express share, or storage part empty (ChallengeFeatures7)
            ChallengeFeatures7.Prepare(s, d);
            // round 8: spot work on, or the racks full (ChallengeFeatures8)
            ChallengeFeatures8.Prepare(s, d);
            // the briefing in the bell, as the first notice of the career (the Company tab and the Overview keep it in view)
            var ctx = SimContext.Make(s, new List<SimEffect>(), TICK);
            Helpers.Notify(ctx, NotificationSeverity.info, $"Challenge: {d.title}", $"{d.briefing} Stars at {Challenges.StarsText(d)}, by day {Format.DayOf(progress.challenge.endsAt)} at {Format.ClockString(progress.challenge.endsAt)}.", null, false, NotificationLink.company);
            return s;
        }

        /// <summary>
        /// The challenge's measure now: reputation; shipments on time since it began; or its operating profit since it
        /// began, every site together: revenue less running costs, wages, fees and penalties, day by day (the day records
        /// and today's figures), so a purchase is an investment and a forklift sold back is not a profit.
        /// </summary>
        public static double Measure(ChallengeDef d, ChallengeRun run, IList<GameState> states)
        {
            if (states.Count == 0) return 0;
            switch (d.measure)
            {
                case ChallengeMeasure.reputation:
                    return states[0].reputation;
                case ChallengeMeasure.grade:
                    return ChallengeFeatures.Grade(d, run, states);
                case ChallengeMeasure.profit:
                {
                    double net = 0;
                    foreach (var s in states)
                    {
                        foreach (var r in s.economy.days)
                            if (r.day >= run.startDay) net += r.revenue - r.costs - r.penalties;
                        if (s.day >= run.startDay) net += s.economy.revenueToday - s.economy.costsToday - s.economy.penaltiesToday;
                    }
                    return JsMath.Round(net);
                }
                default:
                {
                    int n = 0;
                    foreach (var s in states)
                    {
                        foreach (var r in s.economy.days)
                            if (r.day >= run.startDay) n += Math.Max(0, r.shipments - r.late);
                        if (s.day >= run.startDay) n += Math.Max(0, s.metrics.completedToday - s.metrics.lateToday);
                    }
                    return n;
                }
            }
        }

        /// <summary>The game hours left before the challenge's time is up (0 once it is).</summary>
        public static double HoursLeft(ChallengeRun run, double now) => Math.Max(0, (run.endsAt - now) / (60 * SIM_SECONDS_PER_GAME_MINUTE));
    }
}
