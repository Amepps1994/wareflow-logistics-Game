using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Delays;

namespace WareFlow.Sim.UiModel
{
    public sealed class DelayRow
    {
        public DelayCause cause;
        public string label;
        /// <summary>Game minutes lost (summed over trucks).</summary>
        public double minutes;
        /// <summary>Share of all time lost (0..1).</summary>
        public double share;
        /// <summary>Late shipments today with this as the main cause.</summary>
        public int late;
        public bool external;
    }

    public sealed class DelayAdvice
    {
        public DelayCause cause;
        public string title;
        public string detail;
        public UpgradeId? upgrade;
        public bool? staff;
        /// <summary>The fleet is congested: more forklifts would mostly add to the queues.</summary>
        public bool? congested;
    }

    public sealed class DelayViewModel
    {
        public List<DelayRow> rows = new List<DelayRow>();
        public double totalMinutes;
        public int lateToday;
        /// <summary>The biggest cause the site can do something about, if it matters.</summary>
        public DelayAdvice advice;
    }

    public sealed class FleetCongestion
    {
        public double share;
        public int forklifts;
        public bool congested;
    }

    public sealed class AdviceText
    {
        public string detail;
        public UpgradeId? upgrade;
        public bool? staff;
    }

    public sealed class ShipmentDelay
    {
        public DelayCause cause;
        public string label;
        public double minutes;
    }

    /// <summary>
    /// View models for the delay breakdown (the original `ui-model/delays.ts`): where today's truck time went, why late
    /// shipments were late, and the biggest thing to fix.
    /// </summary>
    public static class DelayViews
    {
        /// <summary>"45 min", "3.2 h".</summary>
        public static string LostText(double minutes) => minutes < 90 ? $"{Js.S(JsMath.Round(minutes))} min" : $"{Js.Fixed(minutes / 60, 1)} h";

        /// <summary>Below this many game minutes lost in a day, nothing needs fixing.</summary>
        public const double ADVICE_MIN = 20;

        /// <summary>A fleet waiting this share of its working time (or more) for lanes and each other is congested.</summary>
        public const double CONGESTED_SHARE = 0.25;
        /// <summary>Forklift game minutes of work today before congestion is judged (a quiet morning says nothing).</summary>
        const double CONGESTION_MIN_WORK = 60;

        /// <summary>How congested the site's forklifts are today: the share of their working time spent waiting.</summary>
        public static FleetCongestion Congestion(GameState s)
        {
            double work = s.metrics.forkliftWorkToday ?? 0;
            double wait = s.metrics.forkliftWaitToday ?? 0;
            int forklifts = s.forklifts.Count;
            double share = work > 0 ? wait / work : 0;
            return new FleetCongestion { share = share, forklifts = forklifts, congested = forklifts >= 3 && Format.GameMinutes(work) >= CONGESTION_MIN_WORK && share >= CONGESTED_SHARE };
        }

        /// <summary>The advice for trucks waiting on forklifts when the forklifts are already waiting on each other.</summary>
        static AdviceText CongestionAdvice(GameState s, double share, int forklifts)
        {
            double pct = JsMath.Round(share * 100);
            bool oneDoor = s.settings.forkliftsPerDoor != 1;
            var parts = new List<string>
            {
                $"Your {forklifts} forklifts spent {Js.S(pct)}% of their working time today waiting for lanes and each other, so another forklift would mostly join the queue.",
                oneDoor ? "Set Forklifts per door to One (Settings, Operations) so spare forklifts take other work instead of queueing at a door;" : "",
                Sites.CanBuyUpgrade(s, UpgradeId.extraDock) ? "another dock spreads the trucks over more lanes;" : "",
                Sites.CanBuyUpgrade(s, UpgradeId.forkliftSpeed) ? "the speed kit gets each forklift through the junctions sooner." : "faster turnarounds come from dock checkers at the doors.",
            };
            return new AdviceText
            {
                detail = string.Join(" ", parts.Filter(p => p != "")),
                upgrade = Sites.CanBuyUpgrade(s, UpgradeId.extraDock) ? UpgradeId.extraDock : Sites.CanBuyUpgrade(s, UpgradeId.forkliftSpeed) ? UpgradeId.forkliftSpeed : (UpgradeId?)null,
            };
        }

