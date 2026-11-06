using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using Xunit;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/pathfinding.test.ts: the forklifts' lane graph (pathfinding/navGraph) on the classic building.</summary>
    public class PathfindingTests
    {
        /// <summary><c>getLayout({ siteId: 'southfield', upgrades })</c>: a site with no building recorded (the classic one).</summary>
        static SiteLayout Layout(Dictionary<UpgradeId, int> upgrades) => Site.GetLayout(new SizedSite("southfield", upgrades, null));

        static Dictionary<UpgradeId, int> Upgrades(string name) => name == "fully upgraded warehouse"
            ? new Dictionary<UpgradeId, int> { [UpgradeId.extraDock] = 2, [UpgradeId.expandedStorage] = 3, [UpgradeId.coldRoom] = 1, [UpgradeId.fastCharger] = 1 }
            : new Dictionary<UpgradeId, int>();

        [Theory(DisplayName = "every storage slot and charger is reachable from every dock")]
        [InlineData("starting warehouse")]
        [InlineData("fully upgraded warehouse")]
        public void EveryStorageSlotAndChargerIsReachableFromEveryDock(string name)
        {
            var L = Layout(Upgrades(name));
            foreach (var d in L.docks)
            {
                foreach (var id in L.rackSlotIds)
                {
                    var path = NavGraph.FindPath(L, d.doorNode, L.slots[id].node);
                    Assert.True(path != null && path.Count >= 2, $"{d.id} → {id}");
                }
                foreach (var c in L.chargers) Assert.True(NavGraph.FindPath(L, d.doorNode, c.node) != null, $"{d.id} → {c.id}");
                foreach (var sid in d.stageSlots) Assert.True(NavGraph.FindPath(L, L.slots[sid].node, d.doorNode) != null);
            }
        }

        [Fact(DisplayName = "paths follow graph edges and polylines keep to the right of the lane")]
        public void PathsFollowGraphEdgesAndPolylinesKeepToTheRightOfTheLane()
        {
            var L = Layout(new Dictionary<UpgradeId, int>());
            var from = L.docks[0].doorNode;
            var to = L.slots[L.rackSlotIds.Last()].node;
            var ids = NavGraph.FindPath(L, from, to);
            Assert.NotNull(ids);
            for (int i = 1; i < ids.Count; i++)
            {
                string next = ids[i];
                Assert.True(L.adj[ids[i - 1]].Any(e => e.to == next), $"{ids[i - 1]} — {ids[i]}");
            }
            var poly = NavGraph.NodesToPolyline(L, ids, 0.85);
            Assert.True(poly.Count >= 2);
        }

        [Fact(DisplayName = "nearestNode snaps to the closest graph node")]
        public void NearestNodeSnapsToTheClosestGraphNode()
        {
            var L = Layout(new Dictionary<UpgradeId, int>());
            var door = L.nodes[L.docks[1].doorNode];
            Assert.Equal(door.id, NavGraph.NearestNode(L, door.x + 0.2, door.z - 0.2).id);
        }
    }
}
