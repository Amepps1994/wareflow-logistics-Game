using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group4Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Invariants;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/saves.test.ts: the save format, its migrations and the repairs a load makes (src/game/save/saveSystem.ts, its
    /// storage-free part, which is Sim/Save/SaveSystem.cs). The original's tests of the save slots in the browser's
    /// localStorage (slots, Continue, backups, import and export, claims, device settings) are not here: where the Unity
    /// game keeps its saves and settings is Game/GameRunner.cs and Game/GameSettings.cs, outside the simulation.
    /// </summary>
    public class SavesTests
    {
        [Fact]
        public void ASaveRoundTripsThroughJson()
        {
            var h = Create();
            h.Run(200, () =>
            {
                AutoResolve(h);
                return false;
            });
            var settings = DefaultSettings();
            settings["volume"] = 0.3;
            var file = SaveJson(h.s, settings);
            var res = SaveSystem.RestoreSave(file);
            Assert.NotNull(res);
            Assert.Equal(h.s.time, res.state.time);
            Assert.Equal(h.s.economy.cash, res.state.economy.cash);
            var a = res.state.trucks.Keys;
            var b = h.s.trucks.Keys;
            a.SortOrdinal();
            b.SortOrdinal();
            Assert.Equal(b, a);
            Assert.Equal(h.s.pallets.Count, res.state.pallets.Count);
            Assert.Equal(0.3, (double)res.settings["volume"]);
        }

        [Fact]
        public void OlderSavesAreMigratedForwardAndMissingFieldsFilledIn()
        {
            var h = Create();
            var file = SaveJson(h.s);
            file["version"] = 1;
            var st = (JObject)file["state"];
            foreach (var f in Values(st["forklifts"]))
            {
                f.Remove("parkedAt");
                f.Remove("idleSince");
            }
            st.Remove("lowStockAlerted");
            st.Remove("lastQueueAlert");
            // from before clients collected the stock they left
            foreach (var sh in Values(st["shipments"])) sh.Remove("collection");
            var res = SaveSystem.RestoreSave(file);
            Assert.True(res != null, "v1 save accepted");
            foreach (var f in res.state.forklifts.Values)
            {
                var j = (JObject)Fixture.ToJson(f);
                Assert.True(j.ContainsKey("parkedAt") && j.ContainsKey("idleSince"));
            }
            Assert.NotNull(res.state.lowStockAlerted);
            Assert.True(res.state.shipments.Count > 0);
            foreach (var sh in res.state.shipments.Values) Assert.False(sh.collection, $"{sh.id} is an order of the site's");
            Assert.Equal(SAVE.version, res.state.schema);
            // from before the forklifts-per-door setting: two, as it always was
            var old = SaveJson(h.s);
            ((JObject)old["state"]["settings"]).Remove("forkliftsPerDoor");
            Assert.Equal(2, SaveSystem.RestoreSave(old).state.settings.forkliftsPerDoor);
        }

        [Fact]
        public void ASaveFromBeforeFeesWereKeptApartLoadsWithNoneAndBooksTheNextOne()
        {
            var h = Create();
            var file = SaveJson(h.s);
            var economy = (JObject)file["state"]["economy"];
            economy.Remove("feesToday");
            economy.Remove("feesTotal");
            var res = SaveSystem.RestoreSave(file);
            Assert.Equal(0, res.state.economy.feesToday);
            Assert.Equal(0, res.state.economy.feesTotal);
            var sim = new Network(new List<GameState> { res.state }).Active;
            Assert.True(new GameCommands(sim).TrainShift(ShiftId.day).ok);
            Assert.True(sim.state.economy.feesToday > 0, "a number, not NaN");
            Assert.Equal(sim.state.economy.feesToday, sim.state.economy.feesTotal);
        }

        [Fact]
        public void ASaveFromBeforeBookedWagesWereKeptApartLoadsWithTheWagesBookedSoFarThatDay()
        {
            var h = Create();
            h.Run(600);
            double paid = h.s.economy.wagesPaidToday;
            Assert.True(paid > 0, "the set-up: wages on the books");
            var file = SaveJson(h.s);
            ((JObject)file["state"]["economy"]).Remove("wagesPaidToday");
            var res = SaveSystem.RestoreSave(file);
            Assert.True(paid == res.state.economy.wagesPaidToday, "not $0 until midnight");
        }

        [Fact]
        public void ADecisionSavedBeforeItsPaidOptionCarriedAPriceGetsItBackFromTheLabel()
        {
            var h = Create();
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.dockFault);
            Assert.NotNull(ev);
            var file = SaveJson(h.s);
            var events = (JArray)file["state"]["events"];
            JObject saved = null;
            foreach (var e in events) if ((string)e["id"] == ev.id) saved = (JObject)e;
            foreach (var o in (JArray)saved["options"]) ((JObject)o).Remove("cost");
            var res = SaveSystem.RestoreSave(file);
            var back = res.state.events.FindFirst(e => e.id == ev.id);
            Assert.Equal((double?)DOCK_REPAIR.cost, back.options.FindFirst(o => o.id == "repair")?.cost);
            Assert.Null(back.options.FindFirst(o => o.id == "schedule")?.cost);
        }

        [Fact]
        public void SavesFromANewerVersionOrWithABrokenStateAreRefused()
        {
            var h = Create();
            var file = SaveJson(h.s);
            var newer = (JObject)file.DeepClone();
            newer["version"] = SAVE.version + 1;
            Assert.Null(SaveSystem.RestoreSave(newer));
            var broken = (JObject)file.DeepClone();
            broken["state"] = new JObject { ["nonsense"] = true };
            Assert.Null(SaveSystem.RestoreSave(broken));
            // restoreSave('not a save') and restoreSave(null): a value that is not a save object at all
            Assert.Null(SaveSystem.RestoreSave((JToken)"not a save"));
            Assert.Null(SaveSystem.RestoreSave((JToken)null));
        }

        [Fact]
        public void AHandEditedSaveWithTheWrongKindsOfValuesLoadsWithThosePartsMadeGoodAndRuns()
        {
            var h = Create(seed: 5);
            h.Run(60);
            var file = SaveJson(h.s);
            var st = (JObject)file["state"];
            st["progress"] = null;
            st["events"] = null;
            st["notifications"] = null;
            st["stalls"] = "none";
            st["economy"]["cash"] = "40000";
            st["economy"]["revenueTotal"] = null; // what JSON makes of Infinity
            st["day"] = "three";
            st["tutorial"] = 7;
            st["settings"] = new JArray();
            st["scheduler"]["nextEventAt"] = "soon";
            var trucks = (JObject)st["trucks"];
            string gone = null;
            foreach (var p in trucks.Properties()) gone = p.Name;
            trucks[gone] = null;
            string text = Text(file);
            // checkSaveText(text).ok: a text of this version, small enough, that restoreSave accepts
            Assert.True(SaveSystem.RestoreSave(text) != null, "it is still recognisably a save");
            var res = SaveSystem.RestoreSave(Parse(text));
            Assert.NotNull(res);
            var s = res.state;
            Assert.True(Js.Finite(s.economy.cash), "cash is a number again, not \"40000\" (which would grow into $NaN)");
            Assert.Equal(0, s.economy.revenueTotal);
            Assert.Equal(1, s.day);
            Fixture.Same(new JObject { ["level"] = 1, ["xp"] = 0, ["xpCurve"] = Levels.XP_CURVE.version, ["shipmentsCompleted"] = 0, ["devToolsUsed"] = false }, s.progress, "the progress");
            Assert.Empty(s.events);
            Assert.Empty(s.notifications);
            Assert.NotNull(s.stalls);
            Assert.False(s.tutorial.active);
            Assert.True(s.settings.autopilot);
            // typeof nextEventAt === 'number': a C# double always is; "soon" must not have come through as NaN
            Assert.True(Js.Finite(s.scheduler.nextEventAt));
            Assert.False(s.trucks.ContainsKey(gone), "a nulled truck is dropped rather than left to crash the yard");
            // and the game it describes can be played: the world builds, runs for a few minutes and the cash stays a number
            var all = new List<GameState> { s };
            all.AddRange(res.others);
            var net = new Network(all, res.selectedSite);
            for (int i = 0; i < JsMath.Round(300 / TICK); i++) net.Active.Tick();
            Assert.True(Js.Finite(net.Active.state.economy.cash));
            Assert.True(net.Active.state.time > 299);
        }

        [Fact]
        public void ASaveWithARackedPalletAndADockedTruckNulledLoadsWithNothingStillPointingAtThemAndTheSlotTakesStockAgain()
        {
            var h = Create(seed: 5);
            h.Run(60);
            var file = SaveJson(h.s);
            var st = (JObject)file["state"];
            const string slotId = "R-1-1-1";
            string pallet = (string)st["slots"][slotId]["palletId"];
            JObject truck = Values(st["trucks"]).FindFirst(t => (string)t["status"] == "unloading");
            Assert.True(!string.IsNullOrEmpty(pallet) && truck != null && ((JArray)truck["cargo"]).Count > 0, "the set-up: a pallet in that rack slot and an inbound truck at a door with pallets still aboard");
            string truckId = (string)truck["id"];
            st["pallets"][pallet] = null;
            st["trucks"][truckId] = null;
            var res = SaveSystem.RestoreSave(Parse(Text(file)));
            Assert.NotNull(res);
            var gone = new HashSet<string> { pallet, truckId };
            foreach (var c in (JArray)truck["cargo"]) gone.Add((string)c);
            bool Stale(string id) => !string.IsNullOrEmpty(id) && gone.Contains(id);
            void NothingPointsAtThem(GameState s)
            {
                foreach (var x in s.slots.Values) Assert.True(!Stale(x.palletId) && !Stale(x.reservedBy), "a slot still holds what is gone");
                foreach (var k in s.tasks.Values) Assert.True(!Stale(k.palletId) && !Stale(k.truckId), $"{k.id} still works on what is gone");
                foreach (var d in s.docks.Values) Assert.True(!Stale(d.truckId) && !d.queue.Any(Stale), $"{d.id} still waits for the truck");
                foreach (var t in s.trucks.Values) Assert.True(!t.cargo.Any(Stale));
                foreach (var f in s.forklifts.Values) Assert.True(!Stale(f.carried));
                foreach (var sh in s.shipments.Values)
                {
                    Assert.True(!sh.palletIds.Any(Stale), $"{sh.id} still lists a pallet that is gone");
                    bool over = sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled || sh.status == ShipmentStatus.inTransit;
                    if (!string.IsNullOrEmpty(sh.truckId) && s.trucks[sh.truckId] == null) Assert.True(over, $"{sh.id} is {sh.status}, waiting on a truck that is gone");
                }
                Assert.True(!s.stalls.Any(Stale) && !Stale(s.gate.entryTruck));
            }
            var s0 = res.state;
            NothingPointsAtThem(s0);
            Assert.True(s0.slots[slotId].palletId == null, "the rack slot is free, not taken for the rest of the career");
            Assert.True(s0.docks[(string)truck["assignedDock"]].status == DockStatus.available, "the door the truck stood at is free");
            Assert.True(s0.shipments[(string)truck["shipmentId"]].status == ShipmentStatus.cancelled, "its delivery is over, like one whose truck was turned away");
            // the slot can be used: a forklift with a pallet on its hands is sent there, and the pallet lands
            var all = new List<GameState> { s0 };
            all.AddRange(res.others);
            var net = new Network(all, res.selectedSite);
            var cmd = new GameCommands(net.Active);
            var ns = net.Active.state;
            // (one carrying it: a forklift backing away from a pallet it has just put down is refused, as in the game)
            Forklift Carrier() => ns.forklifts.Values.FindFirst(x => !string.IsNullOrEmpty(x.carried) && !string.IsNullOrEmpty(x.taskId) && ns.tasks[x.taskId]?.palletId == x.carried);
            var fl = Carrier();
            for (int i = 0; fl == null && i < JsMath.Round(120 / TICK); i++)
            {
                net.Active.Tick();
                fl = Carrier();
            }
            Assert.True(fl != null, "a forklift with a pallet on its hands");
            string pid = ns.tasks[fl.taskId].palletId;
            var r = cmd.ForkliftStoreAt(fl.id, slotId);
            Assert.True(r.ok, $"the slot takes a pallet again: {r.message}");
            bool landed = false;
            for (int i = 0; i < JsMath.Round(600 / TICK); i++)
            {
                net.Active.Tick();
                landed = landed || net.Active.state.slots[slotId].palletId == pid;
            }
            Assert.True(landed, "the pallet was put in the slot");
            var after = net.Active.state;
            NothingPointsAtThem(after);
            Assert.True(Js.Finite(after.economy.cash));
        }

        [Fact]
        public void APalletLiftedOffATruckThatHasSinceLeftIsStillCarriedToItsRackSlotAfterALoad()
        {
            var h = Create();
            // the last pallet comes off TRK-2481, which drives off while the forklift is still on its way to the racks
            Task Carrying() => h.s.tasks.Values.FindFirst(k => k.type == TaskType.unload && k.status == TaskStatus.active && k.truckId == "TRK-2481" && h.s.pallets[k.palletId ?? ""]?.loc is PalletOnForklift);
            Assert.True(h.Run(600, () => h.s.trucks["TRK-2481"]?.cargo.Count == 0 && Carrying() != null), "the set-up: the last pallet on the forks");
            var task = Carrying();
            string slot = task.destSlot;
            var file = SaveJson(h.s);
            // saved once the truck has left the map
            ((JObject)file["state"]["trucks"]).Remove("TRK-2481");
            foreach (var d in Values(file["state"]["docks"])) if ((string)d["truckId"] == "TRK-2481") d["truckId"] = null;
            var s = SaveSystem.RestoreSave(file).state;
            // it used to drop the job, so the pallet was set down in a staging lane and its rack slot let go
            var kept = s.tasks[task.id];
            Assert.True(kept != null, "the job is kept");
            Assert.True(kept.truckId == null, "and no longer points at the truck");
            Assert.Equal(task.id, s.forklifts[task.forkliftId].taskId);
            Assert.Equal(task.id, s.slots[slot].reservedBy);
            var net = new Network(new List<GameState> { s });
            for (int i = 0; i < JsMath.Round(120 / TICK) && s.slots[slot].palletId != task.palletId; i++) net.Active.Tick();
            Assert.True(s.slots[slot].palletId == task.palletId, "the pallet lands in its rack slot");
        }

        [Fact]
        public void AVersion4SaveBeforeStaffTheYardTractorAndStorageStrategiesLoadsWithACrewOnDuty()
        {
            var h = Create();
            h.Run(30);
            var file = SaveJson(h.s);
            file["version"] = 4;
            var st = (JObject)file["state"];
            foreach (var k in new[] { "staff", "staffing", "yard", "slotting" }) st.Remove(k);
            foreach (var f in Values(st["forklifts"])) f.Remove("driverId");
            var res = SaveSystem.RestoreSave(file);
            Assert.True(res != null, "it loads");
            Assert.Equal(SAVE.version, res.state.schema);
            Assert.Equal(SlottingStrategy.nearest, res.state.slotting.strategy);
            Assert.Null(res.state.yard.tractor);
            Assert.True(res.state.forklifts.Values.All(f => !string.IsNullOrEmpty(f.driverId) && res.state.staff[f.driverId]?.status == StaffStatus.working));
        }

        /// <summary>
        /// The original's second half saves the career to two slots and reads the title screen's summary of each
        /// (saveSummary(n).devToolsUsed), which is the save's own <c>progress.devToolsUsed</c>; the slots and their summaries
        /// are the Unity game's (Game/GameRunner.cs), so here the mark is read off the save file and the loaded career.
        /// </summary>
        [Fact]
        public void ASaveFromBeforeTheDeveloperToolsMarkLoadsUnmarkedAMarkedCareerSaysSoOnItsSavedGame()
        {
            var h = Create();
            var file = SaveJson(h.s);
            ((JObject)file["state"]["progress"]).Remove("devToolsUsed");
            Assert.False(SaveSystem.RestoreSave(file).state.progress.devToolsUsed);
            file["state"]["progress"]["devToolsUsed"] = "yes";
            Assert.False(SaveSystem.RestoreSave(file).state.progress.devToolsUsed, "only a real true counts");
            var unmarked = SaveJson(h.s);
            Assert.False((bool)unmarked["state"]["progress"]["devToolsUsed"]);
            Assert.False(SaveSystem.RestoreSave(unmarked).state.progress.devToolsUsed);
            h.cmd.Debug.AddCash(1000);
            var marked = SaveJson(h.s);
            Assert.True((bool)marked["state"]["progress"]["devToolsUsed"], "the title screen shows Developer tools used");
            Assert.True(SaveSystem.RestoreSave(marked).state.progress.devToolsUsed);
        }

        [Fact]
        public void ACageInTheHandsOfASorterWhoIsGoneOrNotPushingItIsSetDownInARowAsTheSaveLoadsItsBookingCleared()
        {
            var h = Create(start: "unit");
            Quiet(h.s);
            var s = h.s;
            var L = Layout.Site.GetLayout(s);
            var stocked = s.pallets.Values.FindFirst(p => p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack);
            string from = stocked.loc is PalletInSlot fs ? fs.slotId : "";
            s.slots[from].palletId = null;
            stocked.loc = new PalletWithStaff("ST-999");
            string booked = L.rackSlotIds.FindFirst(id => string.IsNullOrEmpty(s.slots[id].palletId) && string.IsNullOrEmpty(s.slots[id].reservedBy));
            s.slots[booked].reservedBy = "push:ST-999";
            int before = s.pallets.Count;
            var res = SaveSystem.RestoreSave(SaveJson(s));
            var p0 = res.state.pallets[stocked.id];
            Assert.True(p0 != null, "the cage is kept");
            Assert.Equal("slot", p0.loc.kind);
            Assert.Equal(before, res.state.pallets.Count);
            Assert.False(res.state.slots.Values.Any(st => st.reservedBy?.StartsWith("push:", StringComparison.Ordinal) == true));
            Assert.Empty(CheckInvariants(res.state));
        }
    }
}
