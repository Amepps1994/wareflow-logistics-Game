using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// Challenge calibration (round 3, new game elements): each challenge (Config/Challenges) played to its end by two
    /// headless players, the autopilot alone ("idle": every card left to its default, nothing bought, no client signed) and
    /// the career check's player ("grow": it signs clients, buys upgrades and answers the cards), with the measure, the
    /// stars and the money at the end. One star should come to a career that runs itself, three to a very good one.
    ///
    ///   challenge [id|all] [--seeds=N] [--player=idle|grow|both] [--par=8]
    /// </summary>
    public static class Challenge
    {
        static string S(double x) => Js.S(x);

        public sealed class Result
        {
            public string id;
            public string player;
            public int seed;
            public double best;
            public double final;
            public int stars;
            public bool gameOver;
            public double cash;
            public double reputation;
            public int shipments;
            /// <summary>A challenge with an audit (round 5): each audit's grade and findings, for the calibration.</summary>
            public string audit;
        }

        public static Result Play(ChallengeDef d, int seed, bool grow)
        {
            var s = ChallengeSystem.Create(d, seed);
            var net = new Network(new List<GameState> { s });
            var home = net.Active;
            var player = grow ? new CareerPlayer(new PlayerOptions { maxLoad = 0.85, decide = true, policy = PlayerPolicy.grow }, home, net) : null;
            long ticks = (long)Math.Round((s.progress.challenge.endsAt - s.time) / Balance.TICK) + 60;
            double peak = double.NegativeInfinity;
            for (long i = 0; i < ticks; i++)
            {
                net.Tick();
                // the measure's best over the whole run (the challenge itself stops looking once every star is earned)
                if (i % 30 == 0) peak = Math.Max(peak, ChallengeSystem.Measure(d, net.progress.challenge, net.States));
                if (i % 60 == 0) net.DrainEffects();
                if (player != null)
                {
                    player.HandleEvents();
                    player.CheckAfford();
                    player.Decide((int)i);
                }
                if (net.GameOver) break;
            }
            var run = net.progress.challenge;
            var lead = net.Active.state;
            return new Result
            {
                id = d.id, player = grow ? "grow" : "idle", seed = seed, best = Math.Max(run.best, peak), final = ChallengeSystem.Measure(d, run, net.States), stars = run.stars,
                gameOver = net.GameOver, cash = lead.economy.cash, reputation = lead.reputation, shipments = net.progress.shipmentsCompleted,
                audit = d.audit == null ? null : string.Join(" | ", (net.progress.accreditation?.history ?? new List<AuditRecord>()).Select(h => $"{h.grade ?? "fail"} ({h.majors}M {h.minors}m, {h.onTime}/{h.sampled} on time): {string.Join("; ", h.findings)}")),
            };
        }

        public static int Run(Args a)
        {
            string which = a.Pos(0) ?? "all";
            int seeds = (int)Args.NumberOr(a.Flag("seeds"), 4);
            string who = a.Flag("player") ?? "both";
            int par = (int)Args.NumberOr(a.Flag("par"), 8);
            var defs = which == "all" ? Challenges.ALL : Challenges.ALL.Where(c => c.id == which).ToList();
            if (defs.Count == 0)
            {
                Console.WriteLine($"No challenge {which}: {string.Join(", ", Challenges.ALL.Select(c => c.id))}");
                return 1;
            }
            int[] seedList = PeakScenarios.SEEDS12.Take(seeds).ToArray();
            var jobs = new List<(ChallengeDef d, int seed, bool grow)>();
            foreach (var d in defs)
                foreach (int seed in seedList)
                {
                    if (who != "grow") jobs.Add((d, seed, false));
                    if (who != "idle") jobs.Add((d, seed, true));
                }
            var results = new Result[jobs.Count];
            var gate = new object();
            Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = par }, i =>
            {
                var r = results[i] = Play(jobs[i].d, jobs[i].seed, jobs[i].grow);
                // each run as it ends, so a long calibration shows its progress
                lock (gate) Console.WriteLine($"run: {r.id} {r.player} seed {r.seed}: best {S(Math.Round(r.best))}, {r.stars} stars{(r.gameOver ? ", GAME OVER" : "")}");
            });
            foreach (var d in defs)
            {
                Console.WriteLine($"{d.id} ({d.measure}, stars at {string.Join(" / ", d.stars.Select(S))}, {d.days} days):");
                foreach (var p in new[] { "idle", "grow" })
                {
                    var rs = results.Where(r => r.id == d.id && r.player == p).ToList();
                    if (rs.Count == 0) continue;
                    foreach (var r in rs)
                    {
                        Console.WriteLine($"  {p} seed {r.seed}: best {S(Math.Round(r.best))} (end {S(Math.Round(r.final))}), {r.stars} stars{(r.gameOver ? ", GAME OVER" : "")}; cash {S(Math.Round(r.cash))}, reputation {S(Math.Round(r.reputation, 1))}, {r.shipments} shipments");
                        if (r.audit != null) Console.WriteLine($"    audit: {r.audit}");
                    }
                    var sorted = rs.Select(r => r.best).OrderBy(x => x).ToList();
                    Console.WriteLine($"  {p}: median best {S(Math.Round(sorted[sorted.Count / 2]))}, min {S(Math.Round(sorted[0]))}, max {S(Math.Round(sorted[sorted.Count - 1]))}, stars {string.Join(",", rs.Select(r => r.stars))}");
                }
            }
            return 0;
        }
    }
}
