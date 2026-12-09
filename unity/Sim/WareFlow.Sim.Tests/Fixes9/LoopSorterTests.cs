using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Conveyors;
using WareFlow.Sim.Tests.Ported;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Invariants;

namespace WareFlow.Sim.Tests.Fixes9
{
    /// <summary>
    /// The parcel hub's loop sorter is a ring (the run over the chutes from where the return leg comes on, and the leg): the
    /// last cage on the run waits for room on the leg, the leg's head for a gap on the run where it comes on. Before 2.9 the
    /// line from the doors counted only the cages going round against the loop's room, not those with a chute ahead of them,
    /// so with four doors feeding it and the chutes freeing a few at a time it could fill the ring bumper to bumper, and then
    /// nothing on it moved again for the rest of the game: the inbound doors stood "backed up" with every chute empty,
    /// staging filled with deliveries, and a delivery waiting at the gate for a staging bay kept the collections behind it
    /// on the public road (the Regional DC's flagship challenge stalled so in five runs of twelve).
    /// </summary>
    public class LoopSorterTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Cages on the ring, and past the point where the line from the doors gives way to it.</summary>
        static int OnRing(GameState s, ConveyorNet net) =>
            ConveyorSystem.OnConveyors(s).Count(p => p.loc is PalletOnConveyor c && (c.seg == LOOP || (c.seg == ROOT && c.s > net.loopEntersAt.Value - CONVEYOR.gap + 1e-6)));

        [Fact(DisplayName = "the loop sorter never fills bumper to bumper: with four doors feeding it flat out, the line from the doors holds back and the loop keeps moving")]
        public void LoopKeepsMoving()
        {
            // the Regional DC as the flagship challenge opens it: four inbound doors with a conveyor each
            var s = ChallengeSystem.Create(Challenges.ALL.First(c => c.id == "flagship"), 99);
            var h = new SimHarness(new Simulation(s));
            Quiet(s);
            var L = h.L();
            var net = ConveyorSystem.SiteConveyor(s, L);
            Assert.True(net.HasLoop);
            Assert.Equal(4, net.docks.Count);
            double places = Math.Floor((net.segments[ROOT].length - net.loopEntersAt.Value + net.segments[LOOP].length) / CONVEYOR.gap);
            // the holding rows full, so the sorters leave the chutes alone, and a cage in every chute
            FillRacks(h);
            foreach (var id in L.sortSlotIds)
            {
                var p = Factories.CreatePallet(s, "BX-M", new PalletInSlot(id));
                s.slots[id].palletId = p.id;
            }
            // each door's crew puts a cage on its boom whenever the end is clear; every three minutes the sorters' trains
            // take five cages from the bank at once, the chutes furthest along the line first
            int most = 0;
            int ticks = 0;
            int longest = 0;
            int dropped = 0;
            var still = new Dictionary<string, (double at, int since)>();
            h.Run(4 * 60 * MIN, () =>
            {
                ticks++;
                foreach (var dockId in net.docks)
                {
                    string feeder = net.feeder[dockId];
                    if (ConveyorSystem.OnConveyors(s).Any(p => p.loc is PalletOnConveyor c && c.seg == feeder && c.s < CONVEYOR.gap)) continue;
                    Factories.CreatePallet(s, "BX-M", new PalletOnConveyor { dockId = dockId, seg = feeder, s = 0, ps = 0, lane = null, held = 0 });
                }
                if (ticks % (int)Math.Round(3 * MIN / TICK) == 0)
                {
                    foreach (var id in L.sortSlotIds.OrderByDescending(id => net.chutes[id]).Where(id => !string.IsNullOrEmpty(s.slots[id].palletId)).Take(5).ToList())
                    {
                        s.pallets.Remove(s.slots[id].palletId);
                        s.slots[id].palletId = null;
                        dropped++;
                    }
                }
                most = Math.Max(most, OnRing(s, net));
                // the longest any cage on the ring stood in one place
                foreach (var p in ConveyorSystem.OnConveyors(s))
                {
                    if (!(p.loc is PalletOnConveyor c) || (c.seg != LOOP && !(c.seg == ROOT && c.s >= net.loopEntersAt.Value))) continue;
                    string key = p.id + c.seg;
                    if (still.TryGetValue(key, out var was) && Math.Abs(was.at - c.s) < 1e-9) longest = Math.Max(longest, ticks - was.since);
                    else still[key] = (c.s, ticks);
                }
                return false;
            });
            Assert.True(dropped >= 300, $"the sorters kept taking cages from the chutes ({dropped})");
            Assert.True(most <= places - 1, $"the loop always had a place free ({most} of {places} taken at most)");
            Assert.True(longest * TICK < 3 * MIN, $"nothing on the loop stood still for long ({longest * TICK / MIN:0.0} game minutes at most)");
            Assert.Empty(CheckInvariants(s));
        }
    }
}
