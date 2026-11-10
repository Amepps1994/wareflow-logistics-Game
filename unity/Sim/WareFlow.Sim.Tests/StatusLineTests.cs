using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The line of counts under the HUD's tabs (Sim/UiModel/StatusLine): a forklift broken down or in for its service is
    /// counted apart as down, never as busy, as the busy share in MetricsSystem leaves it out.
    /// </summary>
    public class StatusLineTests
    {
        /// <summary>Every forklift idle but the first two: one at work, the other as set by the test.</summary>
        static (Forklift working, Forklift other) TwoForklifts(GameState s)
        {
            foreach (var f in s.forklifts.ValuesInPlace) f.status = ForkliftStatus.idle;
            var all = s.forklifts.Values;
            Assert.True(all.Count >= 2, "the classic building opens with two forklifts or more");
            all[0].status = ForkliftStatus.carrying;
            return (all[0], all[1]);
        }

        static string Expected(GameState s, int busy, string down)
        {
            int onSite = s.trucks.CountWhere(Helpers.IsOnSite);
            int done = s.progress.shipmentsCompleted;
            return $"{onSite} truck{(onSite == 1 ? "" : "s")} on site · {busy}/{s.forklifts.Count} forklifts busy{down} · {done} shipment{(done == 1 ? "" : "s")} done";
        }

        [Fact(DisplayName = "one truck on site and one shipment done read in the singular")]
        public void OneTruckOnSiteAndOneShipmentDoneReadInTheSingular()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            int onSite = s.trucks.CountWhere(Helpers.IsOnSite);
            s.progress.shipmentsCompleted = 1;
            string text = StatusLine.Text(s, false);
            Assert.Contains("1 shipment done", text);
            Assert.DoesNotContain("1 shipments", text);
            Assert.StartsWith(onSite == 1 ? "1 truck on site" : $"{onSite} trucks on site", text);
            s.progress.shipmentsCompleted = 2;
            Assert.Contains("2 shipments done", StatusLine.Text(s, false));
        }

        [Fact(DisplayName = "a broken forklift is counted as down in the status line, not as busy")]
        public void ABrokenForkliftIsCountedAsDownInTheStatusLineNotAsBusy()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var (_, other) = TwoForklifts(s);
            other.status = ForkliftStatus.broken;
            other.brokenUntil = s.time + 30 * SIM_SECONDS_PER_GAME_MINUTE;
            Assert.False(Maintenance.InService(s, other));
            Assert.True(StatusLine.Down(other));
            Assert.False(StatusLine.Busy(other));
            Assert.Equal(Expected(s, 1, " · 1 down"), StatusLine.Text(s, false));
        }

        [Fact(DisplayName = "a forklift in for its service is down too, and the line says nothing of down forklifts while there are none")]
        public void AForkliftInForItsServiceIsDownTooAndTheLineSaysNothingOfDownForkliftsWhileThereAreNone()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var (_, other) = TwoForklifts(s);
            Assert.Equal(Expected(s, 1, ""), StatusLine.Text(s, false));
            Assert.DoesNotContain("down", StatusLine.Text(s, false));
            // standing in for its service: broken, with the service running
            other.status = ForkliftStatus.broken;
            other.serviceUntil = s.time + SERVICE.minutes * SIM_SECONDS_PER_GAME_MINUTE;
            Assert.True(Maintenance.InService(s, other));
            Assert.Equal(Expected(s, 1, " · 1 down"), StatusLine.Text(s, false));
            // charging and idle are not busy either; the game over follows the counts
            other.status = ForkliftStatus.charging;
            other.serviceUntil = null;
            Assert.Equal(Expected(s, 1, "") + " · GAME OVER: the credit line is used up", StatusLine.Text(s, true));
        }
    }
}
