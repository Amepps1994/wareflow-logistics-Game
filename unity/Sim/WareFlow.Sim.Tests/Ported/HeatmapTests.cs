using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/heatmap.test.ts: the traffic heat map (systems/trafficMeter, ui-model/traffic). The meter only reads, so the
    /// game plays the same whatever happens to its record; its figures agree with what the lanes did second by second;
    /// nothing quiet glows; the record stays bounded, survives a save and drops what does not read right; the zones are the
    /// same on every site. (The floor patches' picking is the three.js layer's, not ported.)
    /// </summary>
    public class HeatmapTests
    {
        static readonly int SEC = (int)JsMath.Round(1 / TICK);

        static double ZoneValue(TrafficBucket b, string id, int k)
        {
            var z = b.zones[id];
            return z != null ? z[k] : 0;
        }

        [Fact(DisplayName = "the meter only reads: wiping its record every second leaves the game exactly as it plays with it")]
        public void TheMeterOnlyReadsWipingItsRecordEverySecondLeavesTheGameExactlyAsItPlaysWithIt()
        {
            var a = new Simulation(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 99, unit = false }));
            var b = new Simulation(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 99, unit = false }));
            for (int i = 0; i < 2 * 360 * SEC; i++)
            {
                a.Tick();
                b.Tick();
                if (i % SEC == 0) b.state.traffic = TrafficMeter.EmptyTraffic();
                if (i % 60 == 0)
                {
                    a.DrainEffects();
                    b.DrainEffects();
                }
            }
            string Strip(GameState s) => Fingerprint(Spread(s, "traffic", TrafficMeter.EmptyTraffic()));
            Assert.Equal(Strip(a.state), Strip(b.state));
        }

        [Fact(DisplayName = "its figures agree with the lanes second by second, and the record stays at six game hours")]
        public void ItsFiguresAgreeWithTheLanesSecondBySecondAndTheRecordStaysAtSixGameHours()
        {
            var h = Create(start: "classic", seed: 7);
            var zones = TrafficMeter.TrafficZones(h.L());
            var held = new Dictionary<string, double>();
            var queued = new Dictionary<string, double>();
            double Get(Dictionary<string, double> d, string k) => d.TryGetValue(k, out var v) ? v : 0;
            double want = 12 * TrafficMeter.bucketSeconds;
            // count from a bucket boundary, the way the window sums whole buckets
            h.Run(TrafficMeter.bucketSeconds - (h.s.time % TrafficMeter.bucketSeconds) + TICK);
            int start = h.s.traffic.buckets.Count;
            for (int k = 0; k < want * SEC; k++)
            {
                h.sim.Tick();
                if (k % 60 == 0) h.sim.DrainEffects();
                if ((h.s.tick - 1) % 30 != 0) continue;
                foreach (var z in zones)
                {
                    if (z.kind == TrafficZoneKind.cross) continue;
                    held[z.id] = Get(held, z.id) + (!string.IsNullOrEmpty(h.s.locks[z.id]) ? 1 : 0);
                    queued[z.id] = Get(queued, z.id) + h.s.forklifts.Values.Count(f => f.waitingFor == z.id);
                }
            }
            var bs = h.s.traffic.buckets.GetRange(start, h.s.traffic.buckets.Count - start);
            foreach (var z in zones)
            {
                if (z.kind == TrafficZoneKind.cross) continue;
                double sumHeld = bs.Sum(b => ZoneValue(b, z.id, 0));
                double sumQ = bs.Sum(b => ZoneValue(b, z.id, 1));
                // the last reading may fall in the next bucket by a tick: within a second or two
                Ok(Math.Abs(sumHeld - Get(held, z.id)) <= 2, $"{z.id} held {Js.S(sumHeld)} vs {Js.S(Get(held, z.id))}");
                Ok(Math.Abs(sumQ - Get(queued, z.id)) <= 2 * h.s.forklifts.Count, $"{z.id} queued {Js.S(sumQ)} vs {Js.S(Get(queued, z.id))}");
            }
            h.Run(8 * 360);
            Ok(h.s.traffic.buckets.Count <= TrafficMeter.keep, $"at most {TrafficMeter.keep} buckets ({h.s.traffic.buckets.Count})");
            foreach (var b in h.s.traffic.buckets) Ok(b.secs <= TrafficMeter.bucketSeconds + 1);
            var v = TrafficViews.View(h.s);
            foreach (var z in v.zones)
                foreach (var x in new[] { z.heldPct, z.queuedMin, z.jobsMin, z.went })
                    Ok(Js.Finite(x), $"{z.id} finite");
        }

        [Fact(DisplayName = "nothing quiet glows: no traffic is quiet everywhere (no NaN), one short wait is light at most, a paused game reads nothing")]
        public void NothingQuietGlows()
        {
            var h = Create(start: "classic", seed: 5);
            Quiet(h.s);
            var empty = TrafficViews.View(h.s);
            Num(empty.minutes, 0);
            foreach (var z in empty.zones)
            {
                Eq(z.band, 0);
                Num(z.heldPct, 0);
            }
            // one forklift queued for a lane for a minute (six sim seconds) in a two-hour window
            var zone = TrafficMeter.TrafficZones(h.L()).FindFirst(z => z.kind == TrafficZoneKind.aisle);
            h.s.traffic.buckets = new List<TrafficBucket> { new TrafficBucket { at = 0, secs = 720, zones = new OrderedMap<double[]> { [zone.id] = new double[] { 30, 6, 0, 2 } } } };
            var one = TrafficViews.View(h.s).zones.FindFirst(z => z.id == zone.id);
            Ok(one.band <= 1, $"one short wait reads {TrafficViews.HEAT_LABEL[one.band]}");
            // a jam: two forklifts queueing all the time
            h.s.traffic.buckets = new List<TrafficBucket> { new TrafficBucket { at = 0, secs = 720, zones = new OrderedMap<double[]> { [zone.id] = new double[] { 700, 1440, 300, 40 } } } };
            Eq(TrafficViews.View(h.s).zones.FindFirst(z => z.id == zone.id).band, 4);
            // paused: the simulation does not tick, so nothing is read
            string before = Stringify(h.s.traffic);
            h.sim.speed = 0;
            h.sim.Advance(1);
            Assert.Equal(before, Stringify(h.s.traffic));
        }

        [Fact(DisplayName = "saved and loaded: the record carries on; a damaged one is cleaned; a save from before it starts empty")]
        public void SavedAndLoadedTheRecordCarriesOnADamagedOneIsCleanedASaveFromBeforeItStartsEmpty()
        {
            var h = Create(start: "classic", seed: 3);
            h.Run(3 * TrafficMeter.bucketSeconds);
            var file = SaveJson(h.s);
            var back = Restore(file);
            Ok(back != null);
            Deep(back.state.traffic, h.s.traffic);
            var bad = (JObject)file.DeepClone();
            var buckets = (JArray)bad["state"]["traffic"]["buckets"];
            buckets.Add(new JObject { ["at"] = "x" });
            buckets.Add(JValue.CreateNull());
            buckets.Add(new JObject { ["at"] = 9, ["secs"] = 3, ["zones"] = new JObject { ["aisle:A1"] = new JArray(1, 2, "q", 4) } });
            for (int k = 0; k < 50; k++) buckets.Add(new JObject { ["at"] = 100 + k, ["secs"] = 60, ["zones"] = new JObject() });
            var cleaned = Restore(bad);
            Ok(cleaned != null);
            Ok(cleaned.state.traffic.buckets.Count <= TrafficMeter.keep);
            Ok(cleaned.state.traffic.buckets.All(b => Js.Finite(b.at) && b.zones.Values.All(z => z.All(Js.Finite))));
            var old = (JObject)file.DeepClone();
            ((JObject)old["state"]).Remove("traffic");
            Deep(Restore(old)?.state.traffic, TrafficMeter.EmptyTraffic());
            Deep(ReadTraffic(JValue.CreateNull()), TrafficMeter.EmptyTraffic());
        }

        [Fact(DisplayName = "the zones are the lanes and three stretches of cross aisle, with the same ids on every site")]
        public void TheZonesAreTheLanesAndThreeStretchesOfCrossAisleWithTheSameIdsOnEverySite()
        {
            foreach (var id in new[] { "southfield", "riverside", "eastport", "regional" })
            {
                var s = InitialState.CreateSiteState(id, new SiteOpening { seed = 1, time = 0, tick = 0, day = 1, cash = 1000, reputation = 70, progress = InitialState.CreateInitialState(new NewGameOptions { tutorial = false }).progress });
                var zones = TrafficMeter.TrafficZones(Site.GetLayout(s));
                var ids = zones.Map(z => z.id);
                Assert.Equal(new List<string> { "cross:W", "cross:M", "cross:E" }, ids.Filter(x => x.StartsWith("cross:", StringComparison.Ordinal)));
                Ok(ids.Any(x => x.StartsWith("aisle:A", StringComparison.Ordinal)), $"{id} has rack aisles");
                Ok(ids.Any(x => x.StartsWith("dock:D", StringComparison.Ordinal)), $"{id} has dock lanes");
                foreach (var z in zones) Ok(z.x1 > z.x0 && z.z1 > z.z0, $"{id} {z.id} has an area");
                Eq(new HashSet<string>(ids).Count, ids.Count, "no zone twice");
            }
        }

        [Fact(DisplayName = "the floor patches are never picked, and only the busiest zones are named on the floor", Skip = "three.js rendering: the HeatmapLayer, its pick layer and worldLabelSpecs are the renderer's (the Unity world view draws the heat map in the game assembly)")]
        public void TheFloorPatchesAreNeverPickedAndOnlyTheBusiestZonesAreNamedOnTheFloor()
        {
        }
    }
}
