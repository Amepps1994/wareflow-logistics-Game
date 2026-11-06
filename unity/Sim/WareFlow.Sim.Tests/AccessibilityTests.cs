using WareFlow.Game;
using Xunit;
using Act = WareFlow.Game.Accessibility.ReadingPause.Act;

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
    }
}
