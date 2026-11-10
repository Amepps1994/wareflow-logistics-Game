using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// World pass 5 (November 2026)'s frame hook: what it adds that moves, after the round 4 world (SyncWorld4). The
    /// people's life layer runs inside WorldPeople's own sync (WorldPeopleLife); the hall's kit is built with the shell
    /// (WorldHallKit). Here: the bays' traffic lights and the clock, and the moments the sound marks (GameAudioWorld5):
    /// a forklift's wheels over a dock leveller's lip, a lorry pulling away from standing, the gate barrier's motor.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>Which side of its door's leveller each forklift was on (1 inside, -1 out on the leveller or in the trailer).</summary>
        readonly Dictionary<string, int> levellerSide = new Dictionary<string, int>();
        /// <summary>How long (sim seconds) each truck has stood still, and when it was last looked at.</summary>
        readonly Dictionary<string, double> truckStood = new Dictionary<string, double>();
        double lastStoodAt = double.NaN;
        float entryWas, exitWas;
        /// <summary>How many of each life sound the world has marked since it started (for the sound's debug state).</summary>
        readonly int[] lifeCounts = new int[Enum.GetValues(typeof(LifeSound)).Length];

        /// <summary>The life sounds marked so far, by kind (GameAudio.DebugState).</summary>
        public string LifeCountsDebug()
        {
            var sb = new System.Text.StringBuilder("life events:");
            var names = Enum.GetNames(typeof(LifeSound));
            for (int i = 0; i < lifeCounts.Length; i++) sb.Append($" {names[i]} {lifeCounts[i]}");
            return sb.Append('\n').ToString();
        }

        /// <summary>
        /// How hard the wind blows on the site now (0..1, the flags' breeze: a fresh breeze most days, more in rain and snow,
        /// a lull now and then), for the wind's sound (GameAudioWorld5).
        /// </summary>
        public float WindNow
        {
            get
            {
                if (sim == null) return 0;
                double t = sim.state.time;
                float gust = 0.55f + 0.25f * Mathf.Sin((float)t * 0.013f) + 0.15f * Mathf.Sin((float)t * 0.051f + 1.3f);
                return Mathf.Clamp01(gust + 0.35f * Mathf.Max(look.rain, look.snow));
            }
        }

        void SyncWorld5(GameState s, SiteLayout L, float alpha)
        {
            // the loading bays' traffic lights and the clock on the dock wall (WorldHallKit)
            SyncHallKit(s);
            SoundMoments(s, L);
        }

        /// <summary>The moments the world makes a sound of its own (GameAudioWorld5 plays them from lifeEvents).</summary>
        void SoundMoments(GameState s, SiteLayout L)
        {
            // a forklift crossing the middle of a door's leveller (into or out of a docked trailer): its wheels over the lip
            float lev = (float)DOCK_WALL_Z - 1.0f;
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                int side = f.z < lev ? 1 : -1;
                bool atDoor = false;
                foreach (var d in L.docks)
                    if (d.side != DockSide.north && Math.Abs(f.x - d.x) < DOOR_WIDTH / 2 && f.z > DOCK_WALL_Z - 3 && f.z < DOCK_WALL_Z + 2.5) { atDoor = true; break; }
                if (levellerSide.TryGetValue(f.id, out var was) && was != side && atDoor && Math.Abs(f.speed) > 0.1) LifeEvent(LifeSound.levellerCross, f.x, lev);
                levellerSide[f.id] = side;
            }
            // a lorry setting off after standing a while (at its door, in staging, at the barrier): the brake off and the
            // engine working
            double dt = double.IsNaN(lastStoodAt) ? 0 : Math.Max(0, Math.Min(5, s.time - lastStoodAt));
            lastStoodAt = s.time;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.pts.Count == 0 || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed) { truckStood.Remove(t.id); continue; }
                truckStood.TryGetValue(t.id, out var stood);
                bool moving = t.motion != null && Math.Abs(t.speed) > 0.25;
                if (moving)
                {
                    if (stood >= 4) LifeEvent(LifeSound.pullAway, t.pts[0].x, t.pts[0].z);
                    stood = 0;
                }
                else stood += dt;
                truckStood[t.id] = stood;
            }
            // the gate's barrier arms starting to lift
            float entry = (float)s.gate.entryOpen, exit = (float)s.gate.exitOpen;
            if (entry > 0.02f && entryWas <= 0.02f) LifeEvent(LifeSound.barrier, LANES.spine.x + 3.0, LANES.gateZ + 0.3);
            if (exit > 0.02f && exitWas <= 0.02f) LifeEvent(LifeSound.barrier, LANES.spine.x - 3.0, LANES.gateZ - 0.3);
            entryWas = entry;
            exitWas = exit;
        }
    }
}
