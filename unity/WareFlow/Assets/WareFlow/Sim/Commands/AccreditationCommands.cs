using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>The player's orders for the accreditations (round 5, new features): booking a site's audit.</summary>
    public sealed partial class GameCommands
    {
        /// <summary>
        /// Book an audit for a scheme at the site on screen (Config/Accreditation): the fee is paid now, and the auditor comes
        /// the next morning at 08:00, or unannounced on one of the next few days.
        /// </summary>
        public CommandResult BookAudit(string schemeId, bool unannounced)
        {
            var d = Accreditation.ById(schemeId);
            if (d == null) return Fail("Unknown scheme.");
            string why = AccreditationSystem.Book(Ctx(), schemeId, unannounced, out var audit);
            if (why != null) return Fail(why);
            var s = S();
            return Ok(unannounced
                ? $"{d.@short} audit booked for {s.siteName}, unannounced: the auditor will come on one of the next {Js.S(Accreditation.UNANNOUNCED_DAYS)} days. {Format.FmtMoney(d.fee)} paid."
                : $"{d.@short} audit booked for {s.siteName}: day {Format.DayOf(audit.at)}, {Format.ClockString(audit.at)} to {Format.ClockString(audit.until)}. {Format.FmtMoney(d.fee)} paid.");
        }
    }
}
