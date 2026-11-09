using System;

namespace WareFlow.Game
{
    /// <summary>
    /// The sums behind Settings → Accessibility and the settings beside it, with no Unity in them so the tests run them:
    /// the interface sizes and how far the two largest can go in the window there is, the camera speed and the sound
    /// levels kept in range, and when Pause while reading stops and starts the game.
    /// </summary>
    public static class Accessibility
    {
        // -------------------------------------------------------------------------------------------------------------
        // Interface size

        /// <summary>The interface sizes, smallest first: the setting's value, its label and the HUD's scale (the first three are the original's UI_SCALE).</summary>
        public static readonly (string id, string label, float factor)[] UI_SCALES =
        {
            ("compact", "90%", 0.9f),
            ("standard", "100%", 1f),
            ("large", "115%", 1.15f),
            ("larger", "125%", 1.25f),
            ("largest", "150%", 1.5f),
        };

        /// <summary>The setting's values, for reading it back (anything else is Standard).</summary>
        public static readonly string[] UI_SCALE_IDS = Array.ConvertAll(UI_SCALES, u => u.id);

        /// <summary>The largest size the original had: up to here a size is used as it is, whatever the window.</summary>
        public const float LARGE = 1.15f;

        /// <summary>The room, in the HUD's own pixels, the larger sizes leave it: the bar, the tabs, the panel and the left column fit in this.</summary>
        public const float FIT_WIDTH = 1280, FIT_HEIGHT = 720;

        /// <summary>The HUD's scale for an interface size (Standard's for one it does not know).</summary>
        public static float UiScaleFactor(string id)
        {
            foreach (var u in UI_SCALES)
                if (u.id == id) return u.factor;
            return 1f;
        }

        /// <summary>
        /// The HUD's room at the Standard size for a screen of so many pixels, with the panel scaled to a reference
        /// resolution matched between its width and height (UI Toolkit's Scale With Screen Size, Match Width Or Height:
        /// the scale is the two ratios mixed in a straight line, Mathf.Lerp in PanelSettings, not uGUI's mix in powers of
        /// two).
        /// </summary>
        public static (float width, float height) LayoutAtStandard(float screenW, float screenH, float refW, float refH, float match)
        {
            if (!(screenW > 0) || !(screenH > 0) || !(refW > 0) || !(refH > 0)) return (refW, refH);
            double m = Math.Max(0, Math.Min(1, match));
            double scale = (1 - m) * (screenW / refW) + m * (screenH / refH);
            return ((float)(screenW / scale), (float)(screenH / scale));
        }

