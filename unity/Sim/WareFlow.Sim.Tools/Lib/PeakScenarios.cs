using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Tools
{
    /// <summary>A career or grown site with its network and the career check's player.</summary>
    public sealed class Run
    {
        public Network net;
        public Simulation home;
        public CareerPlayer player;
    }

    public sealed class Scenario
    {
        public string name;
        public double hours;
        public int[] seeds;
        public Func<int, Run> build;
        /// <summary>Staged events for one run, judged once a sim second before the tick.</summary>
        public Func<Action<Run, List<string>>> stager;
        /// <summary>Save and load at day 3's evening peak and run on beside the unbroken run.</summary>
        public bool reload;
    }

    /// <summary>
    /// The multi-day suite's scenarios (the original scripts/lib/peakScenarios.ts), shared with the workload audit and
    /// the trace so all play the same sites, seeds and staged events. See Peaks for what each is.
    /// </summary>
    public static class PeakScenarios
    {
        public static readonly int[] SEEDS12 = { 20481, 7, 99, 1, 2, 3, 11, 42, 123, 555, 777, 2026 };
        public static readonly int[] SEEDS6 = Slice(SEEDS12, 6);

        public static int[] Slice(int[] a, int n)
        {
            var o = new int[Math.Min(n, a.Length)];
            Array.Copy(a, o, o.Length);
            return o;
        }

        public static Run CareerRun(int seed, bool unit, PlayerOptions opts)
        {
            var first = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed, unit = unit });
            var net = new Network(new List<GameState> { first });
            var home = net.Active;
            return new Run { net = net, home = home, player = new CareerPlayer(opts, home, net) };
        }

        /// <summary>Buy upgrades for a staged site with cash that is taken back afterwards (the site starts with what it had).</summary>
        public static void Equip(Run run, IEnumerable<UpgradeId> ups)
        {
            var s = run.home.state;
            double cash = s.economy.cash;
            var cmd = run.player.CommandsFor(run.home);
            foreach (var u in ups)
            {
                s.economy.cash += 100000;
                var r = cmd.PurchaseUpgrade(u);
                if (!r.ok) throw new InvalidOperationException($"{u} not bought: {r.message}");
            }
            s.economy.cash = cash;
            run.net.Spread(s);
        }

        public static IEnumerable<UpgradeId> Repeat(UpgradeId id, int n)
        {
            for (int i = 0; i < n; i++) yield return id;
        }

        public static Run RegionalRun(int seed, PlayerOptions opts, int forklifts)
        {
            var bas = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed });
            var progress = Json.Parse<Progress>(Json.Stringify(bas.progress));
            progress.level = 4;
            var st = InitialState.CreateSiteState("regional", new SiteOpening { seed = seed, time = 0, tick = 0, day = 1, cash = 60000, reputation = 80, progress = progress });
            var net = new Network(new List<GameState> { st });
            var home = net.Active;
            var run = new Run { net = net, home = home, player = new CareerPlayer(opts, home, net) };
            int have = home.state.forklifts.Count;
            Equip(run, Repeat(UpgradeId.buyForklift, Math.Max(0, forklifts - have)));
            return run;
        }

        /// <summary>Once a sim second: the forklift breaking down at 18:00 (in or by a lane), and at 19:30 one that has just set its pallet down.</summary>
        public static Action<Run, List<string>> RegionalStage()
        {
            var carried = new Dictionary<string, string>();
            int doneAt18 = -1;
            int doneAt1930 = -1;
            return (run, staged) =>
            {
                var s = run.home.state;
                double h = Format.HourOf(s.time);
                SimContext Ctx() => SimContext.Make(s, run.home.effects, Balance.TICK);
                // as the game's own breakdown event picks: not one carrying a pallet or charging
                bool Ok(Forklift f) => f.brokenUntil <= s.time && !string.IsNullOrEmpty(f.driverId) && string.IsNullOrEmpty(f.carried) && f.status != ForkliftStatus.charging;
                if (h >= 18 && h < 18.5 && doneAt18 != s.day)
                {
                    var cand = s.forklifts.Values.Filter(x => Ok(x) && (x.locks.Count > 0 || !string.IsNullOrEmpty(x.waitingFor)));
                    cand.StableSort((a, b) => string.CompareOrdinal(a.id, b.id) < 0 ? -1 : 1);
                    var f = cand.At(0);
                    if (f != null)
                    {
                        doneAt18 = s.day;
                        string where = f.locks.At(0) ?? f.waitingFor;
                        EventSystem.BreakDown(Ctx(), f, 90);
                        staged.Add($"d{s.day} {Format.ClockString(s.time)} {f.id} broke down in or by {where}");
                    }
                }
                if (h >= 19.5 && h < 21 && doneAt1930 != s.day)
                {
                    foreach (var f in s.forklifts.Values)
                    {
                        carried.TryGetValue(f.id, out var was);
                        if (!string.IsNullOrEmpty(was) && Ok(f) && f.locks.Count > 0)
                        {
                            doneAt1930 = s.day;
                            EventSystem.BreakDown(Ctx(), f, 90);
                            staged.Add($"d{s.day} {Format.ClockString(s.time)} {f.id} broke down just after setting {was} down");
                            break;
                        }
                    }
                }
                foreach (var f in s.forklifts.ValuesInPlace) carried[f.id] = f.carried;
            };
        }

        public static readonly List<Scenario> SCENARIOS = new List<Scenario>
        {
            new Scenario { name = "grow", hours = 120, seeds = SEEDS12, build = seed => CareerRun(seed, true, new PlayerOptions { maxLoad = 0.85, decide = false, policy = PlayerPolicy.grow }) },
            new Scenario { name = "grow-reload", hours = 120, seeds = SEEDS6, reload = true, build = seed => CareerRun(seed, true, new PlayerOptions { maxLoad = 0.85, decide = false, policy = PlayerPolicy.grow }) },
            new Scenario
            {
                name = "grown",
                hours = 96,
                seeds = SEEDS6,
                build = seed =>
                {
                    var run = CareerRun(seed, false, new PlayerOptions { maxLoad = 0.95, decide = false, policy = PlayerPolicy.grow });
                    run.home.state.progress.level = 3;
                    Equip(run, new[] { UpgradeId.buyForklift, UpgradeId.buyForklift });
                    return run;
                },
            },
            new Scenario { name = "regional4", hours = 72, seeds = SEEDS6, build = seed => RegionalRun(seed, new PlayerOptions { maxLoad = 0.85, decide = false, policy = PlayerPolicy.grow, fixedFleet = true }, 4) },
            new Scenario
            {
                name = "regional10",
                hours = 72,
                seeds = SEEDS6,
                build = seed =>
                {
                    var run = RegionalRun(seed, new PlayerOptions { maxLoad = 0.9, decide = false, policy = PlayerPolicy.grow, fixedFleet = true }, 10);
                    var cmd = run.player.CommandsFor(run.home);
                    cmd.SetChargeThreshold(60);
                    cmd.SetAutoCrew(false);
                    cmd.SetStaffCount(ShiftId.day, FloorRole.@operator, 10);
                    cmd.SetStaffCount(ShiftId.evening, FloorRole.@operator, 10);
                    cmd.SetStaffCount(ShiftId.night, FloorRole.@operator, 7);
                    return run;
                },
                stager = RegionalStage,
            },
        };

        public static Scenario Find(string name) => SCENARIOS.Find(x => x.name == name);

        public static List<string> Names() => SCENARIOS.ConvertAll(x => x.name);
    }
}
