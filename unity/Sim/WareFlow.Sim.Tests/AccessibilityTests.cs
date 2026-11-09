using WareFlow.Game;
using Xunit;
using Act = WareFlow.Game.Accessibility.ReadingPause.Act;
using Pages = WareFlow.Game.Accessibility.ReadingPages;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// Settings → Accessibility's sums with no Unity in them (Game/Accessibility.cs): the interface sizes and how far the
    /// two largest go in the window there is, the camera speed and sound levels kept in range, and Pause while reading,
    /// which stops the game for a page and never fights a pause or a speed the player chose.
    /// </summary>
    public class AccessibilityTests
    {
        // ------------------------------------------------------------------------------------------------------------
        // Interface size

        [Fact(DisplayName = "the interface sizes are the original's three and 125 % and 150 %, and a size the game does not know is Standard")]
        public void TheInterfaceSizes()
        {
            Assert.Equal(0.9f, Accessibility.UiScaleFactor("compact"));
            Assert.Equal(1f, Accessibility.UiScaleFactor("standard"));
            Assert.Equal(1.15f, Accessibility.UiScaleFactor("large"));
            Assert.Equal(1.25f, Accessibility.UiScaleFactor("larger"));
            Assert.Equal(1.5f, Accessibility.UiScaleFactor("largest"));
            Assert.Equal(1f, Accessibility.UiScaleFactor("huge"));
            Assert.Equal(1f, Accessibility.UiScaleFactor(null));
            Assert.Equal(new[] { "compact", "standard", "large", "larger", "largest" }, Accessibility.UI_SCALE_IDS);
        }

        [Fact(DisplayName = "Compact, Standard and Large are used as they are, whatever the window")]
        public void TheOriginalSizesAreNeverChanged()
        {
            foreach (var f in new[] { 0.9f, 1f, 1.15f })
            {
                Assert.Equal(f, Accessibility.EffectiveUiScale(f, 1920, 1080));
                Assert.Equal(f, Accessibility.EffectiveUiScale(f, 900, 500));
                Assert.Equal(f, Accessibility.EffectiveUiScale(f, 0, 0));
            }
        }

        [Fact(DisplayName = "on a 16:9 screen the HUD lays out in about 1920 × 1080 at Standard, so 125 % and 150 % are used in full")]
        public void TheLargerSizesFitA169Screen()
        {
            foreach (var (w, h) in new[] { (1920f, 1080f), (1366f, 768f), (1600f, 900f), (2560f, 1440f), (3840f, 2160f) })
            {
                var room = Accessibility.LayoutAtStandard(w, h, 1920, 1080, 0.5f);
                Assert.InRange(room.width, 1918f, 1922f);
                Assert.InRange(room.height, 1078f, 1082f);
                Assert.Equal(1.25f, Accessibility.EffectiveUiScale(1.25f, room.width, room.height));
                Assert.Equal(1.5f, Accessibility.EffectiveUiScale(1.5f, room.width, room.height));
            }
        }

        [Fact(DisplayName = "on a short or narrow window 150 % stops where the HUD keeps 1280 × 720 of its own, and never below Large")]
        public void TheLargerSizesStopWhereTheWindowRunsOut()
        {
            // an ultrawide 2560 × 1080: the HUD's room at Standard is about 2194 × 926 (UI Toolkit's straight-line match:
            // 2560 / 1.1667 and 1080 / 1.1667), short of 720 at 150 %
            var ultra = Accessibility.LayoutAtStandard(2560, 1080, 1920, 1080, 0.5f);
            Assert.Equal(2194.2857f, ultra.width, 1);
            Assert.Equal(925.7143f, ultra.height, 1);
            float f = Accessibility.EffectiveUiScale(1.5f, ultra.width, ultra.height);
            Assert.Equal(ultra.height / Accessibility.FIT_HEIGHT, f, 4);
            Assert.True(f > 1.25f && f < 1.5f);
            Assert.True(ultra.width / f >= Accessibility.FIT_WIDTH - 0.01f && ultra.height / f >= Accessibility.FIT_HEIGHT - 0.01f);
            // 16:10: short of width at 150 %
            var tall = Accessibility.LayoutAtStandard(1920, 1200, 1920, 1080, 0.5f);
            Assert.Equal(1818.9474f, tall.width, 1);
            Assert.Equal(1136.8421f, tall.height, 1);
            f = Accessibility.EffectiveUiScale(1.5f, tall.width, tall.height);
            Assert.Equal(tall.width / Accessibility.FIT_WIDTH, f, 4);
            // a window with no room for more than Standard still gets Large
            Assert.Equal(1.15f, Accessibility.EffectiveUiScale(1.5f, 1100, 700));
            Assert.Equal(1.15f, Accessibility.EffectiveUiScale(1.25f, 1100, 700));
            // nothing laid out yet: the size as chosen
            Assert.Equal(1.5f, Accessibility.EffectiveUiScale(1.5f, 0, 0));
        }

        // ------------------------------------------------------------------------------------------------------------
        // Camera speed and the sound levels

        [Fact(DisplayName = "the camera speed is kept to 0.5 to 2 and the sound levels to 0 to 1, each full or standard when it is not a number")]
        public void SpeedsAndLevelsStayInRange()
        {
            Assert.Equal(1, Accessibility.CameraSpeed(1));
            Assert.Equal(0.5, Accessibility.CameraSpeed(0.1));
            Assert.Equal(2, Accessibility.CameraSpeed(9));
            Assert.Equal(1.5, Accessibility.CameraSpeed(1.5));
            Assert.Equal(1, Accessibility.CameraSpeed(double.NaN));
            Assert.Equal(1, Accessibility.CameraSpeed(double.PositiveInfinity));
            Assert.Equal(new[] { 0.5, 0.75, 1, 1.5, 2 }, System.Array.ConvertAll(Accessibility.CAMERA_SPEEDS, s => s.value));
            Assert.Equal(1, Accessibility.Level(1));
            Assert.Equal(0, Accessibility.Level(-0.3));
            Assert.Equal(1, Accessibility.Level(4));
            Assert.Equal(0.35, Accessibility.Level(0.35));
            Assert.Equal(1, Accessibility.Level(double.NaN));
            Assert.Equal(0.35, Accessibility.LevelStep(0.3611));
            Assert.Equal(0.4, Accessibility.LevelStep(0.376));
            Assert.Equal(0, Accessibility.LevelStep(0.01));
            Assert.Equal(1, Accessibility.LevelStep(0.99));
        }

        // ------------------------------------------------------------------------------------------------------------
        // Pause while reading

        [Fact(DisplayName = "with the setting off a page never stops the game")]
        public void OffDoesNothing()
        {
            var p = new Accessibility.ReadingPause();
            Assert.Equal(Act.none, p.Step(false, false, 2, true, false));
            Assert.Equal(Act.none, p.Step(false, true, 2, true, false));
            Assert.Equal(Act.none, p.Step(false, true, 2, true, false));
            Assert.Equal(Act.none, p.Step(false, false, 2, true, false));
            Assert.False(p.Held);
        }

        [Fact(DisplayName = "a page opening pauses a running game, and its closing carries on at the speed it had")]
        public void APagePausesAndCarriesOn()
        {
            var p = new Accessibility.ReadingPause();
            Assert.Equal(Act.none, p.Step(true, false, 4, true, false));
            Assert.Equal(Act.pause, p.Step(true, true, 4, true, false));
            Assert.True(p.Held);
            Assert.Equal(Act.none, p.Step(true, true, 0, true, false));
            Assert.Equal(Act.none, p.Step(true, true, 0, true, false));
            Assert.Equal(Act.resume, p.Step(true, false, 0, true, false));
            Assert.False(p.Held);
            Assert.Equal(Act.none, p.Step(true, false, 4, true, false));
        }

        [Fact(DisplayName = "a game the player paused stays paused when a page opens and closes")]
        public void APlayersPauseStays()
        {
            var p = new Accessibility.ReadingPause();
            Assert.Equal(Act.none, p.Step(true, false, 0, true, false));
            Assert.Equal(Act.none, p.Step(true, true, 0, true, false));
            Assert.False(p.Held);
            Assert.Equal(Act.none, p.Step(true, false, 0, true, false));
        }

        [Fact(DisplayName = "a speed the player picks with the page open stands: no second pause, nothing done when it closes")]
        public void APlayersSpeedStands()
        {
            var p = new Accessibility.ReadingPause();
            p.Step(true, false, 1, true, false);
            Assert.Equal(Act.pause, p.Step(true, true, 1, true, false));
            // Space while the help is open
            Assert.Equal(Act.none, p.Step(true, true, 1, true, false));
            Assert.False(p.Held);
            // paused again by hand and running again: still theirs
            Assert.Equal(Act.none, p.Step(true, true, 0, true, false));
            Assert.Equal(Act.none, p.Step(true, true, 2, true, false));
            Assert.Equal(Act.none, p.Step(true, false, 2, true, false));
            // the next page pauses again
            Assert.Equal(Act.pause, p.Step(true, true, 2, true, false));
        }

        [Fact(DisplayName = "turning the setting on with a page open pauses at once, and turning it off lets the game go on")]
        public void TheSettingSwitchedWithAPageOpen()
        {
            var p = new Accessibility.ReadingPause();
            Assert.Equal(Act.none, p.Step(false, true, 2, true, false));
            Assert.Equal(Act.pause, p.Step(true, true, 2, true, false));
            Assert.Equal(Act.resume, p.Step(false, true, 0, true, false));
            Assert.False(p.Held);
            Assert.Equal(Act.none, p.Step(false, true, 2, true, false));
        }

        [Fact(DisplayName = "a decision's pause is kept while a page is open, and left to the decision when the page closes")]
        public void ADecisionsPauseIsLeftToIt()
        {
            var p = new Accessibility.ReadingPause();
            // paused for a decision, then the help opens: held on (no second pause), so the decision settled does not carry on
            Assert.Equal(Act.none, p.Step(true, false, 0, true, true));
            Assert.Equal(Act.none, p.Step(true, true, 0, true, true));
            Assert.True(p.Held);
            Assert.Equal(Act.none, p.Step(true, true, 0, true, false));
            Assert.True(p.Held);
            // the page closes with the decision settled: carry on
            Assert.Equal(Act.resume, p.Step(true, false, 0, true, false));
            // paused for a page, a decision arrives and is still open when the page closes: the decision keeps it
            var q = new Accessibility.ReadingPause();
            q.Step(true, false, 2, true, false);
            Assert.Equal(Act.pause, q.Step(true, true, 2, true, false));
            Assert.Equal(Act.none, q.Step(true, true, 0, true, true));
            Assert.Equal(Act.none, q.Step(true, false, 0, true, true));
            Assert.False(q.Held);
        }

        [Fact(DisplayName = "behind the title screen nothing is done; back on the same career a page shut meanwhile carries on")]
        public void TheTitleScreen()
        {
            var p = new Accessibility.ReadingPause();
            p.Step(true, false, 2, true, false);
            Assert.Equal(Act.pause, p.Step(true, true, 2, true, false));
            Assert.Equal(Act.none, p.Step(true, false, 0, false, false));
            Assert.True(p.Held);
            Assert.Equal(Act.resume, p.Step(true, false, 0, true, false));
            // another career: nothing held from the last one
            p.Step(true, false, 2, true, false);
            Assert.Equal(Act.pause, p.Step(true, true, 2, true, false));
            p.Reset();
            Assert.False(p.Held);
            Assert.Equal(Act.none, p.Step(true, false, 0, true, false));
        }

        [Fact(DisplayName = "the pages that pause are the controls help, Settings over the game, the Goals page, the day report and a guided-shift card to read, any of them at once, and none behind the title screen")]
        public void ThePagesThatPause()
        {
            Assert.Equal(Pages.none, Accessibility.PagesOpen(false, false, false, false, false, false));
            Assert.Equal(Pages.help, Accessibility.PagesOpen(false, true, false, false, false, false));
            Assert.Equal(Pages.settings, Accessibility.PagesOpen(false, false, true, false, false, false));
            Assert.Equal(Pages.goals, Accessibility.PagesOpen(false, false, false, true, false, false));
            Assert.Equal(Pages.dayReport, Accessibility.PagesOpen(false, false, false, false, true, false));
            Assert.Equal(Pages.guide, Accessibility.PagesOpen(false, false, false, false, false, true));
            Assert.Equal(Pages.goals | Pages.dayReport | Pages.guide, Accessibility.PagesOpen(false, false, false, true, true, true));
            Assert.Equal(Pages.none, Accessibility.PagesOpen(true, true, true, true, true, true));
        }

        [Fact(DisplayName = "a page opening while another is open pauses a game the player set running, and its closing lets it run on though the other is still open")]
        public void ASecondPagePausesAndLetsGo()
        {
            var p = new Accessibility.ReadingPause();
            p.Step(true, Pages.none, 2, true, false);
            // the guided shift's card to read pauses; the player runs the game on with it open
            Assert.Equal(Act.pause, p.Step(true, Pages.guide, 2, true, false));
            Assert.Equal(Act.none, p.Step(true, Pages.guide, 2, true, false));
            Assert.False(p.Held);
            // the help over it: paused for the help
            Assert.Equal(Act.pause, p.Step(true, Pages.guide | Pages.help, 2, true, false));
            Assert.True(p.Held);
            Assert.Equal(Act.none, p.Step(true, Pages.guide | Pages.help, 0, true, false));
            // the help shut, the card still up: back to the speed the player chose for it
            Assert.Equal(Act.resume, p.Step(true, Pages.guide, 0, true, false));
            Assert.False(p.Held);
            Assert.Equal(Act.none, p.Step(true, Pages.guide, 2, true, false));
            // the day report at midnight with the card still up: a page of its own
            Assert.Equal(Act.pause, p.Step(true, Pages.guide | Pages.dayReport, 2, true, false));
            Assert.Equal(Act.resume, p.Step(true, Pages.guide, 0, true, false));
        }

        [Fact(DisplayName = "pages opened while paused for another are read in the same pause, which ends only once they are all shut")]
        public void PagesOpenedWhilePausedShareThePause()
        {
            var p = new Accessibility.ReadingPause();
            p.Step(true, Pages.none, 4, true, false);
            Assert.Equal(Act.pause, p.Step(true, Pages.dayReport, 4, true, false));
            // Goals opened from the paused game, then the report closed: still paused, for the Goals page
            Assert.Equal(Act.none, p.Step(true, Pages.dayReport | Pages.goals, 0, true, false));
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 0, true, false));
            Assert.True(p.Held);
            // one page shut as another opens, in the same frame: the same pause
            Assert.Equal(Act.none, p.Step(true, Pages.help, 0, true, false));
            Assert.True(p.Held);
            Assert.Equal(Act.resume, p.Step(true, Pages.none, 0, true, false));
            Assert.False(p.Held);
        }

        [Fact(DisplayName = "a game the player set running with a page open is theirs: a decision's pause then is left to the decision, which carries on once settled")]
        public void RunningWithAPageOpenADecisionsPauseIsTheDecisions()
        {
            var p = new Accessibility.ReadingPause();
            // paused by hand, Goals opened, then running again with Goals still open
            Assert.Equal(Act.none, p.Step(true, Pages.none, 0, true, false));
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 0, true, false));
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 2, true, false));
            // a decision pauses it, and is settled with Goals still open: not held, so the decision's own resume goes ahead
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 0, true, true));
            Assert.False(p.Held);
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 0, true, false));
            Assert.False(p.Held);
            // the same after another page's pause ended with Goals still open
            var q = new Accessibility.ReadingPause();
            q.Step(true, Pages.none, 2, true, false);
            Assert.Equal(Act.pause, q.Step(true, Pages.goals, 2, true, false));
            Assert.Equal(Act.none, q.Step(true, Pages.goals, 2, true, false));
            Assert.Equal(Act.pause, q.Step(true, Pages.goals | Pages.dayReport, 2, true, false));
            Assert.Equal(Act.resume, q.Step(true, Pages.goals, 0, true, false));
            Assert.Equal(Act.none, q.Step(true, Pages.goals, 2, true, false));
            Assert.Equal(Act.none, q.Step(true, Pages.goals, 0, true, true));
            Assert.False(q.Held);
        }

        [Fact(DisplayName = "a page opened during a decision's pause holds it for that page only, not for the page the player chose to run with")]
        public void ADecisionsPauseOverAChosenPageIsHeldOnlyForTheNewPage()
        {
            var p = new Accessibility.ReadingPause();
            p.Step(true, Pages.none, 2, true, false);
            Assert.Equal(Act.pause, p.Step(true, Pages.goals, 2, true, false));
            // the player runs the game with Goals open
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 2, true, false));
            // a decision pauses it; the help opens over it, and is closed again
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 0, true, true));
            Assert.False(p.Held);
            Assert.Equal(Act.none, p.Step(true, Pages.goals | Pages.help, 0, true, true));
            Assert.True(p.Held);
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 0, true, true));
            Assert.False(p.Held);
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 0, true, true));
            Assert.False(p.Held);
            // the decision settled with Goals still open: not held, so the decision's own resume goes ahead
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 0, true, false));
            Assert.False(p.Held);
        }

        [Fact(DisplayName = "back from the title screen to the same career, a page still open is not a page opening: the speed the player chose with it stands")]
        public void BackFromTheTitleAPageStillOpenDoesNotPauseAgain()
        {
            var p = new Accessibility.ReadingPause();
            p.Step(true, Pages.none, 2, true, false);
            Assert.Equal(Act.pause, p.Step(true, Pages.goals, 2, true, false));
            // the player runs the game on with Goals open
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 2, true, false));
            Assert.False(p.Held);
            // the title screen (the HUD counts no page behind it), then back
            Assert.Equal(Act.none, p.Step(true, Pages.none, 2, false, false));
            Assert.Equal(Act.none, p.Step(true, Pages.goals, 2, true, false));
            Assert.False(p.Held);
            // a page that opens later still pauses
            Assert.Equal(Act.pause, p.Step(true, Pages.goals | Pages.help, 2, true, false));
        }

        [Fact(DisplayName = "opening and shutting pages fast never leaves the game paused: each time they are all shut it carries on at the speed it had")]
        public void FastPagesNeverLeaveTheGamePaused()
        {
            var p = new Accessibility.ReadingPause();
            int speed = 4;
            p.Step(true, Pages.none, speed, true, false);
            var frames = new[] { Pages.goals, Pages.none, Pages.goals, Pages.none, Pages.help, Pages.goals, Pages.none, Pages.dayReport | Pages.goals, Pages.none, Pages.guide, Pages.none };
            foreach (var open in frames)
            {
                // as the HUD applies it: pause to 0, resume to the speed from before
                var act = p.Step(true, open, speed, true, false);
                if (act == Act.pause) speed = 0;
                else if (act == Act.resume) speed = 4;
                Assert.Equal(open == Pages.none ? 4 : 0, speed);
                Assert.Equal(open != Pages.none, p.Held);
            }
        }
    }
}
