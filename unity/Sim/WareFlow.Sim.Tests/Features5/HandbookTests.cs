using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using Xunit;

namespace WareFlow.Sim.Tests.Features5
{
    /// <summary>
    /// The Handbook and the advisor (round 5): every page well formed and filled from the game's own figures; the advisor
    /// offering each tip once, when its moment comes, never during the guided shift.
    /// </summary>
    public class HandbookTests
    {
        static Network Career(bool tutorial = false)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = tutorial, seed = 20481, unit = true });
            st.economy.cash = 100000;
            return new Network(new List<GameState> { st });
        }

        [Fact(DisplayName = "thirteen Handbook pages or more (later rounds add theirs), ids unique, each a title, a line and full sentences with every figure filled in")]
        public void ThePages()
        {
            var all = Handbook.Topics;
            Assert.True(all.Count >= 13);
            Assert.Equal(all.Count, all.Select(t => t.id).Distinct().Count());
            foreach (var t in all)
            {
                Assert.False(string.IsNullOrWhiteSpace(t.title));
                Assert.EndsWith(".", t.blurb);
                Assert.True(t.body.Count >= 2, t.id);
                foreach (var p in t.body)
                {
                    Assert.DoesNotContain("{", p);
                    Assert.DoesNotContain("NaN", p);
                    if (!p.StartsWith("## ")) Assert.True(p.EndsWith(".") || p.EndsWith(".\""), $"{t.id}: {p}");
                }
            }
            Assert.Same(all[0], Handbook.ById("no such page"));
            var acc = string.Join(" ", Handbook.ById("accreditation").body);
            foreach (var d in Accreditation.SCHEMES)
            {
                Assert.Contains(d.@short, acc);
                Assert.Contains(d.client, acc);
            }
            // the figures are the game's own
            Assert.Contains($"{Accreditation.VALID_DAYS} days", acc);
            Assert.Contains("$25,000", string.Join(" ", Handbook.ById("start").body));
        }

        [Fact(DisplayName = "the advisor: nothing in the first hours or the guided shift, then the Company tab, each tip once")]
        public void TipsInTurn()
        {
            var n = Career();
            var s = n.Active.state;
            var seen = new HashSet<string>();
            Assert.Null(Advisor.Next(n.States, n.progress, s, seen));
            s.day = 2;
            var t = Advisor.Next(n.States, n.progress, s, seen);
            Assert.Equal("company-tab", t.id);
            Assert.Equal("company", t.tab);
            Assert.NotNull(Handbook.Topics.FirstOrDefault(x => x.id == t.topic));
            seen.Add(t.id);
            Assert.Null(Advisor.Next(n.States, n.progress, s, seen));
            // day 3 with a good name: the accreditations
            s.day = 3;
            s.reputation = 75;
            Assert.Equal("accreditation", Advisor.Next(n.States, n.progress, s, seen).id);
            seen.Add("accreditation");
            // an audit booked: what the auditor will look at
            Assert.True(new GameCommands(() => n.Active).BookAudit("iso9001", false).ok);
            var a = Advisor.Next(n.States, n.progress, s, seen);
            Assert.Equal("audit-booked", a.id);
            Assert.Contains(Accreditation.ById("iso9001").focus, a.text);
            // the guided shift keeps the advisor quiet
            var g = Career(true);
            g.Active.state.day = 5;
            Assert.Null(Advisor.Next(g.States, g.progress, g.Active.state, new HashSet<string>()));
        }

        [Fact(DisplayName = "every tip's words, as the pictures show them, and a client's ask names the client")]
        public void EveryTip()
        {
            var n = Career();
            var s = n.Active.state;
            foreach (var id in new[] { "company-tab", "accreditation", "league", "real-business", "peak", "breaks" })
            {
                var t = Advisor.Make(id, n.States, n.progress, s, true);
                Assert.NotNull(t);
                Assert.EndsWith(".", t.text);
                Assert.NotNull(Handbook.Topics.FirstOrDefault(x => x.id == t.topic));
            }
            Assert.Equal(Advisor.IDS.Length, Advisor.IDS.Distinct().Count());
            var c = s.contracts.active.Values.First();
            c.ask = new VolumeAsk { share = 0.3, at = s.time, until = s.time + 100 };
            var ask = Advisor.Make("volume-ask", n.States, n.progress, s);
            Assert.Contains(c.client, ask.text);
            c.ask.answer = "no";
            Assert.Null(Advisor.Make("volume-ask", n.States, n.progress, s));
        }
    }
}
