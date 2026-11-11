using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim
{
    /// <summary>Simulation variables derived from upgrades, the office and live conditions.</summary>
    public sealed class Modifiers
    {
        /// <summary>Duration multiplier for picks, drops and fork moves (&lt; 1 is faster).</summary>
        public double handling;
        public double yardSpeed;
        public double checkIn;
        public double docking;
        public double chargeRate;
        public double forkliftSpeed;
        public double batteryDrain;
        public double detention;
        /// <summary>Operations software: smarter yard autopilot and dispatch.</summary>
        public bool smart;
        /// <summary>Orders are planned before picking (the operations software, or logistics coordinators in the office).</summary>
        public bool planned;
        /// <summary>Logistics coordinators are in the office: they book deliveries in from their shipping notices.</summary>
        public bool advised;
        /// <summary>Check-in time multiplier for a delivery booked in from its notice (logistics coordinators).</summary>
        public double advisedCheckIn;
        /// <summary>Storage utilisation 0..1 and the slowdown it causes.</summary>
        public double utilization;
        public double congestion;
        public double autopilotDelay;
        /// <summary>Duration multiplier for the scan and paperwork steps (IT keeps the scanners quick).</summary>
        public double scanPace;
        /// <summary>Speed multiplier for trucks on the public road (the weather).</summary>
        public double roadSpeed;
        /// <summary>Speed multiplier for people walking outdoors (the weather).</summary>
        public double walk;
    }

    /// <summary>What every system is handed each tick: the state, its layout, the effects list, the tick length and the modifiers.</summary>
    public sealed class SimContext
    {
        public GameState s;
        public SiteLayout L;
        public List<SimEffect> fx;
        public double dt;
        public Modifiers mods;

        /// <summary>The original `makeContext(s, fx, dt)`.</summary>
        public static SimContext Make(GameState s, List<SimEffect> fx, double dt)
        {
            var L = Site.GetLayout(s);
            // the research programme's effects, then the perks' (round 7)
            return new SimContext { s = s, L = L, fx = fx, dt = dt, mods = PerkSystem.Apply(s, ResearchSystem.Perked(s, ComputeModifiers(s, L))) };
        }

        public static Modifiers ComputeModifiers(GameState s, SiteLayout L)
        {
            var u = s.upgrades;
            int used = 0;
            int cap = 0;
            foreach (var id in L.rackSlotIds)
            {
                var def = L.slots[id];
                if (def.zone != SlotZone.general) continue;
                cap++;
                var st = s.slots[id];
                if (st != null && (st.palletId != null || st.reservedBy != null)) used++;
            }
            double utilization = cap > 0 ? (double)used / cap : 0;
            // Above ~90% full every put-away takes longer: forklifts hunt for space and shuffle.
            double congestion = utilization > STORAGE.nearFull ? ((utilization - STORAGE.nearFull) / (1 - STORAGE.nearFull)) * STORAGE.slowdownAtFull : 0;
            double sorting = u.Get(UpgradeId.automatedSorting) > 0 ? 1 / 1.15 : 1;
            var office = OfficeEffects.Of(s);
            // rain, fog and snow slow the yard and the docking; a heatwave drains batteries (systems/weatherSystem)
            var wx = WeatherSystem.WeatherEffects(s);
            return new Modifiers
            {
                handling = sorting * (1 + congestion),
                yardSpeed = (u.Get(UpgradeId.improvedYard) > 0 ? 1.2 : 1) * wx.yard,
                checkIn = u.Get(UpgradeId.improvedYard) > 0 ? 0.55 : 1,
                docking = wx.docking, // the yard tractor speeds docking only while it stands beside the door (yardSystem)
                // a power limit (WarningSystem) slows the chargers unless a generator was hired for it
                chargeRate = (1 + 0.6 * u.Get(UpgradeId.fastCharger)) * WarningSystem.ChargeFactor(s),
                forkliftSpeed = 1 + 0.12 * u.Get(UpgradeId.forkliftSpeed),
                batteryDrain = (u.Get(UpgradeId.forkliftBattery) > 0 ? 0.65 : 1) * wx.battery,
                detention = 1,
                smart = u.Get(UpgradeId.opsSoftware) > 0,
                planned = u.Get(UpgradeId.opsSoftware) > 0 || office.advised,
                advised = office.advised,
                advisedCheckIn = office.checkIn,
                utilization = MathUtil.Clamp(utilization, 0, 1),
                congestion = congestion,
                // The basic autopilot must act before a checked-in truck gives up on the gate and drives to staging
                // (TRUCK.gateDecisionWindow), or every truck detours; its passes run every half second, hence the margin.
                // An operations manager on the roster has it react sooner still.
                autopilotDelay = (u.Get(UpgradeId.opsSoftware) > 0 ? 3.5 : TRUCK.gateDecisionWindow - 2) * office.autopilot,
                scanPace = office.scanPace,
                roadSpeed = wx.road,
                walk = wx.walk,
            };
        }

        public static double ForkliftBaseSpeed(bool loaded) => loaded ? FORKLIFT.loadedSpeed : FORKLIFT.speed;
    }
}
