using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// Headless acceptance test for the simulation (the original scripts/acceptance.ts, brief section 41): the tutorial's
    /// opening, the player assigning TRK-2481 to Dock 2, and its eight pallets unloaded, stored and paid for. Prints the
    /// event timeline and a pass/fail list; exit 1 if a check fails.
    /// </summary>
    public static class Acceptance
    {
        sealed class Check
        {
            public string name;
            public bool ok;
            public string note;
        }

        public static int Run(Args args)
        {
            var sim = new Simulation(InitialState.CreateInitialState(new NewGameOptions { tutorial = true }));
            var cmd = new GameCommands(sim);
            GameState S() => sim.state;
            SiteLayout L() => Site.GetLayout(S());
            void Log(string msg) => Console.WriteLine($"[{Js.Fixed(S().time, 1).PadLeft(6)}s {Format.ClockString(S().time)}] {msg}");
            var checks = new List<Check>();
            void Chk(string name, bool ok, string note = "") => checks.Add(new Check { name = name, ok = ok, note = note });

            // --- starting state ---------------------------------------------------------------
            var st = S();
            Chk("Starting cash is $25,000", st.economy.cash == 25000, $"${Js.S(st.economy.cash)}");
            Chk("Dock 1 occupied", st.docks["D1"]?.status == DockStatus.occupied);
            Chk("Dock 2 available", st.docks["D2"]?.status == DockStatus.available);
            Chk("Dock 3 available", st.docks["D3"]?.status == DockStatus.available);
            Chk("FL-01 idle", st.forklifts["FL-01"] != null && st.forklifts["FL-01"].taskId == null);
            var fl2 = st.forklifts["FL-02"];
            var fl2Task = !string.IsNullOrEmpty(fl2?.taskId) ? st.tasks[fl2.taskId] : null;
            Chk("FL-02 loading Dock 1", fl2Task?.type == TaskType.load && fl2Task.dockId == "D1");
            Chk("TRK-2481 inbound with 8 pallets", st.trucks["TRK-2481"]?.cargo.Count == 8 && st.trucks["TRK-2481"]?.direction == TruckDirection.inbound);
            Log($"start: stock={Js.S(Helpers.StockOnHand(st, L()))} units, cash=${Js.S(st.economy.cash)}");

            cmd.TutorialAdvance(2); // player clicked the truck

            Truck Trk() => S().trucks["TRK-2481"];
            string shipId = st.trucks["TRK-2481"].shipmentId;
            string lastStatus = "";
            string lastFl = "";
            double lastStock = Helpers.StockOnHand(S(), L());
            // the pallets standing in rack slots after the last tick
            var racked = new HashSet<string>();
            foreach (var p in S().pallets.ValuesInPlace)
                if (p.loc is PalletInSlot ps && L().slots[ps.slotId]?.kind == SlotKind.rack) racked.Add(p.id);
            double assignedAt = -1;
            bool arrivedGate = false;
            var drovePositions = new List<double>();
            bool fl1GotUnload = false;
            int stockIncreases = 0;
            bool stockIncreasedWhileOnForks = false;
            double revenueBefore = 0;
            double deliveredAt = -1;
            double leftAt = -1;
            double dock2FreeAt = -1;
            double progressSeen = 0;
            int completedBefore = S().metrics.completedToday;
            int maxCargoDropPerTick = 0;

            for (int i = 0; i < 30 * 60 * 12; i++)
            {
                int prevCargo = Trk()?.cargo.Count ?? 0;
                sim.Tick();
                var t = Trk();
                var sh = S().shipments[shipId];
                if (t != null)
                {
                    int drop = prevCargo - t.cargo.Count;
                    maxCargoDropPerTick = Math.Max(maxCargoDropPerTick, drop);
                    string status = t.status.ToString();
                    if (status != lastStatus)
                    {
                        Log($"TRK-2481 → {status} @ ({Js.Fixed(t.pts[0].x, 1)}, {Js.Fixed(t.pts[0].z, 1)}) dock={t.assignedDock ?? "-"} cargo={t.cargo.Count}");
                        lastStatus = status;
                    }
                    if (t.status == TruckStatus.waitingAtGate && t.checkedIn && assignedAt < 0)
                    {
                        arrivedGate = true;
                        revenueBefore = S().economy.revenueTotal;
                        var r = cmd.AssignDock("TRK-2481", "D2");
                        Log($"PLAYER: Assign Dock 2 → {(r.ok ? "ok" : "FAILED")}: {r.message}");
                        assignedAt = S().time;
                    }
                    if (t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking) drovePositions.Add(t.pts[0].x + t.pts[0].z);
                    double prog = sh != null ? (double)(sh.totalPallets - t.cargo.Count) / sh.totalPallets : 0;
                    progressSeen = Math.Max(progressSeen, prog);
                }
                var f1 = S().forklifts["FL-01"];
                var task = !string.IsNullOrEmpty(f1.taskId) ? S().tasks[f1.taskId] : null;
                if (task?.type == TaskType.unload && task.truckId == "TRK-2481") fl1GotUnload = true;
                string fl = $"{f1.status}:{(task != null ? task.type.ToString() : "-")}";
                if (fl != lastFl)
                {
                    Log($"FL-01 → {f1.status}{(task != null ? $" ({task.type} {task.palletId ?? ""})" : "")} battery={Js.Fixed(f1.battery, 0)}% pos=({Js.Fixed(f1.x, 1)}, {Js.Fixed(f1.z, 1)})");
                    lastFl = fl;
                }
                double stock = Helpers.StockOnHand(S(), L());
                // what reached the racks this tick: stock may rise by that much and no more
                double reached = 0;
                var nowRacked = new HashSet<string>();
                foreach (var p in S().pallets.ValuesInPlace)
                {
                    if (!(p.loc is PalletInSlot ps) || L().slots[ps.slotId]?.kind != SlotKind.rack) continue;
                    nowRacked.Add(p.id);
                    if (!racked.Contains(p.id)) reached += p.recordedUnits;
                }
                racked = nowRacked;
                double rise = stock - lastStock;
                if (stock != lastStock)
                {
                    Log($"  stock {Js.S(lastStock)} → {Js.S(stock)} ({(stock > lastStock ? "+" : "")}{Js.S(stock - lastStock)})");
                    if (stock > lastStock) stockIncreases++;
                    lastStock = stock;
                }
                // Pallets in flight must not be counted: a rise beyond what reached the racks while a pallet of the delivery
                // rides the forks. (This compared the stock with lastStock after lastStock was set to it, so it could never
                // fail; scripts/acceptance.ts has the same fault.)
                foreach (var f in S().forklifts.ValuesInPlace)
                {
                    if (!string.IsNullOrEmpty(f.carried) && S().pallets[f.carried]?.shipmentId == shipId && rise > reached + 1e-9) stockIncreasedWhileOnForks = true;
                }
                if (sh != null && sh.status == ShipmentStatus.delivered && deliveredAt < 0)
                {
                    deliveredAt = S().time;
                    Log($"SHP {sh.id} → delivered; revenue +${Js.S(S().economy.revenueTotal - revenueBefore)}");
                }
                if (t != null && t.status == TruckStatus.leaving && leftAt < 0)
                {
                    leftAt = S().time;
                    Log($"TRK-2481 pulling out; Dock 2 = {S().docks["D2"].status}");
                }
                if (leftAt > 0 && dock2FreeAt < 0 && S().docks["D2"].truckId != "TRK-2481")
                {
                    dock2FreeAt = S().time;
                    Log($"Dock 2 → {S().docks["D2"].status}");
                }
                if (t == null && leftAt > 0)
                {
                    Log("TRK-2481 left the map");
                    break;
                }
            }

            var shEnd = S().shipments[shipId];
            int unloadPicks = shEnd?.picked ?? 0;
            Chk("A. TRK-2481 arrives at the gate", arrivedGate);
            Chk("C/D. Assign Dock 2 accepted, truck drives there", assignedAt > 0 && drovePositions.Count > 30);
            Chk("E. FL-01 receives unloading tasks", fl1GotUnload);
            Chk("G. Pallets unloaded one at a time", maxCargoDropPerTick <= 1 && unloadPicks == 8, $"picked={unloadPicks}");
            Chk("H/I. Stock rises only as pallets reach storage", stockIncreases >= 8 && !stockIncreasedWhileOnForks, $"{stockIncreases} increases");
            Chk("J. Truck progress reaches 100%", progressSeen >= 1);
            Chk("K. Shipment delivered", deliveredAt > 0);
            Chk("L. TRK-2481 leaves", leftAt > 0 && S().trucks["TRK-2481"] == null);
            Chk("M. Revenue added", S().economy.revenueTotal > revenueBefore, $"+${Js.S(S().economy.revenueTotal - revenueBefore)}");
            Chk("N. Dock 2 available again", dock2FreeAt > 0 && (S().docks["D2"].truckId == null || S().docks["D2"].truckId != "TRK-2481"));
            Chk("O. Metrics updated", S().metrics.completedToday > completedBefore && S().metrics.turnaroundSamples.Count > 6,
                $"completed={S().metrics.completedToday} onTime={Js.Fixed(MetricsSystem.OnTimeRate(S()) * 100, 1)}% dockUtil={Js.Fixed(MetricsSystem.DockUtilization(S()) * 100, 0)}%");
            Chk("Tutorial reached step 4", S().tutorial.step >= 4, $"step={S().tutorial.step}");

            Console.WriteLine("\n" + string.Join("\n", checks.Select(c => $"{(c.ok ? "PASS" : "FAIL")}  {c.name}{(!string.IsNullOrEmpty(c.note) ? $"  ({c.note})" : "")}")));
            int failed = checks.Count(c => !c.ok);
            Console.WriteLine($"\n{checks.Count - failed}/{checks.Count} checks passed");
            return failed > 0 ? 1 : 0;
        }
    }
}