        /// <summary>
        /// The scale the HUD is drawn at for the chosen one, given its room at the Standard size: Compact, Standard and
        /// Large as they are; 125 % and 150 % only as far as the HUD keeps <see cref="FIT_WIDTH"/> by
        /// <see cref="FIT_HEIGHT"/> of its own pixels, so the top bar and the panels never run off the window, and never
        /// less than Large.
        /// </summary>
        public static float EffectiveUiScale(float chosen, float layoutW, float layoutH)
        {
            if (!(chosen > LARGE)) return chosen;
            if (!(layoutW > 0) || !(layoutH > 0)) return chosen;
            float fits = Math.Min(layoutW / FIT_WIDTH, layoutH / FIT_HEIGHT);
            // (a pixel short, from a screen whose shape is not quite 16:9, is no reason to step down)
            if (fits >= chosen - 0.01f) return chosen;
            return Math.Max(LARGE, fits);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Camera speed and the sound levels

        /// <summary>The camera speeds offered, slowest first (1 is the game's own).</summary>
        public static readonly (double value, string label)[] CAMERA_SPEEDS = { (0.5, "0.5×"), (0.75, "0.75×"), (1, "1×"), (1.5, "1.5×"), (2, "2×") };

        public const double CAMERA_SPEED_MIN = 0.5, CAMERA_SPEED_MAX = 2;

        /// <summary>The camera speed setting kept to 0.5 to 2 (1 for anything that is not a number).</summary>
        public static double CameraSpeed(double v) => double.IsNaN(v) || double.IsInfinity(v) ? 1 : Math.Max(CAMERA_SPEED_MIN, Math.Min(CAMERA_SPEED_MAX, v));

        /// <summary>A sound level kept to 0 to 1 (full for anything that is not a number).</summary>
        public static double Level(double v) => double.IsNaN(v) || double.IsInfinity(v) ? 1 : Math.Max(0, Math.Min(1, v));

        /// <summary>A slider's level to the nearest 5 %, as the setting keeps it.</summary>
        public static double LevelStep(double v) => Math.Round(Math.Floor(Level(v) / 0.05 + 0.5) * 0.05, 2);

        // -------------------------------------------------------------------------------------------------------------
        // Pause while reading

        /// <summary>
        /// What is open over the game for the player to read, any of them at once: the controls help, Settings over the
        /// game, the Goals page, the day report and the guided shift's card on a step with nothing to do in the world.
        /// </summary>
        [Flags]
        public enum ReadingPages
        {
            none = 0,
            /// <summary>The controls help (H).</summary>
            help = 1,
            /// <summary>Settings over the game (the top bar's gear).</summary>
            settings = 2,
            /// <summary>The Goals tab's page in the panel, with nothing selected over it and the panel not collapsed.</summary>
            goals = 4,
            /// <summary>The end-of-day report's card in the left column.</summary>
            dayReport = 8,
            /// <summary>The guided shift's card on a step to read (TutorialCopy.ReadingStep): the welcome, the tab steps and growing.</summary>
            guide = 16,
        }

        /// <summary>The pages Pause while reading counts as open: none behind the title screen, whatever was left open there.</summary>
        public static ReadingPages PagesOpen(bool inTitle, bool help, bool settings, bool goals, bool dayReport, bool guide)
        {
            if (inTitle) return ReadingPages.none;
            var p = ReadingPages.none;
            if (help) p |= ReadingPages.help;
            if (settings) p |= ReadingPages.settings;
            if (goals) p |= ReadingPages.goals;
            if (dayReport) p |= ReadingPages.dayReport;
            if (guide) p |= ReadingPages.guide;
            return p;
        }

        /// <summary>
        /// Pause while reading: the game stops when a page opens over it for the player to read (<see cref="ReadingPages"/>)
        /// and goes on at the speed it had once the pages it stopped for have closed. It never fights the player: a game they
        /// had paused stays paused, and a speed they pick while a page is open stands until it closes or another page opens.
        /// A page opening with another open already is a page opening too: it pauses a game the player set running with the
        /// other one open, and that pause ends when the new page closes, with the other still open; pages opened while the
        /// game is paused for one are read in the same pause. A pause someone else holds (a decision waiting, with Pause for
        /// decisions) is held on while a page is open and left to them once it closes. Turning the setting on with a page
        /// open pauses at once; turning it off lets go.
        /// </summary>
        public sealed class ReadingPause
        {
            public enum Act { none, pause, resume }

            /// <summary>The game is paused for a page (and the speed it had is the one to go back to).</summary>
            public bool Held { get; private set; }

            /// <summary>The pages open at the last step, and the ones the pause held now is for (those it began for, and any opened since).</summary>
            ReadingPages wasOpen, heldFor;
            /// <summary>The pages the player chose to run the game with (set going again with them open), while they stay open.</summary>
            ReadingPages waivedPages;
            bool wasOn, waived;

            /// <summary>Another career on screen: whatever was held belonged to the last one.</summary>
            public void Reset()
            {
                Held = false;
                heldFor = ReadingPages.none;
                waivedPages = ReadingPages.none;
                waived = false;
            }

            /// <summary>One frame with a single page, open or not, as <see cref="Step(bool, ReadingPages, int, bool, bool)"/> takes it.</summary>
            public Act Step(bool on, bool reading, int speed, bool playing, bool othersHold) =>
                Step(on, reading ? ReadingPages.help : ReadingPages.none, speed, playing, othersHold);

            /// <summary>
            /// One frame: the setting, the pages open now (<see cref="PagesOpen"/>), the game's speed now (0 paused), whether a
            /// career is being played (not the title screen) and whether another pause is waiting. Says whether to pause, go
            /// on at the speed from before, or leave the speed alone.
            /// </summary>
            public Act Step(bool on, ReadingPages pages, int speed, bool playing, bool othersHold)
            {
                // behind the title screen nothing changes, not even what it remembers: back on the same career, a page still
                // open is not a page opening (the player's speed with it stands), one shut meanwhile is shut, and a hold is
                // let go once its pages are
                if (!playing) return Act.none;
                bool reading = pages != ReadingPages.none;
                var opened = pages & ~wasOpen;
                bool turnedOn = on && !wasOn;
                wasOpen = pages;
                wasOn = on;
                waivedPages &= pages;
                // a speed the player picked stands until its pages are shut, or another page opens
                if (!reading || turnedOn || opened != ReadingPages.none) waived = false;
                if (Held)
                {
                    // the player picked a speed: theirs until a page opens or they are all shut
                    if (speed != 0)
                    {
                        Held = false;
                        heldFor = ReadingPages.none;
                        waived = true;
                        waivedPages = pages;
                        return Act.none;
                    }
                    // a page opened while paused for another is read in the same pause
                    heldFor |= opened;
                    if (on && (pages & heldFor) != ReadingPages.none) return Act.none;
                    Held = false;
                    heldFor = ReadingPages.none;
                    return othersHold ? Act.none : Act.resume;
                }
                if (!on || !reading || waived) return Act.none;
                if ((opened != ReadingPages.none || turnedOn) && speed != 0)
                {
                    Held = true;
                    // turned on with pages open: for all of them; otherwise for the ones that opened
                    heldFor = turnedOn ? pages : opened;
                    return Act.pause;
                }
                // running with its pages open and none new: the player's choice (they set it going again, or the pause
                // for another page ended), which stands as a speed picked while held does, so a decision's pause later is
                // left to the decision
                if (speed != 0)
                {
                    waived = true;
                    waivedPages = pages;
                    return Act.none;
                }
                // a decision's pause, kept while a page is open (its own resume waits for the page); not for one the player
                // chose to run the game with
                var hold = pages & ~waivedPages;
                if (speed == 0 && othersHold && hold != ReadingPages.none)
                {
                    Held = true;
                    heldFor = hold;
                }
                return Act.none;
            }
        }
    }
}