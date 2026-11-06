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
        /// Pause while reading: the game stops when a full page or a dialog opens over it (the controls help, Settings over
        /// the game) and goes on at the speed it had once that closes. It never fights the player: a game they had paused
        /// stays paused, and a speed they pick while the page is open stands until the page closes. A pause someone else
        /// holds (a decision waiting, with Pause for decisions) is held on while the page is open and left to them once it
        /// closes. Turning the setting on with a page open pauses at once; turning it off lets go.
        /// </summary>
        public sealed class ReadingPause
        {
            public enum Act { none, pause, resume }

            /// <summary>The game is paused for the page (and the speed it had is the one to go back to).</summary>
            public bool Held { get; private set; }

            bool wasReading, wasOn, waived;

            /// <summary>Another career on screen: whatever was held belonged to the last one.</summary>
            public void Reset()
            {
                Held = false;
                waived = false;
            }

            /// <summary>
            /// One frame: the setting, whether a page is open, the game's speed now (0 paused), whether a career is being
            /// played (not the title screen) and whether another pause is waiting. Says whether to pause, go on at the
            /// speed from before, or leave the speed alone.
            /// </summary>
            public Act Step(bool on, bool reading, int speed, bool playing, bool othersHold)
            {
                bool opened = reading && !wasReading, turnedOn = on && !wasOn;
                wasReading = reading;
                wasOn = on;
                if (!reading || turnedOn) waived = false;
                // behind the title screen nothing changes; back on the same career a hold is let go once the page is shut
                if (!playing) return Act.none;
                if (Held)
                {
                    // the player picked a speed: theirs until the page closes
                    if (speed != 0)
                    {
                        Held = false;
                        waived = true;
                        return Act.none;
                    }
                    if (on && reading) return Act.none;
                    Held = false;
                    return othersHold ? Act.none : Act.resume;
                }
                if (!on || !reading || waived) return Act.none;
                if ((opened || turnedOn) && speed != 0)
                {
                    Held = true;
                    return Act.pause;
                }
                // a decision's pause, kept while the page is open (its own resume waits for the page)
                if (speed == 0 && othersHold) Held = true;
                return Act.none;
            }
        }
    }
}
