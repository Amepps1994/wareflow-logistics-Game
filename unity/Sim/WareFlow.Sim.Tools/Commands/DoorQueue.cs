using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// Door-queue calibration (the original scripts/door-queue.ts): how well does a door model predict the wait for a
    /// door in the rush? Reads a workload audit (`workload all --seeds=12 --json=&lt;file&gt;`, from this program or the
    /// original) and, for every site's morning and afternoon rush from day 2 on, compares each direction's measured wait
    /// with what the models predicted at the start of that rush: `v1.13` (the forecast's doors figure), `fluid` (a
    /// burst-aware fluid queue, option A) and `mgc` (the forecast's door queue, DockQueue: M/G/c, option B). Training
    /// seeds are the suite's first six, the held-out ones the other six.
    ///
    ///   door-queue &lt;audit.json&gt; [--fit] [--loss=mae] [--marks=a,b] [--sweep] [--csv=&lt;file&gt;]
    /// </summary>
    public static class DoorQueue
    {
        const double MIN = Balance.SIM_SECONDS_PER_GAME_MINUTE;
        /// <summary>A rush whose trucks of one direction waited this long on average is one where the doors hold the site up.</summary>
        const double MATERIAL = 5;
        static readonly QueueDirection[] DIRS = { QueueDirection.inbound, QueueDirection.outbound };

        sealed class Obs
        {
            public double trucks, wait, maxQueue, road;
            public List<double> waits;
        }

        /// <summary>One rush (morning or afternoon) at one site on one day, with what was predicted at its start.</summary>
        sealed class Window
        {
            public string scenario;
            public int seed;
            public string site;
            public int day;
            public string rush;
            public bool train;
            public JObject extra;
            public Dictionary<QueueDirection, Obs> obs;
            public double lateWindow;
            public double lateDay;
        }

        sealed class Pair
        {
            public Window w;
            public QueueDirection dir;
            public double obs;
            public double pred;
        }

        static double R1(double x) => JsMath.Round(x * 10) / 10;

        static double R2(double x) => JsMath.Round(x * 100) / 100;

        static double Mean(IEnumerable<double> xs0)
        {
            var xs = xs0.ToList();
            if (xs.Count == 0) return 0;
            double a = 0;
            foreach (var x in xs) a += x;
            return a / xs.Count;
        }

        static double N(JToken t) => t == null || t.Type == JTokenType.Null ? 0 : (double)t;

        static HashSet<int> TRAIN = new HashSet<int>(PeakScenarios.Slice(PeakScenarios.SEEDS12, 6));

        static List<Window> Windows(JToken audit)
        {
            var o = new List<Window>();
            foreach (var r in (JArray)audit["results"])
            {
                foreach (var site in (JArray)r["sites"])
                {
                    var byDay = new List<(int day, List<JToken> rows)>();
                    foreach (var row in (JArray)site["rows"])
                    {
                        int d = (int)N(row["day"]);
                        if (d < 2) continue;
                        int k = byDay.FindIndex(x => x.day == d);
                        if (k < 0)
                        {
                            byDay.Add((d, new List<JToken>()));
                            k = byDay.Count - 1;
                        }
                        byDay[k].rows.Add(row);
                    }
                    foreach (var (day, rows) in byDay)
                    {
                        double lateDay = rows.Sum(x => N(x["late"]));
                        foreach (var rush in new[] { "am", "pm" })
                        {
                            var span = rush == "am" ? new[] { 9, 10, 11 } : new[] { 14, 15, 16 };
                            var rr = rows.Where(x => span.Contains((int)N(x["hour"])) && x["doorQueue"] != null && x["doorQueue"].Type != JTokenType.Null).ToList();
                            if (rr.Count < 3) continue;
                            var extra = rr[0]["extra"] as JObject;
                            if (extra == null || extra["terms"] == null || extra["terms"].Type == JTokenType.Null || extra["doors"] == null || extra["doors"].Type == JTokenType.Null || N(extra["contracts"]) == 0) continue;
                            var obs = new Dictionary<QueueDirection, Obs>();
                            foreach (var dir in DIRS)
                            {
                                string dn = dir.ToString();
                                double trucks = rr.Sum(x => ((JArray)x["doorQueue"][dn]["arrivals"]).Sum(n => N(n)));
                                double waitSecs = rr.Sum(x => N(x["doorQueue"][dn]["waitSecs"]));
                                obs[dir] = new Obs
                                {
                                    trucks = trucks,
                                    wait = trucks != 0 ? waitSecs / trucks / MIN : 0,
                                    maxQueue = Js.Max(rr.Select(x => N(x["doorQueue"][dn]["maxQueue"]))),
                                    road = rr.Sum(x => N(x["doorQueue"][dn]["roadSecs"])) / MIN,
                                    waits = rr.SelectMany(x => ((JArray)x["doorQueue"][dn]["waits"]).Select(w => N(w) / MIN)).ToList(),
                                };
                            }
                            int seed = (int)N(r["seed"]);
                            o.Add(new Window { scenario = (string)r["scenario"], seed = seed, site = (string)site["site"], day = day, rush = rush, train = TRAIN.Contains(seed), extra = extra, obs = obs, lateWindow = rr.Sum(x => N(x["late"])), lateDay = lateDay });
                        }
                    }
                }
            }
            return o;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The models

        /// <summary>The doors and the streams as the forecast sees them, from the logged terms (the forecast's own code).</summary>
        static (DoorSet doors, DoorStream inbound, DoorStream outbound) Inputs(Window w, DoorQueueParams p = null)
        {
            p ??= DockQueue.DOOR_QUEUE;
            var d = w.extra["doors"];
            var terms = ((JArray)w.extra["terms"]).Select(t => new DoorTerms { inPerDay = N(t[0]), outPerDay = N(t[1]), pallets = new[] { (int)N(t[2]), (int)N(t[3]) } }).ToList();
            return DockQueue.DoorStreams(terms, new DoorCounts { conveyor = N(d["conveyor"]), inOnly = N(d["inOnly"]), outOnly = N(d["outOnly"]), both = N(d["both"]) }, p);
        }

        static double WaitOf(List<DirectionQueue> q, QueueDirection dir) => q.FindFirst(k => k.direction == dir)?.waitMinutes ?? 0;

        static Dictionary<QueueDirection, double> PredictMgc(Window w, DoorQueueParams p)
        {
            var x = Inputs(w, p);
            var q = DockQueue.DoorQueues(x.doors, x.inbound, x.outbound, p);
            return new Dictionary<QueueDirection, double> { [QueueDirection.inbound] = WaitOf(q, QueueDirection.inbound), [QueueDirection.outbound] = WaitOf(q, QueueDirection.outbound) };
        }

        /// <summary>Poisson 90th percentile (normal approximation with a continuity margin).</summary>
        static double P90(double m) => m <= 0 ? 0 : m + 1.2816 * Math.Sqrt(m) + 0.5;

        /// <summary>Option A: the rush in quarter hours, the backlog carried from one quarter to the next, a quarter's bunch on top.</summary>
        static Dictionary<QueueDirection, double> PredictFluid(Window w)
        {
            var x = Inputs(w);
            var o = new Dictionary<QueueDirection, double> { [QueueDirection.inbound] = 0, [QueueDirection.outbound] = 0 };
            bool pooled = x.doors.inOnly + x.doors.outOnly == 0;
            foreach (var dir in DIRS)
            {
                var st = dir == QueueDirection.inbound ? x.inbound : x.outbound;
                if (st.trucksPerHour <= 0) continue;
                double own = dir == QueueDirection.inbound ? x.doors.inOnly : x.doors.outOnly;
                double lambda = pooled ? x.inbound.trucksPerHour + x.outbound.trucksPerHour : st.trucksPerHour;
                double s = pooled ? (x.inbound.trucksPerHour * x.inbound.minutesPerTruck + x.outbound.trucksPerHour * x.outbound.minutesPerTruck) / Math.Max(1e-9, lambda) : st.minutesPerTruck;
                double c = pooled ? x.doors.both : own + x.doors.both * 0.5;
                if (c <= 0)
                {
                    o[dir] = 150;
                    continue;
                }
                double m = lambda / 4;
                double k = (c * 15) / s;
                double backlog = 0;
                double wait = 0;
                for (int q = 0; q < 10; q++)
                {
                    double ahead = backlog + Math.Max(0, P90(m) - k) / 2;
                    wait += (ahead * s) / c;
                    backlog = Math.Max(0, backlog + m - k);
                }
                o[dir] = Math.Min(150, wait / 10);
            }
            return o;
        }

        /// <summary>The v1.13 doors figure: one utilisation for the site (no direction, no queue).</summary>
        static double V113(Window w) => N(w.extra["forecast"]?["dims"]?["docks"]);

        // -------------------------------------------------------------------------------------------------------------
        // Measures

        static double Spearman(List<double> xs, List<double> ys)
        {
            double[] Rank(List<double> v)
            {
                var idx = v.Select((x, i) => (x, i)).ToList();
                idx.StableSort((a, b) => a.x - b.x);
                var r = new double[v.Count];
                for (int i = 0; i < idx.Count;)
                {
                    int j = i;
                    while (j + 1 < idx.Count && idx[j + 1].x == idx[i].x) j++;
                    for (int k = i; k <= j; k++) r[idx[k].i] = (i + j) / 2.0;
                    i = j + 1;
                }
                return r;
            }
            var rx = Rank(xs);
            var ry = Rank(ys);
            int n = xs.Count;
            double mx = 0, my = 0;
            for (int i = 0; i < n; i++)
            {
                mx += rx[i];
                my += ry[i];
            }
            mx /= n;
            my /= n;
            double sxy = 0, sxx = 0, syy = 0;
            for (int i = 0; i < n; i++)
            {
                sxy += (rx[i] - mx) * (ry[i] - my);
                sxx += JsMath.Pow(rx[i] - mx, 2);
                syy += JsMath.Pow(ry[i] - my, 2);
            }
            return sxx != 0 && syy != 0 ? sxy / Math.Sqrt(sxx * syy) : 0;
        }

        static List<Pair> Pairs(List<Window> ws, Func<Window, Dictionary<QueueDirection, double>> pred)
        {
            var o = new List<Pair>();
            foreach (var w in ws)
            {
                var p = pred(w);
                foreach (var dir in DIRS) if (w.obs[dir].trucks >= 2) o.Add(new Pair { w = w, dir = dir, obs = w.obs[dir].wait, pred = p[dir] });
            }
            return o;
        }

        static double P90Of(List<double> xs)
        {
            var a = xs.Sorted((x, y) => x - y);
            int k = Math.Max(0, (int)Math.Ceiling(0.9 * a.Count) - 1);
            return k < a.Count ? a[k] : 0;
        }

        static JObject Report(string label, List<Pair> ps, double medium, double high)
        {
            var xs = ps.Select(p => p.pred).ToList();
            var ys = ps.Select(p => p.obs).ToList();
            string Band(double x) => x >= high ? "high" : x >= medium ? "medium" : "low";
            var bands = new Dictionary<string, List<double>>();
            foreach (var p in ps)
            {
                string b = Band(p.pred);
                if (!bands.TryGetValue(b, out var l)) bands[b] = l = new List<double>();
                l.Add(p.obs);
            }
            var material = ps.Where(p => p.obs >= MATERIAL).ToList();
            int falseLow = material.Count(p => Band(p.pred) == "low");
            var quiet = ps.Where(p => p.obs < 2).ToList();
            int falseHigh = quiet.Count(p => Band(p.pred) == "high");
            var bandsJ = new JObject();
            foreach (var b in new[] { "low", "medium", "high" })
                bandsJ[b] = bands.TryGetValue(b, out var l) ? new JObject { ["n"] = l.Count, ["obsMean"] = R1(Mean(l)), ["obsP90"] = R1(P90Of(l)) } : new JObject { ["n"] = 0 };
            return new JObject
            {
                ["model"] = label,
                ["n"] = ps.Count,
                ["spearman"] = R2(Spearman(xs, ys)),
                ["maeMin"] = R1(Mean(ps.Select(p => Math.Abs(p.pred - p.obs)))),
                ["biasMin"] = R1(Mean(ps.Select(p => p.pred - p.obs))),
                ["bands"] = bandsJ,
                ["materialRushes"] = material.Count,
                ["falseLowOfMaterial"] = falseLow,
                ["falseLowPct"] = material.Count != 0 ? R1(((double)falseLow / material.Count) * 100) : 0,
                ["quietRushes"] = quiet.Count,
                ["falseHighOfQuiet"] = falseHigh,
            };
        }

        /// <summary>The v1.13 doors figure as a band: under the mark (85%) low, to 100% medium, past it high.</summary>
        static JObject ReportV113(List<Window> ws)
        {
            var ps = new List<Pair>();
            foreach (var w in ws) foreach (var dir in DIRS) if (w.obs[dir].trucks >= 2) ps.Add(new Pair { w = w, dir = dir, obs = w.obs[dir].wait, pred = V113(w) });
            return Report("v1.13 doors figure", ps, 0.85, 1);
        }

        static JObject ParamsJson(DoorQueueParams p) => new JObject
        {
            ["variability"] = p.variability,
            ["inScale"] = p.inScale,
            ["outScale"] = p.outScale,
            ["assignMinutes"] = p.assignMinutes,
            ["horizon"] = p.horizon,
            ["steadyUpTo"] = p.steadyUpTo,
            ["medium"] = p.medium,
            ["high"] = p.high,
        };

        public static int Run(Args a)
        {
            string file = a.Pos(0);
            if (file == null) throw new ArgumentException("usage: door-queue <audit.json>");
            string csvOut = a.Flag("csv");
            var audit = JsJson.Parse(File.ReadAllText(file));
            var all = Windows(audit);
            var train = all.Where(w => w.train).ToList();
            var held = all.Where(w => !w.train).ToList();
            Console.WriteLine($"rush windows: {all.Count} (training {train.Count}, held out {held.Count}); directions with 2+ trucks: {Pairs(all, _ => new Dictionary<QueueDirection, double> { [QueueDirection.inbound] = 0, [QueueDirection.outbound] = 0 }).Count}");

            // fit the variability factor, the door times and the assignment wait on the training seeds over a grid: least
            // squares (`--loss=mae` for least absolute error); the risk marks as configured
            var DQ = DockQueue.DOOR_QUEUE;
            var best = DQ;
            if (a.Has("--fit"))
            {
                Func<double, double> loss = a.Has("--loss=mae") ? e => Math.Abs(e) : e => e * e;
                var unit = DQ.Copy();
                unit.inScale = 1;
                unit.outScale = 1;
                var raw = train.Select(w => (w, x: Inputs(w, unit))).ToList();
                double bestErr = double.PositiveInfinity;
                for (double v = 0.2; v <= 1.6001; v += 0.1)
                    for (double o = 0.6; o <= 2.0001; o += 0.1)
                        for (double i = 0.6; i <= 1.8001; i += 0.1)
                            for (double asg = 0; asg <= 2.0001; asg += 0.25)
                            {
                                var p = DQ.Copy();
                                p.variability = R2(v);
                                p.outScale = R2(o);
                                p.inScale = R2(i);
                                p.assignMinutes = R2(asg);
                                double err = 0;
                                int n = 0;
                                foreach (var (w, x) in raw)
                                {
                                    var q = DockQueue.DoorQueues(x.doors, new DoorStream { trucksPerHour = x.inbound.trucksPerHour, minutesPerTruck = x.inbound.minutesPerTruck * p.inScale }, new DoorStream { trucksPerHour = x.outbound.trucksPerHour, minutesPerTruck = x.outbound.minutesPerTruck * p.outScale }, p);
                                    foreach (var dir in DIRS)
                                    {
                                        if (w.obs[dir].trucks < 2) continue;
                                        err += loss(WaitOf(q, dir) - w.obs[dir].wait);
                                        n++;
                                    }
                                }
                                if (err / n < bestErr)
                                {
                                    bestErr = err / n;
                                    best = p;
                                }
                            }
                Console.WriteLine($"fitted variability {Js.S(best.variability)}, door times ×{Js.S(best.inScale)} in, ×{Js.S(best.outScale)} out, assignment {Js.S(best.assignMinutes)} min (training loss {Js.S(R2(bestErr))}; configured {Js.S(DQ.variability)}, ×{Js.S(DQ.inScale)}, ×{Js.S(DQ.outScale)}, {Js.S(DQ.assignMinutes)} min)");
            }
            // `--marks=4,8`: the risk marks to judge with (minutes a truck)
            var marks = a.Flag("marks")?.Split(',').Select(Args.Number).ToArray();
            if (marks != null)
            {
                best = best.Copy();
                best.medium = marks[0];
                best.high = marks[1];
            }

            var outJ = new JObject();
            foreach (var (name, ws) in new[] { ("training", train), ("held out", held) })
            {
                outJ[name] = new JArray
                {
                    ReportV113(ws),
                    Report("fluid, p90 bursts (option A)", Pairs(ws, PredictFluid), best.medium, best.high),
                    Report($"M/G/c door queue (option B, variability {Js.S(best.variability)})", Pairs(ws, w => PredictMgc(w, best)), best.medium, best.high),
                };
            }
            // by scenario and direction, held out: measured against predicted (option B)
            var byScenario = new JObject();
            var scenarios = new List<string>();
            foreach (var w in all) if (!scenarios.Contains(w.scenario)) scenarios.Add(w.scenario);
            foreach (var sc in scenarios)
            {
                foreach (var dir in DIRS)
                {
                    var ps = Pairs(held.Where(w => w.scenario == sc).ToList(), w => PredictMgc(w, best)).Where(p => p.dir == dir).ToList();
                    if (ps.Count == 0) continue;
                    var inp = Inputs(ps[0].w);
                    byScenario[$"{sc} {dir}"] = new JObject
                    {
                        ["rushes"] = ps.Count,
                        ["doors"] = dir == QueueDirection.inbound ? inp.doors.inOnly + inp.doors.both : inp.doors.outOnly + inp.doors.both,
                        ["measuredMin"] = R1(Mean(ps.Select(p => p.obs))),
                        ["predictedMin"] = R1(Mean(ps.Select(p => p.pred))),
                        ["v113DoorsPct"] = JsMath.Round(Mean(ps.Select(p => V113(p.w))) * 100),
                        ["lateAWindow"] = R1(Mean(ps.Select(p => p.w.lateWindow))),
                    };
                }
            }
            outJ["byScenarioHeldOut"] = byScenario;
            if (a.Has("--sweep"))
            {
                foreach (var m in new[] { 3, 3.5, 4, 4.5, 5, 6 })
                {
                    var p = best.Copy();
                    p.medium = m;
                    var t = Warnings(train, p);
                    Console.WriteLine($"medium mark {Js.S(m)} min: training caught {Js.S((double)t["queue"]["caughtPct"])}% false alarms {Js.S((double)t["queue"]["falseAlarmPct"])}% (v1.13 {Js.S((double)t["v113"]["caughtPct"])}% / {Js.S((double)t["v113"]["falseAlarmPct"])}%)");
                }
            }
            outJ["warningsTraining"] = Warnings(train, best);
            outJ["warningsHeldOut"] = Warnings(held, best);
            outJ["siteDaysTraining"] = SiteDays(train, best);
            outJ["siteDaysHeldOut"] = SiteDays(held, best);
            outJ["params"] = ParamsJson(best);
            Console.WriteLine(JsJson.Stringify(outJ, 1));

            if (csvOut != null)
            {
                var lines = new List<string> { "scenario,seed,site,day,rush,train,dir,trucks,measured_min,max_queue,road_min,mgc_min,fluid_min,v113_docks,late_window,late_day" };
                foreach (var w in all)
                {
                    var m = PredictMgc(w, best);
                    var f = PredictFluid(w);
                    foreach (var dir in DIRS)
                        lines.Add(string.Join(",", new[] { w.scenario, Js.S(w.seed), w.site, Js.S(w.day), w.rush, w.train ? "1" : "0", dir.ToString(), Js.S(w.obs[dir].trucks), Js.S(R2(w.obs[dir].wait)), Js.S(w.obs[dir].maxQueue), Js.S(R1(w.obs[dir].road)), Js.S(R2(m[dir])), Js.S(R2(f[dir])), Js.S(R2(V113(w))), Js.S(w.lateWindow), Js.S(w.lateDay) }));
                }
                File.WriteAllText(csvOut, string.Join("\n", lines));
            }
            return 0;
        }

        /// <summary>
        /// Site-days: the status the Contracts tab read at the day's first rush, v1.13's and with the door queue (a high risk
        /// takes "Room to grow" to "Stretched"), against the day's late shipments and its door waits.
        /// </summary>
        static JObject SiteDays(List<Window> ws, DoorQueueParams best)
        {
            var days = new List<(string key, List<Window> list)>();
            foreach (var w in ws)
            {
                string key = $"{w.scenario}|{w.seed}|{w.site}|{w.day}";
                int k = days.FindIndex(x => x.key == key);
                if (k < 0)
                {
                    days.Add((key, new List<Window>()));
                    k = days.Count - 1;
                }
                days[k].list.Add(w);
            }
            var rows = new List<(string v113, string next, double late, double wait, double road, string risk, double predicted, string scenario)>();
            foreach (var (_, list) in days)
            {
                var first = list.FindFirst(w => w.rush == "am") ?? list[0];
                var x = Inputs(first, best);
                var q = DockQueue.DoorQueues(x.doors, x.inbound, x.outbound, best);
                string v = (string)first.extra["forecast"]["status"];
                string next = v == "room" && q.Any(k => k.risk == QueueRisk.high) ? "stretched" : v;
                // the day's worst direction: trucks' mean wait over both rushes
                double wait = 0;
                foreach (var dir in DIRS)
                {
                    double trucks = list.Sum(w => w.obs[dir].trucks);
                    double mins = list.Sum(w => w.obs[dir].wait * w.obs[dir].trucks);
                    if (trucks >= 3) wait = Math.Max(wait, mins / trucks);
                }
                double road = list.Sum(w => w.obs[QueueDirection.inbound].road + w.obs[QueueDirection.outbound].road);
                var top = q.Sorted((a, b) => b.waitMinutes - a.waitMinutes).At(0);
                rows.Add((v, next, first.lateDay, wait, road, top != null ? top.risk.ToString() : "low", top?.waitMinutes ?? 0, first.scenario));
            }
            JObject Table(Func<(string v113, string next, double late, double wait, double road, string risk, double predicted, string scenario), string> key)
            {
                var o = new JObject();
                foreach (var st in new[] { "room", "stretched", "overloaded" })
                {
                    var r = rows.Where(x => key(x) == st).ToList();
                    var lates = r.Select(x => x.late).ToList().Sorted((a, b) => a - b);
                    int k = Math.Max(0, (int)Math.Ceiling(0.9 * lates.Count) - 1);
                    o[st] = new JObject
                    {
                        ["siteDays"] = r.Count,
                        ["latePerDay"] = R1(Mean(lates)),
                        ["lateP90"] = k < lates.Count ? lates[k] : 0,
                        ["doorWaitMin"] = R1(Mean(r.Select(x => x.wait))),
                        ["daysWaitOver5"] = r.Count(x => x.wait >= MATERIAL),
                    };
                }
                return o;
            }
            var moved = rows.Where(x => x.v113 != x.next).ToList();
            JObject Counts(IEnumerable<string> scs)
            {
                var o = new JObject();
                foreach (var sc in scs) o[sc] = N(o[sc]) + 1;
                return o;
            }
            var room = rows.Where(x => x.v113 == "room").ToList();
            JObject Split(IEnumerable<(string v113, string next, double late, double wait, double road, string risk, double predicted, string scenario)> r0)
            {
                var r = r0.ToList();
                return new JObject { ["n"] = r.Count, ["latePerDay"] = R1(Mean(r.Select(x => x.late))), ["roadMinPerDay"] = R1(Mean(r.Select(x => x.road))), ["predictedMin"] = R1(Mean(r.Select(x => x.predicted))) };
            }
            var byRisk = new JObject();
            foreach (var k in new[] { "low", "medium", "high" })
            {
                var o = Split(room.Where(x => x.risk == k));
                o["measuredWait"] = R1(Mean(room.Where(x => x.risk == k).Select(x => x.wait)));
                byRisk[k] = o;
            }
            return new JObject
            {
                ["siteDays"] = rows.Count,
                ["v113"] = Table(x => x.v113),
                ["withQueue"] = Table(x => x.next),
                ["movedToStretched"] = new JObject { ["n"] = moved.Count, ["latePerDay"] = R1(Mean(moved.Select(x => x.late))), ["doorWaitMin"] = R1(Mean(moved.Select(x => x.wait))), ["scenarios"] = Counts(moved.Select(x => x.scenario)) },
                ["roomDays"] = new JObject
                {
                    ["waitUnder5"] = Split(room.Where(x => x.wait < MATERIAL)),
                    ["wait5plus"] = Split(room.Where(x => x.wait >= MATERIAL)),
                    ["byRisk"] = byRisk,
                    ["wait5plusByScenario"] = Counts(room.Where(x => x.wait >= MATERIAL).Select(x => x.scenario)),
                },
                ["falseRoomV113"] = rows.Count(x => x.v113 == "room" && x.wait >= MATERIAL),
                ["falseRoomWithQueue"] = rows.Count(x => x.next == "room" && x.wait >= MATERIAL),
            };
        }

        /// <summary>
        /// Warnings, direction by direction and rush by rush: v1.13 warned with its one-door note or a doors figure at the
        /// mark; the door queue warns from its medium risk. Caught where trucks waited 5+ minutes, a false alarm under 2.
        /// </summary>
        static JObject Warnings(List<Window> ws, DoorQueueParams p)
        {
            int material = 0, quiet = 0;
            int caughtV = 0, caughtQ = 0, alarmsV = 0, alarmsQ = 0, flaggedV = 0, flaggedQ = 0;
            var waitV = new List<double>();
            var waitQ = new List<double>();
            foreach (var w in ws)
            {
                var x = Inputs(w, p);
                var q = DockQueue.DoorQueues(x.doors, x.inbound, x.outbound, p);
                foreach (var dir in DIRS)
                {
                    var o = w.obs[dir];
                    if (o.trucks < 2) continue;
                    double doors = dir == QueueDirection.inbound ? x.doors.inOnly + x.doors.both : x.doors.outOnly + x.doors.both;
                    bool v = doors == 1 || V113(w) >= 0.85;
                    bool n = (q.FindFirst(k => k.direction == dir)?.risk ?? QueueRisk.low) != QueueRisk.low;
                    if (o.wait >= MATERIAL)
                    {
                        material++;
                        if (v) caughtV++;
                        if (n) caughtQ++;
                    }
                    if (o.wait < 2)
                    {
                        quiet++;
                        if (v) alarmsV++;
                        if (n) alarmsQ++;
                    }
                    if (v)
                    {
                        flaggedV++;
                        waitV.Add(o.wait);
                    }
                    if (n)
                    {
                        flaggedQ++;
                        waitQ.Add(o.wait);
                    }
                }
            }
            double PcOf(double a, double b) => b != 0 ? R1((a / b) * 100) : 0;
            return new JObject
            {
                ["material"] = material,
                ["quiet"] = quiet,
                ["v113"] = new JObject { ["flagged"] = flaggedV, ["caughtPct"] = PcOf(caughtV, material), ["falseAlarmPct"] = PcOf(alarmsV, quiet), ["meanWaitFlagged"] = R1(Mean(waitV)) },
                ["queue"] = new JObject { ["flagged"] = flaggedQ, ["caughtPct"] = PcOf(caughtQ, material), ["falseAlarmPct"] = PcOf(alarmsQ, quiet), ["meanWaitFlagged"] = R1(Mean(waitQ)) },
            };
        }
    }
}
