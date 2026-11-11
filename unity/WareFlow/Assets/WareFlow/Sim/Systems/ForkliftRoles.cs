namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Forklift work roles (round 7, Config.FORKLIFT_ROLE). Dispatch (TaskSystem.Run) gives a forklift on goods in only
    /// unloading, put-away, stock moves and counts, and one on goods out only picks and loads; a forklift on any work (as
    /// built) takes either. A job the player gave a forklift by hand is its own whatever its role. A site whose forklifts are
    /// all on any work dispatches as before.
    /// </summary>
    public static class ForkliftRoles
    {
        public static ForkliftRole RoleOf(Forklift f) => f?.role ?? ForkliftRole.any;

        /// <summary>Goods-out work: picking an order and loading it.</summary>
        public static bool GoodsOut(TaskType t) => t == TaskType.pick || t == TaskType.load;

        /// <summary>Does this forklift's role let dispatch give it this job?</summary>
        public static bool Takes(Forklift f, Task task)
        {
            if (task.manual && task.forkliftId == f.id) return true;
            switch (RoleOf(f))
            {
                case ForkliftRole.goodsIn: return !GoodsOut(task.type);
                case ForkliftRole.goodsOut: return GoodsOut(task.type);
                default: return true;
            }
        }

        /// <summary>
        /// Jobs of one side (goods out, or goods in) waiting with no forklift at the site whose role takes them (crewed or
        /// not): what the Needs attention line counts. 0 while some forklift takes them, or while every forklift is on any work.
        /// </summary>
        public static int Unserved(GameState s, bool goodsOut)
        {
            bool anyRole = false, served = false;
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                var r = RoleOf(f);
                if (r != ForkliftRole.any) anyRole = true;
                if (r == ForkliftRole.any || (r == ForkliftRole.goodsOut) == goodsOut) served = true;
            }
            if (!anyRole || served) return 0;
            int n = 0;
            foreach (var k in s.tasks.ValuesInPlace)
                if (k.status == TaskStatus.pending && !k.manual && GoodsOut(k.type) == goodsOut) n++;
            return n;
        }

        /// <summary>Give a forklift its side of the work. Returns why not, or null.</summary>
        public static string Set(GameState s, string forkliftId, ForkliftRole role)
        {
            var f = s.forklifts[forkliftId];
            if (f == null) return "Unknown forklift.";
            f.role = role == ForkliftRole.any ? (ForkliftRole?)null : role;
            return null;
        }
    }
}