        /// <summary>
        /// Why the conveyor backed up to the door (every sort lane full), as the capacity forecast reads the site: the
        /// sorters falling behind (null), the sorting area's one-forklift lane, or the forklifts busy elsewhere.
        /// </summary>
        public static AdviceText SortingAdvice(GameState s)
        {
            // a hub's chutes are cleared by its sorters alone: the advice about them stands
            if (Warehouse.IsHub(s)) return null;
            var f = CapacityForecast.Forecast(s);
            double U(CapacityId id) => f.Dim(id)?.utilisation ?? 0;
            if (U(CapacityId.sorters) >= Math.Max(U(CapacityId.sorting), U(CapacityId.forklifts))) return null;
            bool Open(UpgradeId id) => Sites.CanBuyUpgrade(s, id);
            if (U(CapacityId.sorting) >= U(CapacityId.forklifts))
                return new AdviceText
                {
                    detail = $"Every sort lane was full, so the conveyor backed up to the door. The sorters kept up: the limit is the sorting area's lane, which takes one forklift at a time (about {Js.S(JsMath.Round(U(CapacityId.sorting) * 100))}% of what it can take at the rush). {(Open(UpgradeId.forkliftSpeed) ? "The speed kit shortens each visit; beyond that, weigh" : "Weigh")} offers that add deliveries.",
                    upgrade = Open(UpgradeId.forkliftSpeed) ? UpgradeId.forkliftSpeed : (UpgradeId?)null,
                    staff = false,
                };
            return new AdviceText
            {
                detail = $"Every sort lane was full, so the conveyor backed up to the door. The sorters kept up: the forklifts that take sorted pallets to the racks were busy elsewhere (about {Js.S(JsMath.Round(U(CapacityId.forklifts) * 100))}% of the fleet at the rush). {(Open(UpgradeId.buyForklift) ? "Another forklift" : "The speed kit")} clears the lanes sooner.",
                upgrade = Open(UpgradeId.buyForklift) ? UpgradeId.buyForklift : Open(UpgradeId.forkliftSpeed) ? UpgradeId.forkliftSpeed : (UpgradeId?)null,
                staff = false,
            };
        }

        /// <summary>
        /// The trucks waited for a dock assignment while the guided shift held the yard autopilot so the player could dock its
        /// trucks: no quicker autopilot helps with that, the player (or skipping the tutorial) does.
        /// </summary>
        public static string TutorialAssignAdvice() =>
            $"The guided shift holds the yard autopilot so you can dock its trucks yourself: give each a door as its card asks, or skip the tutorial. If a step waits {Js.S(ProgressionSystem.TUTORIAL_WAIT_YARD)} minutes the autopilot takes over your clients’ trucks, and at {Js.S(ProgressionSystem.TUTORIAL_WAIT_OWN)} minutes the shift’s own too.";

        /// <summary>
        /// Who gives the clients' trucks their doors now: the yard autopilot, which the guided shift turns on when it hands the
        /// yard over or ends, unless the player has switched it off since (Settings), when they do.
        /// </summary>
        static string WhoDocksTheClients(GameState s) =>
            s.settings.autopilot ? "The autopilot docks your clients’ trucks" : "The yard autopilot is off, so you give your clients’ trucks their doors";

        /// <summary>
        /// The guided shift's own trucks waited for a dock assignment while the clients' trucks come: once it has handed the
        /// yard over (ProgressionSystem.TUTORIAL_WAIT_YARD), or once it is over. Names the ones it keeps for the player now
        /// that still wait for a door (TutorialContext.KeptWaitingForADoor, not one loaded and pulling out): give them a door,
        /// or skip the tutorial. Once it keeps none, says whose the wait was: its own trucks', held for the player to dock, a
        /// shift that never handed the yard over too (it held the yard for the player until it ended). Either line says who
        /// docks the clients' trucks as the toggle stands (WhoDocksTheClients).
        /// </summary>
        public static string HandedOverAssignAdvice(GameState s)
        {
            var kept = TutorialContext.KeptWaitingForADoor(s);
            if (kept.Count == 0) return $"{WhoDocksTheClients(s)}: this wait was mostly the guided shift’s own trucks, kept for you to dock, which no upgrade shortens.";
            return $"{WhoDocksTheClients(s)}; the guided shift keeps {string.Join(" and ", kept)} for you: give {(kept.Count == 1 ? "it" : "them")} a door, or skip the tutorial.";
        }

