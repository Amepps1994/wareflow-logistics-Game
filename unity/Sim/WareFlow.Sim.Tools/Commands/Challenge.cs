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
    ///   challenge [id|all] [--seeds=N | --seed=S] [--player=idle|grow|both|grow7|all] [--par=8] [--trace=1]
    ///
    /// Round 7: "grow7" is the career check's player with round 7's choices made as well (Round7Player); "all" plays idle,
    /// grow and grow7. "both" (the default) is idle and grow, as before.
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
            /// <summary>The round 7 player's choices (Round7Player), for the calibration; null for the other players.</summary>
            public string round7;
        }

        public static Result Play(ChallengeDef d, int seed, bool grow) => Play(d, seed, grow, false);

        /// <summary>`--trace`: a line every game hour of each run (cash, reputation, trucks in the yard, open orders), for a run that goes wrong.</summary>
        public static bool trace;

        public static Result Play(ChallengeDef d, int seed, bool grow, bool round7)
        {
            var s = ChallengeSystem.Create(d, seed);
            var net = new Network(new List<GameState> { s });
            var home = net.Active;
            var player = grow ? new CareerPlayer(new PlayerOptions { maxLoad = 0.85, decide = true, policy = PlayerPolicy.grow }, home, net) : null;
            var r7 = round7 ? new Round7Player(net) : null;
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
                r7?.Act(i);
                if (trace && i % (60 * 60 * 6) == 0)
                {
                    var st = net.Active.state;
                    int yard = st.trucks.Values.Count(t => t.checkedIn && t.status != TruckStatus.leaving && t.status != TruckStatus.inTransit);
                    int waiting = st.trucks.Values.Count(t => t.status == TruckStatus.queued || t.status == TruckStatus.waitingAtGate);
                    int open = st.shipments.Values.Count(x => x.status != ShipmentStatus.delivered && x.status != ShipmentStatus.cancelled);
                    int late = st.shipments.Values.Count(x => WareFlow.Sim.UiModel.Describe.RunningLate(st, x));
                    Console.WriteLine($"trace {d.id} {(round7 ? "r7" : grow ? "grow" : "idle")} {seed} day {st.day} {Format.ClockString(st.time)}: cash {Math.Round(st.economy.cash)}, rep {Math.Round(st.reputation, 1)}, yard {yard} (queued {waiting}), open {open} (late {late}), forklifts {st.forklifts.Count}, docks {st.docks.Count}, clients {st.contracts.active.Count}, back orders {st.shipments.Values.Count(x => x.backOrderOf != null)}, level deliveries {st.reorders?.booked ?? 0}");
                    if (Environment.GetEnvironmentVariable("WAREFLOW_TRACE_DOCKS") != null)
                        Console.WriteLine("  docks: " + string.Join(" ", st.docks.Values.Select(dk =>
                        {
                            var tk = dk.truckId != null ? st.trucks[dk.truckId] : null;
                            return $"{dk.number}{(dk.express == true ? "E" : "")}{(dk.side == DockSide.north ? "n" : "")}[{dk.mode}{(dk.status == DockStatus.offline ? ",off" : "")}]:{(tk == null ? "-" : $"{(tk.direction == TruckDirection.inbound ? "in" : "out")}/{tk.status}{(tk.waitCause != null ? "(" + tk.waitCause + ")" : "")}")}+q{dk.queue.Count}";
                        })) + $" | waiting: {string.Join(",", st.trucks.Values.Where(tk => tk.status == TruckStatus.queued || tk.status == TruckStatus.waitingAtGate).Select(tk => $"{(tk.direction == TruckDirection.inbound ? "in" : "out")}{(ExpressDoor.Urgent(st, tk) ? "!" : "")}{(tk.assignedDock != null ? "@" + st.docks[tk.assignedDock]?.number : "")}{(tk.waitCause != null ? "(" + tk.waitCause + ")" : "")}"))} | stock {Helpers.StockOnHand(st, Site.GetLayout(st))} units");
                }
                if (net.GameOver) break;
            }
            var run = net.progress.challenge;
            var lead = net.Active.state;
            return new Result
            {
                id = d.id, player = round7 ? (grow ? "grow7" : "idle7") : grow ? "grow" : "idle", seed = seed, best = Math.Max(run.best, peak), final = ChallengeSystem.Measure(d, run, net.States), stars = run.stars,
                gameOver = net.GameOver, cash = lead.economy.cash, reputation = lead.reputation, shipments = net.progress.shipmentsCompleted,
                round7 = r7 == null ? null : $"{r7.calls} later times, {r7.backOrders} clients on back orders, {r7.levels} reorder levels, {r7.doors} express door(s); back orders {net.States.Sum(x => x.shipments.Values.Count(o => o.backOrderOf != null))}, level deliveries {net.States.Sum(x => x.reorders?.booked ?? 0)} today",
                audit = d.audit == null ? null : string.Join(" | ", (net.progress.accreditation?.history ?? new List<AuditRecord>()).Select(h => $"{h.grade ?? "fail"} ({h.majors}M {h.minors}m, {h.onTime}/{h.sampled} on time): {string.Join("; ", h.findings)}")),
            };
        }

        public static int Run(Args a)
        {
            string which = a.Pos(0) ?? "all";
            int seeds = (int)Args.NumberOr(a.Flag("seeds"), 4);
            string who = a.Flag("player") ?? "both";
            int par = (int)Args.NumberOr(a.Flag("par"), 8);
            trace = a.Flag("trace") != null;
            var defs = which == "all" ? Challenges.ALL : Challenges.ALL.Where(c => c.id == which).ToList();
            if (defs.Count == 0)
            {
                Console.WriteLine($"No challenge {which}: {string.Join(", ", Challenges.ALL.Select(c => c.id))}");
                return 1;
            }
            int[] seedList = a.Flag("seed") != null ? new[] { (int)Args.NumberOr(a.Flag("seed"), 1) } : PeakScenarios.SEEDS12.Take(seeds).ToArray();
            var jobs = new List<(ChallengeDef d, int seed, bool grow, bool r7)>();
            foreach (var d in defs)
                foreach (int seed in seedList)
                {
                    if (who == "idle" || who == "both" || who == "all") jobs.Add((d, seed, false, false));
                    if (who == "grow" || who == "both" || who == "all") jobs.Add((d, seed, true, false));
                    if (who == "grow7" || who == "all") jobs.Add((d, seed, true, true));
                }
            var results = new Result[jobs.Count];
            var gate = new object();
            Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = par }, i =>
            {
                var r = results[i] = Play(jobs[i].d, jobs[i].seed, jobs[i].grow, jobs[i].r7);
                // each run as it ends, so a long calibration shows its progress
                lock (gate) Console.WriteLine($"run: {r.id} {r.player} seed {r.seed}: best {S(Math.Round(r.best))}, {r.stars} stars{(r.gameOver ? ", GAME OVER" : "")}");
            });
            foreach (var d in defs)
            {
                Console.WriteLine($"{d.id} ({d.measure}, stars at {string.Join(" / ", d.stars.Select(S))}, {d.days} days):");
                foreach (var p in new[] { "idle", "grow", "grow7" })
                {
                    var rs = results.Where(r => r.id == d.id && r.player == p).ToList();
                    if (rs.Count == 0) continue;
                    foreach (var r in rs)
                    {
                        Console.WriteLine($"  {p} seed {r.seed}: best {S(Math.Round(r.best))} (end {S(Math.Round(r.final))}), {r.stars} stars{(r.gameOver ? ", GAME OVER" : "")}; cash {S(Math.Round(r.cash))}, reputation {S(Math.Round(r.reputation, 1))}, {r.shipments} shipments");
                        if (r.audit != null) Console.WriteLine($"    audit: {r.audit}");
                        if (r.round7 != null) Console.WriteLine($"    round 7: {r.round7}");
                    }
                    var sorted = rs.Select(r => r.best).OrderBy(x => x).ToList();
                    Console.WriteLine($"  {p}: median best {S(Math.Round(sorted[sorted.Count / 2]))}, min {S(Math.Round(sorted[0]))}, max {S(Math.Round(sorted[sorted.Count - 1]))}, stars {string.Join(",", rs.Select(r => r.stars))}");
                }
            }
            return 0;
        }
    }
}
