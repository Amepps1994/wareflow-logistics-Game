using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>The data model reads and writes the TypeScript game's JSON shapes: tagged unions, ordered maps, optional members.</summary>
    public class JsonTests
    {
        static GameState Sample()
        {
            var s = new GameState { schema = 11, seed = 20481, rng = -1895486529, time = 12.5, tick = 375, day = 1, siteId = "southfield", siteName = "Southfield" };
            s.pallets["P-1"] = new Pallet { id = "P-1", sku = "BX-M", units = 60, recordedUnits = 60, lot = "L-870", loc = new PalletInSlot("R-0-0-0"), shipmentId = null, taskId = null, variant = 0.5 };
            s.pallets["P-2"] = new Pallet { id = "P-2", sku = "PCL-M", units = 40, recordedUnits = 40, lot = "L-871", loc = new PalletOnConveyor { dockId = "N1", seg = "N1-feed", s = 3.5, ps = 3.2, lane = null, held = 0 }, sorted = true };
            s.trucks["TRK-2481"] = new Truck { id = "TRK-2481", kind = TruckKind.van, direction = TruckDirection.inbound, status = TruckStatus.approaching, goal = new TruckGoalDock("D2"), pts = new List<Vec2> { new Vec2(1, 2), new Vec2(3, 4) }, fromSide = -1, exitSide = 1, stall = null };
            s.forklifts["FL-01"] = new Forklift { id = "FL-01", @operator = "Dana Brooks", status = ForkliftStatus.moving, steps = new List<ForkliftStep> { new StepDrive { path = new List<Vec2> { new Vec2(0, 0) } }, new StepAcquire { zone = "D2", wait = new Vec2(1, 1), hold = true }, new StepPick() }, chargeAfterJob = false };
            s.staff["ST-001"] = new StaffMember { id = "ST-001", role = StaffRole.sorter, shift = ShiftId.day, status = StaffStatus.working, post = new PostSort(3), trait = StaffTraitId.sharpEye };
            s.upgrades[UpgradeId.buyForklift] = 2;
            s.metrics.delayToday[DelayCause.dock] = 12.5;
            s.metrics.repToday = new Dictionary<ReputationCause, double> { [ReputationCause.@short] = -4 };
            s.locks["D2"] = "FL-01";
            s.locks["aisle-0"] = "FL-02";
            s.locks.Remove("D2");
            s.locks["D1"] = "FL-03";
            s.staffing.roster.counts[ShiftId.day] = new Dictionary<FloorRole, int> { [FloorRole.@operator] = 2, [FloorRole.checker] = 1 };
            return s;
        }

        [Fact]
        public void TaggedUnionsWriteTheirKindAndReadBack()
        {
            var json = Json.Stringify(Sample());
            var o = JObject.Parse(json);
            Assert.Equal("slot", (string)o["pallets"]["P-1"]["loc"]["kind"]);
            Assert.Equal("R-0-0-0", (string)o["pallets"]["P-1"]["loc"]["slotId"]);
            Assert.Equal("conveyor", (string)o["pallets"]["P-2"]["loc"]["kind"]);
            Assert.Equal("dock", (string)o["trucks"]["TRK-2481"]["goal"]["kind"]);
            Assert.Equal("acquire", (string)o["forklifts"]["FL-01"]["steps"][1]["op"]);
            Assert.Equal("sort", (string)o["staff"]["ST-001"]["post"]["kind"]);
            Assert.Equal(3, (int)o["staff"]["ST-001"]["post"]["slot"]);

            var back = Json.Parse<GameState>(json);
            Assert.IsType<PalletInSlot>(back.pallets["P-1"].loc);
            Assert.Equal("R-0-0-0", ((PalletInSlot)back.pallets["P-1"].loc).slotId);
            Assert.IsType<PalletOnConveyor>(back.pallets["P-2"].loc);
            Assert.Equal("D2", ((TruckGoalDock)back.trucks["TRK-2481"].goal).dockId);
            Assert.IsType<StepAcquire>(back.forklifts["FL-01"].steps[1]);
            Assert.True(((StepAcquire)back.forklifts["FL-01"].steps[1]).hold);
            Assert.IsType<StepPick>(back.forklifts["FL-01"].steps[2]);
            Assert.Equal(3, ((PostSort)back.staff["ST-001"].post).slot);
        }

        [Fact]
        public void EnumsAreTheOriginalStringLiterals()
        {
            var o = JObject.Parse(Json.Stringify(Sample()));
            Assert.Equal("van", (string)o["trucks"]["TRK-2481"]["kind"]);
            Assert.Equal("approaching", (string)o["trucks"]["TRK-2481"]["status"]);
            Assert.Equal("sharpEye", (string)o["staff"]["ST-001"]["trait"]);
            Assert.Equal(2, (int)o["upgrades"]["buyForklift"]);
            Assert.Equal(12.5, (double)o["metrics"]["delayToday"]["dock"]);
            Assert.Equal(-4, (double)o["metrics"]["repToday"]["short"]);
            Assert.Equal(2, (int)o["staffing"]["roster"]["counts"]["day"]["operator"]);
        }

        [Fact]
        public void OptionalMembersAreLeftOutWhenUnset()
        {
            var o = JObject.Parse(Json.Stringify(Sample()));
            var p1 = (JObject)o["pallets"]["P-1"];
            Assert.Null(p1["sorted"]);
            Assert.True(p1.ContainsKey("shipmentId"));
            Assert.Equal(JTokenType.Null, p1["shipmentId"].Type);
            Assert.True((bool)o["pallets"]["P-2"]["sorted"]);
            Assert.Null(((JObject)o["trucks"]["TRK-2481"])["appointment"]);
            Assert.Null(((JObject)o)["building"]);
            Assert.Null(((JObject)o["progress"])["daily"]);
        }

        [Fact]
        public void OrderedMapsKeepInsertionOrderThroughRemovalAndJson()
        {
            var s = Sample();
            Assert.Equal(new[] { "aisle-0", "D1" }, s.locks.Keys);
            var json = Json.Stringify(s);
            var back = Json.Parse<GameState>(json);
            Assert.Equal(new[] { "aisle-0", "D1" }, back.locks.Keys);
            Assert.Equal(new[] { "P-1", "P-2" }, back.pallets.Keys);
            Assert.Null(back.pallets["missing"]);
            Assert.Equal(json, Json.Stringify(back));
        }

        [Fact]
        public void ChargeAfterJobReadsAStringOrABoolean()
        {
            var a = Json.Parse<Forklift>("{\"id\":\"FL-01\",\"chargeAfterJob\":\"CH-1\"}");
            Assert.Equal("CH-1", a.chargeAfterJobCharger);
            Assert.True(a.chargeAfterJobSet);
            var b = Json.Parse<Forklift>("{\"id\":\"FL-01\",\"chargeAfterJob\":true}");
            Assert.True(b.chargeAfterJobAny);
            var c = Json.Parse<Forklift>("{\"id\":\"FL-01\",\"chargeAfterJob\":false}");
            Assert.False(c.chargeAfterJobSet);
        }
    }
}
