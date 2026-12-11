using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Audit10
{
    /// <summary>
    /// Audit 2.10, Audit day: the growing players kept signing clients and buying forklifts through the auditor's day, and
    /// nothing in the game asked a player not to. The evening before an announced audit the site is now told to get ready
    /// (hold off new clients, forklifts and building work until the auditor has left); the scripted players follow it.
    /// </summary>
    public class AuditEveTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        static Network Career()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true });
            st.economy.cash = 200000;
            return new Network(new List<GameState> { st });
        }

        static int Eves(GameState s) => s.notifications.Count(x => x.title.StartsWith("The ISO 9001 auditor comes to"));

        [Fact(DisplayName = "the evening before an announced audit the site is told once to get ready, and the audit counts as watched from then until the auditor leaves")]
        public void TheEveningBefore()
        {
            var n = Career();
            var s = n.Active.state;
            Assert.True(new GameCommands(() => n.Active).BookAudit("iso9001", false).ok);
            var a = AccreditationSystem.AuditAt(n.progress, s.siteId);
            double eve = AccreditationSystem.EveOf(a);
            // 08:00 the next morning, so the eve is 18:00 today
            Assert.Equal(18, Format.HourOf(eve), 6);
            Assert.Equal(Format.DayOf(a.at) - 1, Format.DayOf(eve));
            s.time = eve - 0.3;
            n.CheckAccreditation();
            Assert.Equal(0, Eves(s));
            Assert.Null(AccreditationSystem.Watched(n.progress, s.siteId, s.time));
            // the check runs once a sim second: the look that falls in the eve's first second tells the site, later ones do not
            s.time = eve + 0.7;
            n.CheckAccreditation();
            Assert.Equal(1, Eves(s));
            Assert.Contains("Hold off new clients", s.notifications[0].body);
            s.time = eve + 1.7;
            n.CheckAccreditation();
            Assert.Equal(1, Eves(s));
            Assert.Same(a, AccreditationSystem.Watched(n.progress, s.siteId, s.time));
            // on the floor, and done with
            s.time = a.at + HOUR;
            Assert.Same(a, AccreditationSystem.Watched(n.progress, s.siteId, s.time));
            s.time = a.until + 1;
            Assert.Null(AccreditationSystem.Watched(n.progress, s.siteId, s.time));
        }

        [Fact(DisplayName = "an unannounced audit gives no warning: it is watched only once the auditor is on the floor")]
        public void UnannouncedGivesNoWarning()
        {
            var n = Career();
            var s = n.Active.state;
            Assert.True(new GameCommands(() => n.Active).BookAudit("iso9001", true).ok);
            var a = AccreditationSystem.AuditAt(n.progress, s.siteId);
            for (double t = a.at - 20 * HOUR; t < a.at; t += 1)
            {
                s.time = t;
                n.CheckAccreditation();
            }
            Assert.Equal(0, Eves(s));
            Assert.Null(AccreditationSystem.Watched(n.progress, s.siteId, a.at - 1));
            Assert.Same(a, AccreditationSystem.Watched(n.progress, s.siteId, a.at + 1));
        }
    }
}
