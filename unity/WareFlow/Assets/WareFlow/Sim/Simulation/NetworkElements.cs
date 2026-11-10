using System;
using System.Collections.Generic;
using System.Text;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim
{
    /// <summary>
    /// The company's long-term game, checked once a sim second like the goals (round 3, new game elements): the research
    /// project in hand finishing (tick slot 7), a league month closing with its prizes and, every third month, the trade
    /// awards (slot 13), and a challenge's stars and its end (slot 19). Each is told through the site on screen. None of
    /// them writes anything until it has something to keep: a project started, a month of the career closed, a challenge
    /// begun.
    /// </summary>
    public sealed partial class Network
    {
        /// <summary>Told when a challenge earns a star or ends, with its id, its stars so far and its best figure (the game keeps the best on this computer).</summary>
        public static Action<string, int, double> onChallenge;

        /// <summary>The checks of the new elements, on tick slots of their own (Tick).</summary>
        void CheckElements(long t)
        {
            if (t == 7) CheckResearch();
            else if (t == 13) CheckLeague();
            else if (t == 19) CheckChallenge();
            // round 5: the sites' audits and certificates (NetworkFeatures)
            else if (t == 21) CheckAccreditation();
        }

        /// <summary>The research project in hand is finished once its hours are up: its effect starts at every site, and the player hears.</summary>
        public void CheckResearch()
        {
            var lead = Active.state;
            if (lead.gameOver) return;
            var d = ResearchSystem.FinishDue(progress, lead.time);
            if (d == null) return;
            var ctx = LeadContext();
            string next = ResearchSystem.Open(progress) > 0 ? " The Company tab has the next projects." : "";
            Helpers.Notify(ctx, NotificationSeverity.success, $"Research complete: {d.title}", $"{d.effect} At every site, from now on.{next}", null, true, NotificationLink.company);
            ctx.fx.Add(new SoundEffect { id = SoundId.success });
        }

        /// <summary>
        /// A month of the career is over: the company and its four rivals are scored (League.Score), the places paid
        /// (League prizes), a win kept as a trophy, and after every third month the trade's awards given out. Not in a
        /// challenge career, not during the guided shift. A career from before the league closes the month just ended
        /// first, from its day records.
        /// </summary>
        public void CheckLeague()
        {
            var lead = Active.state;
            if (lead.gameOver || lead.tutorial.active || progress.challenge != null) return;
            int last = League.MonthOf(lead.day) - 1;
            if (last < 0) return;
            if (progress.league != null && progress.league.closed >= last) return;
            int division = LeagueSystem.DivisionNow(progress, last);
            var lg = progress.league ??= new LeagueState();
            var states = States;
            int seed = LeagueSystem.SeedOf(states);
            var div = League.DIVISIONS[division];
            var company = LeagueSystem.CompanyMonth(states, last);
            bool ranked = LeagueSystem.Ranked(company);
            var rows = LeagueSystem.Table(seed, division, last, 1, company, LeagueSystem.COMPANY);
            int place = LeagueSystem.PlaceOf(rows, ranked);
            double prize = place >= 1 && place <= div.prizes.Length ? div.prizes[place - 1] : 0;
            lg.months.Add(new LeagueMonth { month = last, division = division, rows = rows, place = place, prize = prize });
            if (lg.months.Count > League.KEEP_MONTHS) lg.months.RemoveRange(0, lg.months.Count - League.KEEP_MONTHS);
            lg.closed = last;
            // the coming month is played in the division of the network level now (a level-up is a promotion)
            int next = League.DivisionOf(progress.level);
            bool promoted = next > division;
            lg.division = next;
            var ctx = LeadContext();
            string month = League.MonthName(last);
            if (prize > 0)
            {
                lead.economy.cash += prize;
                Helpers.AddLedger(ctx, LedgerKind.revenue, prize, $"{LeagueSystem.PRIZE}{div.name}, {month}, {LeagueSystem.Ordinal(place)}");
            }
            if (place == 1) lg.trophies.Add(new Trophy { kind = "league", title = $"{div.name}, {month}", month = last, day = lead.day, prize = prize });
            var you = rows.Find(r => r.you == true);
            var top = rows.Find(r => r.you != true);
            string figures = $"{Js.S(you.score)} points: {Js.S(JsMath.Round(company.OnTimeShare * 100))}% on time, reputation {Js.S(Math.Floor(company.reputation))}, {(company.accidents == 0 ? "no accidents" : company.accidents == 1 ? "1 accident" : $"{company.accidents} accidents")}.";
            if (ranked)
            {
                string other = place == 1 ? $" {top.name} came 2nd on {Js.S(top.score)}." : $" {rows[0].name} won on {Js.S(rows[0].score)}.";
                Helpers.Notify(
                    ctx,
                    place == 1 ? NotificationSeverity.success : NotificationSeverity.info,
                    $"{month} league: {LeagueSystem.Ordinal(place)} of {rows.Count}",
                    $"{div.name}: {figures}{other}{(prize > 0 ? $" Prize {Format.FmtMoney(prize, true)}." : "")}",
                    null,
                    true,
                    NotificationLink.company);
            }
            else
                Helpers.Notify(ctx, NotificationSeverity.info, $"{month} league: not ranked", $"{div.name}: fewer than {League.MIN_SHIPMENTS} shipments this month, so the company was not ranked. {rows[0].name} won on {Js.S(rows[0].score)}.", null, false, NotificationLink.company);
            if (promoted) Helpers.Notify(ctx, NotificationSeverity.success, $"Promoted to the {League.DIVISIONS[next].name}", $"From {League.MonthName(last + 1)} the company is ranked against {string.Join(", ", System.Array.ConvertAll(League.DIVISIONS[next].rivals, r => r.name))}: bigger firms, bigger prizes.", null, false, NotificationLink.company);
            if (place == 1) ctx.fx.Add(new SoundEffect { id = SoundId.success });
            if (League.QuarterEnds(last)) GiveAwards(ctx, lg, seed, last, div);
            if (prize > 0 || League.QuarterEnds(last)) Settle();
        }

        /// <summary>The trade's awards for the quarter just ended: each the company wins pays the division's award and is kept as a trophy.</summary>
        void GiveAwards(SimContext ctx, LeagueState lg, int seed, int last, DivisionDef div)
        {
            var results = LeagueSystem.Awards(seed, lg, last, LeagueSystem.COMPANY);
            if (results == null) return;
            var lead = Active.state;
            string quarter = League.QuarterName(last);
            var text = new StringBuilder();
            int won = 0;
            foreach (var r in results)
            {
                if (text.Length > 0) text.Append(' ');
                text.Append($"{r.award.title}: {(r.you ? "you" : r.winner)} ({r.figure}).");
                if (!r.you) continue;
                won++;
                lead.economy.cash += div.award;
                Helpers.AddLedger(ctx, LedgerKind.revenue, div.award, $"{LeagueSystem.PRIZE}{r.award.title}, {quarter}");
                lg.trophies.Add(new Trophy { kind = r.award.id, title = $"{r.award.title}, {quarter}", month = last, day = lead.day, prize = div.award });
            }
            string head = won == 0 ? "no award for the company this time" : won == 1 ? $"one award, {Format.FmtMoney(div.award, true)}" : $"{won} awards, {Format.FmtMoney(div.award * won, true)}";
            Helpers.Notify(ctx, won > 0 ? NotificationSeverity.success : NotificationSeverity.info, $"Trade awards, {quarter}: {head}", text.ToString(), null, true, NotificationLink.company);
            if (won > 0) ctx.fx.Add(new SoundEffect { id = SoundId.success });
        }

        /// <summary>
        /// A challenge career: its measure checked, a star told as it is earned (stars are never taken back), and the
        /// challenge over when its time is up, every star is earned or the company has gone under. Play goes on after it.
        /// </summary>
        public void CheckChallenge()
        {
            var run = progress.challenge;
            if (run == null || run.over) return;
            var d = Challenges.ById(run.id);
            var lead = Active.state;
            if (d == null)
            {
                run.over = true;
                return;
            }
            double v = ChallengeSystem.Measure(d, run, States);
            if (v > run.best) run.best = v;
            int stars = Challenges.StarsFor(d, run.best);
            var ctx = LeadContext();
            if (stars > run.stars)
            {
                run.stars = stars;
                string next = stars < d.stars.Length ? $" Next: {Challenges.Target(d, d.stars[stars])}." : "";
                Helpers.Notify(ctx, NotificationSeverity.success, $"{d.title}: {stars} star{(stars == 1 ? "" : "s")}", $"{Challenges.Cap(Challenges.Value(d, run.best))} reached.{next}", null, true, NotificationLink.company);
                ctx.fx.Add(new SoundEffect { id = SoundId.success });
                onChallenge?.Invoke(run.id, run.stars, run.best);
            }
            bool timeUp = lead.time >= run.endsAt;
            if (!timeUp && run.stars < d.stars.Length && !lead.gameOver) return;
            run.over = true;
            string how = run.stars == d.stars.Length ? "Every star earned" : timeUp ? "Time is up" : "The company has gone under";
            Helpers.Notify(
                ctx,
                run.stars > 0 ? NotificationSeverity.success : NotificationSeverity.info,
                $"{d.title} is over: {run.stars} of {d.stars.Length} stars",
                $"{how}, with {Challenges.Value(d, run.best)} at best. The title screen keeps your best result; play on here as long as you like.",
                null,
                true,
                NotificationLink.company);
            onChallenge?.Invoke(run.id, run.stars, run.best);
        }
    }
}