        /// <summary>
        /// At least half of a day's wait for a dock assignment (<paramref name="assignWait"/>, sim seconds) was the guided
        /// shift's own two trucks', held for the player (TutorialState.ownAssignWait, which the shift notes from its start, and
        /// keeps once it is over), so it was the player's to end, not a slow autopilot's. Only for <paramref name="day"/> the
        /// shift's day (ProgressionSystem.ShiftWaitDay: the hand-over's, or day 1 for a shift that never handed the yard over).
        /// A save made after the shift ended by a build that did not note the wait has none: the usual advice.
        /// </summary>
        static bool ShiftTrucksWaitedMost(GameState s, int day, double assignWait)
        {
            var tut = s.tutorial;
            if (tut?.ownAssignWait == null || ProgressionSystem.ShiftWaitDay(tut) != day) return false;
            double own = tut.ownAssignWait.Value;
            return own > 0 && own * 2 >= assignWait;
        }

        /// <summary>What helps with a cause at this site today (<see cref="CauseAdvice(GameState, DelayCause, int, double)"/> for today's wait).</summary>
        public static AdviceText CauseAdvice(GameState s, DelayCause cause) => CauseAdvice(s, cause, s.day, s.metrics.delayToday?.Get(DelayCause.assign) ?? 0);

        /// <summary>
        /// What helps with a cause at this site on <paramref name="day"/>, whose wait for a dock assignment came to
        /// <paramref name="assignWait"/> sim seconds (today's for the delays panel, the day's record for its report): DELAY's
        /// advice, unless it names an upgrade the site cannot buy, or the trucks waited for a dock assignment during the
        /// guided shift: while it keeps the yard autopilot from docking (TutorialContext.AutopilotHeldByTheShift: held until
        /// its loading step as DockSystem.YardAutopilot reads it, or still off as the shift started it; TutorialAssignAdvice),
        /// and on the shift's day when the wait was mostly its
        /// own trucks' (HandedOverAssignAdvice: once it has handed the yard over, and once it is over, handed over or not,
        /// when its line says whose the wait was).
        /// </summary>
        public static AdviceText CauseAdvice(GameState s, DelayCause cause, int day, double assignWait)
        {
            if (cause == DelayCause.sorting && Warehouse.IsHub(s))
                return new AdviceText { detail = "Every chute in the sort hall was full, so the line backed up to the inbound doors: more sorters on each shift scan the cages and push them to the holding rows sooner." };
            if (cause == DelayCause.assign && s.tutorial != null)
            {
                if (TutorialContext.AutopilotHeldByTheShift(s)) return new AdviceText { detail = TutorialAssignAdvice() };
                if (ShiftTrucksWaitedMost(s, day, assignWait)) return new AdviceText { detail = HandedOverAssignAdvice(s) };
            }
            var def = DELAY[cause];
            var up = def.upgrade;
            if (up == null || Sites.CanBuyUpgrade(s, up.Value)) return new AdviceText { detail = def.advice, upgrade = up };
            if (!string.IsNullOrEmpty(def.adviceGrow) && Sites.NeedsBiggerSize(Upgrades.UPGRADE_BY_ID[up.Value], s)) return new AdviceText { detail = def.adviceGrow, upgrade = up };
            return new AdviceText { detail = def.adviceHave ?? def.advice };
        }

