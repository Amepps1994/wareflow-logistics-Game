using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Hire;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Commands
{
    /// <summary>Forklifts on hire (Config.Hire, HireSystem): take one on by the day, and hand it back.</summary>
    public sealed partial class GameCommands
    {
        /// <summary>
        /// The number the next forklift takes (FL-07 is 7): one past the highest on site. The same as the fleet's count plus
        /// one while the numbers run without a gap, as they always did before forklifts could go back on hire.
        /// </summary>
        static int NextForkliftNumber(GameState s)
        {
            int max = 0;
            foreach (var f in s.forklifts.ValuesInPlace)
                if (f.id != null && f.id.StartsWith("FL-") && int.TryParse(f.id.Substring(3), out int n) && n > max) max = n;
            return System.Math.Max(max, s.forklifts.Count) + 1;
        }

        /// <summary>Take a forklift on hire: on site at once, its first day billed now, an operator called in to drive it.</summary>
        public CommandResult HireForklift()
        {
            var s = S();
            var c = Ctx();
            string why = HireSystem.HireBlock(s) ?? Blockers.CreditBlocker(Helpers.CreditLeft(s), HIRE.perDay);
            if (why != null) return Fail(why);
            int n = NextForkliftNumber(s);
            var L = InitialState.SyncLayoutState(s);
            var f = PlaceNewForklift(s, L, n);
            f.homeZone = ForkliftHomeZone(ForkliftDocks(L).Count, n);
            f.@operator = "No operator";
            HireSystem.StartHire(c, f);
            StaffSystem.SyncRoster(s);
            string crew = s.staffing.roster.autoCrew ? "An operator is on the way in to drive it." : "Add an operator in the Staff tab to drive it.";
            string msg = $"{f.id} is on hire at {Format.FmtMoney(HIRE.perDay)} a day, billed a day ahead. {crew} Hand it back from its panel when the rush is over.";
            Helpers.Record(c, NotificationSeverity.info, $"{f.id} on hire", msg, new EntityRef(EntityKind.forklift, f.id), NotificationLink.upgrades);
            return Ok(msg);
        }

        /// <summary>Hand a hired forklift back, once it stands free.</summary>
        public CommandResult ReturnForklift(string id) => Of(HireSystem.Return(Ctx(), id));
    }
}
