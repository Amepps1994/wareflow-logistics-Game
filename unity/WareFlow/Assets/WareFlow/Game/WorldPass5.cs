using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// World pass 5 (November 2026)'s frame hook: what it adds that moves, after the round 4 world (SyncWorld4). The
    /// people's life layer runs inside WorldPeople's own sync (WorldPeopleLife); the hall's kit is built with the shell
    /// (WorldHallKit).
    /// </summary>
    public sealed partial class WorldView
    {
        void SyncWorld5(GameState s, SiteLayout L, float alpha)
        {
            // the loading bays' traffic lights and the clock on the dock wall (WorldHallKit)
            SyncHallKit(s);
        }
    }
}