        public static DelayViewModel View(GameState s)
        {
            var today = s.metrics.delayToday ?? new Dictionary<DelayCause, double>();
            var late = s.metrics.lateByCause ?? new Dictionary<DelayCause, int>();
            double total = 0;
            foreach (var c in DELAY_CAUSES) total += JsMath.Round(Format.GameMinutes(today.Get(c)));
            var rows = new List<DelayRow>();
            foreach (var c in DELAY_CAUSES)
            {
                // whole minutes keep the view stable between refreshes
                double minutes = JsMath.Round(Format.GameMinutes(today.Get(c)));
                rows.Add(new DelayRow { cause = c, label = DELAY[c].label, minutes = minutes, share = total > 0 ? JsMath.Round((minutes / total) * 100) / 100 : 0, late = late.Get(c), external = DELAY[c].external });
            }
            rows = rows.Filter(r => r.minutes >= 1 || r.late > 0);
            rows.StableSort((a, b) => b.minutes != a.minutes ? b.minutes - a.minutes : Array.IndexOf(DELAY_CAUSES, a.cause) - Array.IndexOf(DELAY_CAUSES, b.cause));
            var top = rows.FindFirst(r => !r.external && r.minutes >= ADVICE_MIN);
            // only point at an upgrade the site can still buy (or grow into)
            var bas = top != null ? CauseAdvice(s, top.cause) : null;
            // trucks waiting on forklifts that are themselves waiting on each other: more forklifts is not the answer
            var jam = top?.cause == DelayCause.forklift ? Congestion(s) : null;
            var jamAdvice = jam != null && jam.congested ? CongestionAdvice(s, jam.share, jam.forklifts) : null;
            // the conveyor backing up: the sorters, the sorting area's lane or the forklifts clearing it
            var sortWhy = top?.cause == DelayCause.sorting ? SortingAdvice(s) : null;
            var instead = jamAdvice ?? sortWhy;
            DelayAdvice advice = null;
            if (top != null)
                advice = new DelayAdvice
                {
                    cause = top.cause,
                    title = $"{DELAY[top.cause].label}: {LostText(top.minutes)} lost today",
                    detail = instead?.detail ?? bas.detail,
                    upgrade = instead != null ? instead.upgrade : bas.upgrade,
                    // (the config names only the causes crewing fixes: absent, not false, for the rest)
                    staff = jamAdvice == null && sortWhy != null ? sortWhy.staff : DELAY[top.cause].staff ? true : (bool?)null,
                    congested = jamAdvice != null,
                };
            return new DelayViewModel { rows = rows, totalMinutes = total, lateToday = s.metrics.lateToday, advice = advice };
        }

        /// <summary>One shipment's losses, biggest first (game minutes, at least one).</summary>
        public static List<ShipmentDelay> ShipmentDelays(Shipment sh)
        {
            var rows = new List<ShipmentDelay>();
            foreach (var c in DELAY_CAUSES)
            {
                double m = Format.GameMinutes(sh.delays != null ? sh.delays.Get(c) : 0);
                if (m >= 1) rows.Add(new ShipmentDelay { cause = c, label = DELAY[c].label, minutes = m });
            }
            rows.StableSort((a, b) => b.minutes - a.minutes);
            return rows;
        }

        /// <summary>"31 min" in all, or '' if it lost nothing.</summary>
        public static string ShipmentLostText(Shipment sh)
        {
            var rows = ShipmentDelays(sh);
            if (rows.Count == 0) return "";
            double sum = 0;
            foreach (var r in rows) sum += JsMath.Round(r.minutes);
            return LostText(sum);
        }

        /// <summary>"31 min · 25 min waiting for a dock, 6 min waiting for forklifts" (the biggest two causes), or ''.</summary>
        public static string ShipmentDelayText(Shipment sh)
        {
            var rows = ShipmentDelays(sh);
            if (rows.Count == 0) return "";
            var parts = new List<string>();
            for (int i = 0; i < rows.Count && i < 2; i++) parts.Add($"{LostText(rows[i].minutes)} {rows[i].label.ToLowerInvariant()}");
            string causes = string.Join(", ", parts);
            return rows.Count == 1 ? causes : $"{ShipmentLostText(sh)} · {causes}";
        }
    }
}
