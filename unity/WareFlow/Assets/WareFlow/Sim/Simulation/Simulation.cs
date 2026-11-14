using System;
using System.Collections.Generic;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim
{
    /// <summary>
    /// The simulation loop (the original `simulation/Simulation.ts`). `Advance(realDt)` clamps the frame delta, scales it
    /// by the game speed and runs fixed 1/30 s ticks (bounded per frame), so 1× to 8× produce the same results, only
    /// faster, and a slow frame can never explode the sim. Each tick runs the systems in a fixed order:
    ///
    ///   1. contracts + schedule + weather + events (+ warned incidents, booked forklift services, forklift hire)   2. trucks + yard tractor
    ///   3. docks (+ delay bookkeeping, the conveyors)   4. slotting, forklift tasks + forklifts
    ///   5. staff + safety + morale + office   6. inventory   7. shipments   8. economy (+ the real business's books)
    ///   9. metrics (+ progression)
    ///  10. the traffic meter (read only: the heat map's record)
    ///
    /// Vehicle positions from the previous tick are kept so the renderer can interpolate between ticks (`alpha`).
    /// </summary>
    public sealed class Simulation
    {
        public GameState state;
        /// <summary>0 (paused), 1, 2, 4 or 8.</summary>
        public int speed = 1;
        /// <summary>Interpolation factor between the previous and current tick (0..1).</summary>
        public double alpha = 1;
        /// <summary>Transient effects produced since the UI last drained them.</summary>
        public List<SimEffect> effects = new List<SimEffect>();
        double acc;

        public Simulation(GameState state) => this.state = state;

        /// <summary>Advance by a real-time delta (seconds). Returns the number of ticks run.</summary>
        public int Advance(double realDt)
        {
            double dt = Math.Min(Math.Max(realDt, 0), MAX_FRAME_DT);
            if (speed == 0 || state.gameOver)
            {
                alpha = 1;
                return 0;
            }
            acc += dt * speed;
            int n = 0;
            while (acc >= TICK && n < MAX_TICKS_PER_FRAME)
            {
                Tick(TICK);
                acc -= TICK;
                n++;
            }
            if (n >= MAX_TICKS_PER_FRAME && acc > TICK) acc = 0; // drop backlog rather than spiral
            alpha = Math.Min(1, acc / TICK);
            return n;
        }

        public void Tick(double dt = TICK)
        {
            var s = state;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                for (int i = 0; i < t.pts.Count; i++)
                {
                    if (i < t.prevPts.Count) t.prevPts[i] = t.pts[i];
                    else t.prevPts.Add(t.pts[i]);
                }
                if (t.prevPts.Count > t.pts.Count) t.prevPts.RemoveRange(t.pts.Count, t.prevPts.Count - t.pts.Count);
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                f.prevX = f.x;
                f.prevZ = f.z;
                f.prevHeading = f.heading;
                f.prevFork = f.fork;
            }
            var ctx = SimContext.Make(s, effects, dt);
            ContractSystem.Run(ctx);
            VolumeSystem.Run(ctx);
            ScheduleSystem.Run(ctx);
            WeatherSystem.Run(ctx);
            EventSystem.Run(ctx);
            WarningSystem.Run(ctx);
            Maintenance.Run(ctx);
            HireSystem.Run(ctx);
            TruckSystem.Run(ctx);
            YardSystem.Run(ctx);
            DockSystem.Run(ctx);
            DelaySystem.Run(ctx);
            ConveyorSystem.Run(ctx);
            SlottingSystem.Run(ctx);
            TaskSystem.Run(ctx);
            ForkliftSystem.Run(ctx);
            StaffSystem.Run(ctx);
            SafetySystem.Run(ctx);
            MoraleSystem.Run(ctx);
            OfficeSystem.Run(ctx);
            InventorySystem.Run(ctx);
            // round 7: deliveries booked by the products' reorder levels (ReorderLevels)
            ReorderLevels.Run(ctx);
            // round 8: spot work and the overflow store (nothing at a site that never uses them: SpotWork, OverflowStore)
            SpotWork.Run(ctx);
            OverflowStore.Run(ctx);
            ShipmentSystem.Run(ctx);
            EconomySystem.Run(ctx);
            BusinessSystem.Run(ctx);
            MetricsSystem.Run(ctx);
            ProgressionSystem.Run(ctx);
            TrafficMeter.Run(ctx);
            s.time += dt;
            s.tick++;
            if (effects.Count > 400) effects.RemoveRange(0, effects.Count - 400);
        }

        public List<SimEffect> DrainEffects()
        {
            var o = effects;
            effects = new List<SimEffect>();
            return o;
        }
    }
}
