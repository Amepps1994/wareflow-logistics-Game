using System;
using System.Collections.Generic;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Group2Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/devTools.test.ts: the mark a debug command leaves on a career. Whether a build offers the developer tools at
    /// all (devToolsOffered: the Vite dev server, the address's ?devtools, the desktop app's --dev-tools) is the browser
    /// and Electron shell's business, not ported.
    /// </summary>
    public class DevToolsTests
    {
        [Fact(DisplayName = "a debug command that does something marks the career for good; one that fails does not")]
        public void ADebugCommandThatDoesSomethingMarksTheCareerForGood()
        {
            var h = Create();
            Assert.True(!h.s.progress.devToolsUsed, "a new career is unmarked");
            Assert.False(h.cmd.Debug.DeliverNow("SH-none").ok);
            Assert.True(!h.s.progress.devToolsUsed, "a command that changed nothing leaves no mark");
            double cash = h.s.economy.cash;
            Assert.True(h.cmd.Debug.AddCash(5000).ok);
            Assert.True(h.s.economy.cash == cash + 5000, "the command still does its job");
            Assert.True(h.s.progress.devToolsUsed);
            // the save keeps it
            var res = SaveAndLoad(h.s);
            Assert.True(res.state.progress.devToolsUsed);
        }

        [Fact(DisplayName = "the mark is the company’s: a site opened later shares it, and a loaded network is marked if any site was")]
        public void TheMarkIsTheCompanysASiteOpenedLaterSharesItAndALoadedNetworkIsMarkedIfAnySiteWas()
        {
            var n = new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 }) });
            n.progress.level = 4;
            n.progress.xp = Levels.LEVELS[3].xp;
            n.Active.state.economy.cash = 400000;
            n.Spread(n.Active.state);
            Assert.True(n.OpenSite("riverside").ok);
            n.SwitchTo("riverside");
            Assert.True(new GameCommands(n.Active).Debug.RefillBatteries().ok);
            foreach (var s in n.States) Assert.True(s.progress.devToolsUsed, s.siteId);
            // a save where only one site's copy says so (edited, or from a build that wrote it there alone)
            var copies = Json.Parse<List<GameState>>(Json.Stringify(n.States));
            var a = copies[0];
            var b = copies[1];
            a.progress.devToolsUsed = false;
            Assert.True(new Network(new List<GameState> { a, b }).progress.devToolsUsed);
            b.progress.devToolsUsed = false;
            Assert.False(new Network(new List<GameState> { a, b }).progress.devToolsUsed);
        }
    }
}
