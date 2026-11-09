using System;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// Settings → Accessibility and what it does over the game: high contrast's ring round the control in use, Pause
    /// while reading (the controls help, Settings, the Goals page, the day report and the guided shift's cards to read
    /// stop the clock), and the larger interface sizes kept to what the window has room for. The Settings card's sound
    /// levels are here too. The sums are in Accessibility.cs.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>The ring round the focused control with high contrast on (null without it).</summary>
        VisualElement focusRing;
        readonly Accessibility.ReadingPause readingPause = new Accessibility.ReadingPause();
        /// <summary>The career Pause while reading last watched: another one starts with nothing held.</summary>
        Network readingNet;
        /// <summary>The screen the interface size was last worked out for, and the scale it gave (the setting's, or less when the window is short of room).</summary>
        Vector2Int uiScaleScreen;
        float uiScaleApplied = 1;

        /// <summary>
        /// What is open over the game for the player to read (Accessibility.PagesOpen): the controls help, Settings, the
        /// Goals page (in the panel, not collapsed, with nothing selected over it), the day report's card (reportDay with
        /// its card drawn: BuildReport draws none for a day with no record), and the guided shift's card on a step with
        /// nothing to do in the world (TutorialContext.ReadingCard). None behind the title screen. Read every frame: nothing
        /// here allocates.
        /// </summary>
        Accessibility.ReadingPages ReadingPagesOpen(Network n) => Accessibility.PagesOpen(
            runner.InTitle,
            helpOpen,
            settingsOverGame,
            tab == HudTab.goals && selected == null && !panelCollapsed,
            reportDay != null && reportBox != null && reportBox.childCount > 0,
            TutorialContext.ReadingCard(n.Active.state));

        /// <summary>Every frame, after the top bar: Pause while reading, the interface size against the window's, the focus ring.</summary>
        void UpdateAccess(Network net)
        {
            WatchReadingPause(net);
            if (Screen.width != uiScaleScreen.x || Screen.height != uiScaleScreen.y) ApplyUiScale();
            UpdateFocusRing();
        }

        // -------------------------------------------------------------------------------------------------------------
        // Pause while reading

        void WatchReadingPause(Network n)
        {
            // another career: nothing held from the last one, and on its first frame nothing counts as open, so a page open
            // from its start (the guided shift's welcome card) is a page opening on the next; by then the last career's help
            // and day report have gone (HudOverlays.Watch, later in this frame)
            bool another = n != readingNet;
            if (another)
            {
                readingNet = n;
                readingPause.Reset();
            }
            var pages = another ? Accessibility.ReadingPages.none : ReadingPagesOpen(n);
            // (a decision waiting with Pause for decisions is HudTopBar's WatchDecisionPauses, which waits for the page too)
            switch (readingPause.Step(GameSettings.PauseWhileReading, pages, runner.speed, !runner.InTitle, decisionsHeld.Count > 0))
            {
                case Accessibility.ReadingPause.Act.pause:
                    runner.SetSpeed(0);
                    break;
                case Accessibility.ReadingPause.Act.resume:
                    runner.SetSpeed(runner.ResumeSpeed);
                    break;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // High contrast's focus ring

        /// <summary>
        /// With high contrast on, a 3 px ring in the darkest blue (and a white line inside it, for a dark control) round
        /// whichever button, switch or field has the keys, drawn over everything but the hover hints and taking no room.
        /// </summary>
        void BuildFocusRing(VisualElement root)
        {
            focusRing = null;
            if (!Theme.HighContrast) return;
            focusRing = new VisualElement { name = "Focus ring", pickingMode = PickingMode.Ignore };
            focusRing.style.position = Position.Absolute;
            Theme.Border(focusRing, Theme.Focus, 3);
            Ui.Round(focusRing, Theme.RadiusSm + 3);
            var inner = new VisualElement { pickingMode = PickingMode.Ignore };
            OvFill(inner);
            Theme.Border(inner, Theme.Paper, 1);
            Ui.Round(inner, Theme.RadiusSm);
            focusRing.Add(inner);
            focusRing.style.display = DisplayStyle.None;
            root.Add(focusRing);
        }

        void UpdateFocusRing()
        {
            if (focusRing == null || focusRing.parent == null) return;
            var focused = doc.rootVisualElement?.panel?.focusController?.focusedElement as VisualElement;
            // gone with a rebuild, out of sight (behind the title screen, a closed menu) or not laid out yet: no ring
            var b = focused != null && focused.panel != null && focused.resolvedStyle.visibility == Visibility.Visible ? focused.worldBound : Rect.zero;
            if (!(b.width > 0) || !(b.height > 0) || float.IsNaN(b.x) || float.IsNaN(b.y))
            {
                BarUi.Show(focusRing, false);
                return;
            }
            var at = focusRing.parent.WorldToLocal(b);
            const float GAP = 3;
            focusRing.style.left = at.x - GAP;
            focusRing.style.top = at.y - GAP;
            focusRing.style.width = at.width + GAP * 2;
            focusRing.style.height = at.height + GAP * 2;
            BarUi.Show(focusRing, true);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Settings

        /// <summary>
        /// The Settings card's levels for each kind of sound the game makes, under Sound and Ambience: sounds placed in the
        /// world, sounds in the ear (notices, warnings, cash, clicks) and the background bed. Each 0 to 100 % in steps of 5,
        /// its value beside it; off while the sound is (and the bed's while Ambience is).
        /// </summary>
        void BuildSoundLevels(Action<string, string, VisualElement> line, bool sound)
        {
            line("World sounds", "Doors, pallets landing, reversing beepers, scanners and forklift masts, heard where they happen.", LevelSlider("worldVolume", GameSettings.WorldVolume, sound));
            line("Alerts and clicks", "Notices, warnings, cash and the buttons' clicks.", LevelSlider("alertVolume", GameSettings.AlertVolume, sound));
            line("Ambience level", null, LevelSlider("ambienceVolume", GameSettings.AmbienceVolume, sound && GameSettings.Ambience));
        }

        static VisualElement LevelSlider(string key, float value, bool enabled)
        {
            var slider = StyleTs.Range(new Slider(0, 1) { value = value }, 96, enabled);
            var shown = StyleTs.RangeValue($"{Mathf.RoundToInt(value * 100)}%");
            slider.RegisterValueChangedCallback(e =>
            {
                double v = Accessibility.LevelStep(e.newValue);
                slider.SetValueWithoutNotify((float)v);
                shown.text = $"{(int)Math.Round(v * 100)}%";
                // (written only when the level moves a step, not at every pixel of the drag)
                if (Math.Abs(v - GameSettings.Level(key)) > 1e-6) GameSettings.Set(key, v);
            });
            return StyleTs.RangeWrap(slider, shown);
        }

        /// <summary>The Interface size line's hint: what the two largest do, and the size this window has room for when that is less.</summary>
        string UiScaleHint()
        {
            string hint = "The HUD's text and panels. 125% and 150% go as far as the window has room for.";
            float chosen = GameSettings.UiScaleFactor;
            if (chosen > Accessibility.LARGE && uiScaleApplied < chosen - 0.001f) hint += $" This window has room for {Mathf.RoundToInt(uiScaleApplied * 100)}%.";
            return hint;
        }

        /// <summary>
        /// Settings → Accessibility: high contrast (from the next start), the camera's speed and Pause while reading, with a
        /// note on where the others are (Interface size under Display, Reduced motion under World, the levels under Sound).
        /// </summary>
        void BuildAccessSettings(VisualElement c, Action<string> section, Action<string, string, VisualElement> line)
        {
            section("Accessibility");
            c.Add(StyleTs.Note("Interface size is under Display, Reduced motion under World, and the level of each kind of sound under Sound."));
            string contrast = "Darker text and lines, solid panels, a ring round the control in use and bolder selection marks in the world. Takes effect the next time the game starts.";
            if (GameSettings.HighContrast != Theme.HighContrast) contrast += " Restart the game to see the change.";
            line("High contrast", contrast, StyleTs.Toggle(GameSettings.HighContrast, v => GameSettings.Set("highContrast", v)));
            double speed = GameSettings.CameraSpeed;
            double shown = Accessibility.CAMERA_SPEEDS[0].value;
            foreach (var (value, _) in Accessibility.CAMERA_SPEEDS)
                if (Math.Abs(value - speed) < Math.Abs(shown - speed)) shown = value;
            line("Camera speed", "How fast the keys, the window's edges, the wheel and the middle button pan, turn and zoom the view. Dragging the ground always follows the pointer.",
                Ui.Segmented(shown, Array.ConvertAll(Accessibility.CAMERA_SPEEDS, s => (s.value, s.label)), v => GameSettings.Set("cameraSpeed", v)));
            line("Pause while reading", "Stops the clock while the controls help, Settings, the Goals tab, the day report or a guided shift card with nothing to do in the yard is open, and carries on at the same speed once they close. A game you paused stays paused.",
                StyleTs.Toggle(GameSettings.PauseWhileReading, v => GameSettings.Set("pauseWhileReading", v)));
        }
    }
}
