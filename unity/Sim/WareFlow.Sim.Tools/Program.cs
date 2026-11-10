using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// The headless simulation tools (the original scripts/*.ts) as commands of one console app:
    ///
    ///   wareflow-sim acceptance                     the opening's acceptance test (scripts/acceptance.ts)
    ///   wareflow-sim soak [minutes] [upgrades] ... [--gate]  long-run stability on autopilot (scripts/soak.ts); --gate: pass or fail
    ///   wareflow-sim career [hours] [seed] ...      the career check's player (scripts/career.ts)
    ///   wareflow-sim peaks [scenarios] [--baseline=<file>] ...  the multi-day suite and its gates (scripts/peaks.ts)
    ///   wareflow-sim workload [scenarios] ...       the workload audit (scripts/workload-audit.ts)
    ///   wareflow-sim door-queue &lt;audit.json&gt; ...    the door-queue calibration (scripts/door-queue.ts)
    ///   wareflow-sim traffic [scenario] [seeds] [minutes] ...  the forklift traffic check (scripts/traffic.ts)
    ///   wareflow-sim trace &lt;opening&gt; &lt;seed&gt; ...      state fingerprints against the TypeScript game's (Dump/trace-dump.ts)
    ///
    /// Arguments are the originals': positional ones in order, flags as `--name=value`. Each command prints what the
    /// original prints, and exits 1 where the original sets a failing exit code; `soak --gate` (the port's own) adds its
    /// lines after the original's and exits 1 when the run fails it.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Console.OutputEncoding = new UTF8Encoding(false);
            if (args.Length == 0 || args[0] == "help" || args[0] == "--help" || args[0] == "-h")
            {
                Console.WriteLine(Usage);
                return args.Length == 0 ? 1 : 0;
            }
            var rest = new Args(args.Skip(1).ToArray());
            try
            {
                switch (args[0])
                {
                    case "acceptance": return Acceptance.Run(rest);
                    case "soak": return Soak.Run(rest);
                    case "career": return Career.Run(rest);
                    case "peaks": return Peaks.Run(rest);
                    case "workload": return WorkloadAudit.Run(rest);
                    case "door-queue": return DoorQueue.Run(rest);
                    case "traffic": return Traffic.Run(rest);
                    case "trace": return Trace.Run(rest);
                    case "challenge": return Challenge.Run(rest);
                    default:
                        Console.Error.WriteLine($"no command {args[0]}\n\n{Usage}");
                        return 1;
                }
            }
            catch (ArgumentException e)
            {
                // a usage error, as the originals throw them: the message, no stack
                Console.Error.WriteLine($"Error: {e.Message}");
                return 1;
            }
        }

        const string Usage = @"wareflow-sim <command> [arguments]   (the original scripts/*.ts, headless, on the C# simulation)

  acceptance                                              the opening's acceptance test: pass or fail
  soak [simMinutes=60] [upgrades=a,b] [seed] [storage] [level] [--gate] [--max-growth-mb=N]
       autopilot only, events auto-resolved; --gate: exit 1 on stuck work, invariant violations, game over
       or (with --max-growth-mb) the live managed heap growing more than N MB
  career [gameHours=48] [seed=20481] [maxLoad=0.85] [reportEvery=4] [unit|classic] [decide|defaults]
         [grow|save|expand|hybrid] [network] [--player=forecast] [--save=<file>] [--trace=<d>:<h>-<d>:<h>]
  peaks [scenarios=all] [--seeds=N] [--hours=H] [--par=8] [--json=<file>] [--baseline=<file>]
        [--baseline-out=<file> --label=<text>] [--reintroduce=v1.10-admission] [--player=...]
  peaks replay <scenario> <seed> [--hours=H] [--save=<file>] [--trucks=1] [--moves=1] [--classic=1]
  peaks save <scenario> <seed> <day> <hour> <file> [--busy=N]
  workload [scenario,...|all] [--seeds=N] [--hours=H] [--par=8] [--json=<file>] [--player=forecast]
  door-queue <audit.json> [--fit] [--loss=mae] [--marks=a,b] [--sweep] [--csv=<file>]
  traffic [scenario|all|staged|everything] [seeds=6] [simMinutes=60] [verbose] [diag] [--json=<file>]
  trace <classic|unit|site:<id>|peaks:<scenario>> <seed> [--ticks=259200] [--every=30] [--from=0]
        [--out=<file>] [--against=<ts.json>] [--state-at=T --state-out=<file>]
  trace diff <ts-state.json> <cs-state.json>
  challenge [id|all] [--seeds=N] [--player=idle|grow|both] [--par=8]   each challenge played out, its measure and stars";
    }

    /// <summary>The original scripts' arguments: positional ones in order, and `--name=value` flags.</summary>
    public sealed class Args
    {
        public readonly string[] all;
        public readonly List<string> positional;

        public Args(string[] all)
        {
            this.all = all;
            positional = all.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        }

        /// <summary>`argv.find((a) => a.startsWith('--name='))?.slice(...)`: null when absent.</summary>
        public string Flag(string name)
        {
            string p = "--" + name + "=";
            foreach (var a in all) if (a.StartsWith(p, StringComparison.Ordinal)) return a.Substring(p.Length);
            return null;
        }

        public bool Has(string word) => all.Contains(word);

        public string Pos(int i) => i < positional.Count ? positional[i] : null;

        /// <summary>`Number(x)` as the scripts read their arguments (NaN for text that is not a number).</summary>
        public static double Number(string x)
        {
            if (x == null) return double.NaN;
            var t = x.Trim();
            if (t.Length == 0) return 0;
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN;
        }

        /// <summary>`Number(x || fallback)`: an empty or missing argument takes the fallback.</summary>
        public static double NumberOr(string x, double fallback) => string.IsNullOrEmpty(x) ? fallback : Number(x);

        /// <summary>`Number(x ?? fallback)`: only a missing argument takes the fallback.</summary>
        public static double NumberOrMissing(string x, double fallback) => x == null ? fallback : Number(x);
    }
}
