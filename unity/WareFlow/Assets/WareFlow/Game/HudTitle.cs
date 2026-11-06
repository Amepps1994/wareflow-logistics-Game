using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;

namespace WareFlow.Game
{
    /// <summary>
    /// The title screen (the original `components/hud/TitleScreen.tsx`) over the live world: Continue with the latest
    /// career, New game (with the guided first shift) or Quick start in a free slot, the careers in the three save slots
    /// (load, export to a file, delete), importing a save file (from this game or the original's exports), a notice when
    /// a newer version is out, Settings and Quit. When every slot is in use, a new game or an import asks which career
    /// to replace. The top bar's Menu brings it back, saving the career first.
    /// </summary>
    public sealed partial class Hud
    {
        VisualElement titleRoot, titleCard;
        bool titleDirty = true, settingsOpen;
        int confirmDelete;
        /// <summary>A new game (guided or quick) or an import waiting for the slot to replace, every slot being in use.</summary>
        (bool tutorial, string importPath)? replacing;
        string titleError, titleNotice;
        bool titleWasOpen, titleHidRest;

        static string Ago(string iso)
        {
            if (!DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)) return "";
            var m = (int)Math.Round((DateTime.UtcNow - t).TotalMinutes);
            if (m < 1) return "just now";
            if (m < 60) return $"{m} min ago";
            int h = (int)Math.Round(m / 60.0);
            if (h < 48) return $"{h} h ago";
            return t.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        }

        static string Where(SlotSummary s) => $"{Sites.SiteDef(s.siteId).@short}{(s.sites > 1 ? $" + {s.sites - 1} more site{(s.sites > 2 ? "s" : "")}" : "")}";

        static string SummaryLine(SlotSummary s) => $"Day {s.day} · {Format.ClockString(s.time)} · {Format.FmtMoney(s.cash)} · {Where(s)} · level {s.level}";

        void BuildTitle(VisualElement root)
        {
            titleRoot = new VisualElement { name = "Title screen" };
            titleRoot.style.position = Position.Absolute;
            titleRoot.style.left = 0;
            titleRoot.style.top = 0;
            titleRoot.style.right = 0;
            titleRoot.style.bottom = 0;
            titleRoot.style.backgroundColor = new Color(0.04f, 0.055f, 0.08f, 0.55f);
            titleRoot.style.alignItems = Align.Center;
            titleRoot.style.justifyContent = Justify.Center;
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.maxHeight = Length.Percent(94);
            titleCard = new VisualElement();
            titleCard.style.width = 640;
            titleCard.style.backgroundColor = new Color(0.075f, 0.09f, 0.115f, 0.97f);
            Round(titleCard, 12);
            Pad(titleCard, 22, 26);
            scroll.Add(titleCard);
            titleRoot.Add(scroll);
            root.Add(titleRoot);
            titleRoot.style.display = DisplayStyle.None;
            // (not while a slider drags: the card made again would drop it)
            GameSettings.Changed += key =>
            {
                if (key != "volume" && key != "sharpness") titleDirty = true;
            };
            // Settings over the game closes with a click beside it, as the original's dialog
            titleRoot.RegisterCallback<PointerDownEvent>(e =>
            {
                if (ReferenceEquals(e.target, titleRoot) && settingsOverGame) CloseSettingsOverGame();
            });
        }

        /// <summary>Open the title screen, on its menu or its settings (the screenshot tool).</summary>
        public void ShowTitle(bool settings)
        {
            runner.InTitle = true;
            settingsOpen = settings;
            titleDirty = true;
        }

        void UpdateTitle()
        {
            if (titleRoot == null) return;
            // Settings opened over the game (HudProfile) belongs to the title screen once that opens
            if (runner.InTitle) settingsOverGame = false;
            bool open = runner.InTitle || settingsOverGame;
            titleRoot.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            if (runner.InTitle != titleHidRest)
            {
                // the rest of the HUD (bar, tabs, panels, labels) stays out of sight behind the title screen (Settings over the game leaves it in view)
                titleHidRest = runner.InTitle;
                foreach (var child in titleRoot.parent.Children())
                    if (child != titleRoot) child.style.visibility = titleHidRest ? Visibility.Hidden : StyleKeyword.Null;
            }
            if (open && !titleWasOpen) titleDirty = true;
            titleWasOpen = open;
            if (!open || !titleDirty) return;
            titleDirty = false;
            titleCard.Clear();
            if (settingsOpen) BuildSettings(titleCard);
            else BuildMenu(titleCard);
        }

        void Refresh(string notice = null, string error = null)
        {
            titleNotice = notice;
            titleError = error;
            titleDirty = true;
        }

        void BuildMenu(VisualElement c)
        {
            // the brand
            var brand = Ui.Row(12);
            brand.style.alignItems = Align.Center;
            var cube = new VisualElement();
            cube.style.width = 34;
            cube.style.height = 34;
            cube.style.backgroundColor = Blue;
            cube.style.rotate = new Rotate(45);
            Round(cube, 6);
            cube.style.marginRight = 8;
            brand.Add(cube);
            var names = new VisualElement();
            names.Add(Ui.T("WareFlow", 30, Ink, true, false));
            names.Add(Ui.T("LOGISTICS COMMAND", 11, Muted, true, false));
            brand.Add(names);
            // the player's badge, to edit the profile, and until there is one the form to make it (HudProfile)
            bool profileForm = TitleProfileForm;
            if (!profileForm)
            {
                brand.Add(Ui.Spacer());
                brand.Add(TitleProfileChip());
            }
            c.Add(brand);
            var pitch = Ui.T("Start with a small van unit at Southfield. Dock the trucks, dispatch the forklifts, keep the racks stocked and every shipment on time, then grow into a warehouse for lorries, a distribution centre for artics, and a logistics network.", 13, Muted);
            pitch.style.marginTop = 12;
            pitch.style.marginBottom = 14;
            c.Add(pitch);
            if (profileForm) TitleProfileFormCard(c);

            var sums = runner.Summaries();
            SlotSummary latest = null;
            int used = 0;
            foreach (var s in sums)
            {
                if (s == null) continue;
                used++;
                if (!s.unreadable && (latest == null || string.CompareOrdinal(s.savedAt, latest.savedAt) > 0)) latest = s;
            }
            // Continue: the career saved last (or the one waiting behind the title screen)
            if (latest != null && replacing == null && !profileForm)
            {
                var cont = Ui.Clickable(Ui.CardBox(), () => Continue(latest.slot));
                cont.style.backgroundColor = new Color(0.15f, 0.33f, 0.91f, 0.9f);
                cont.style.marginBottom = 12;
                cont.Add(Ui.T("Continue", 17, Color.white, true, false));
                cont.Add(Ui.T(SummaryLine(latest), 13, new Color(1, 1, 1, 0.9f), false, false));
                cont.Add(Ui.T($"{(used > 1 ? $"Slot {latest.slot} · " : "")}Saved {Ago(latest.savedAt)}", 11, new Color(1, 1, 1, 0.75f), false, false));
                c.Add(cont);
            }
            // a newer version
            var u = UpdateCheck.Result;
            if (u != null)
            {
                var row = Ui.Row(8);
                row.style.alignItems = Align.Center;
                row.style.marginBottom = 10;
                var text = Ui.T(UpdateCheck.Text(u, Application.version), 12, Ink);
                Ui.Grow(text);
                row.Add(text);
                row.Add(Ui.Btn("Get it", () => Application.OpenURL(u.url), true));
                c.Add(row);
            }
            if (profileForm)
            {
                // the form stands in for the new game options until it is saved or skipped
            }
            else if (replacing != null)
            {
                var row = Ui.Row(8);
                row.style.alignItems = Align.Center;
                row.style.marginBottom = 10;
                var what = replacing.Value.importPath != null ? "the imported save" : replacing.Value.tutorial ? "your new game" : "your quick start";
                var note = Ui.T($"All {SAVE.slots} save slots are in use. Pick the career to replace with {what}.", 13, Palette.Hex("#f2c230"));
                Ui.Grow(note);
                row.Add(note);
                row.Add(Ui.Btn("Cancel", () =>
                {
                    replacing = null;
                    Refresh();
                }));
                c.Add(row);
            }
            else
            {
                // after "Replay the guided shift" in the account menu (HudProfile)
                TitleReplayNote(c);
                var grid = Ui.Row(10);
                grid.style.marginBottom = 14;
                VisualElement Option(string title, string sub, bool tutorial)
                {
                    var o = Ui.Clickable(Ui.CardBox(), () => NewGame(tutorial));
                    Ui.Grow(o);
                    o.Add(Ui.T(title, 15, Ink, true, false));
                    o.Add(Ui.T(sub, 12, Muted));
                    return o;
                }
                grid.Add(Option("New game", "With a guided first-shift mission", true));
                grid.Add(Option("Quick start", "Skip the tutorial, autopilot on", false));
                c.Add(grid);
            }
            // the save slots
            if (used > 0 && !profileForm)
            {
                c.Add(Ui.T("SAVED GAMES", 11, Muted, true, false));
                foreach (var s in sums)
                {
                    if (s == null) continue;
                    var row = Ui.CardBox();
                    row.style.marginTop = 6;
                    var head = Ui.Row(8);
                    head.style.alignItems = Align.Center;
                    var info = new VisualElement();
                    Ui.Grow(info);
                    info.Add(Ui.T($"Slot {s.slot}{(s.slot == runner.Slot && !runner.Practice ? " · playing" : "")}", 13, Ink, true, false));
                    info.Add(Ui.T(s.unreadable ? "This save could not be read." : SummaryLine(s), 12, s.unreadable ? Palette.Hex("#ff7a7a") : Muted));
                    if (!s.unreadable) info.Add(Ui.T($"Saved {Ago(s.savedAt)}{(s.devToolsUsed ? " · Developer tools used" : "")}", 11, Muted, false, false));
                    head.Add(info);
                    int slot = s.slot;
                    if (replacing != null)
                        head.Add(Ui.Btn("Replace", () => Replace(slot), true));
                    else if (confirmDelete == slot)
                    {
                        head.Add(Ui.T("Delete this career?", 12, Palette.Hex("#ff7a7a"), false, false));
                        head.Add(Ui.Btn("Cancel", () =>
                        {
                            confirmDelete = 0;
                            Refresh();
                        }));
                        var del = Ui.Btn("Delete", () =>
                        {
                            confirmDelete = 0;
                            runner.DeleteSlot(slot);
                            Refresh($"Slot {slot} deleted.");
                        });
                        del.style.backgroundColor = Palette.Hex("#c0392b");
                        head.Add(del);
                    }
                    else
                    {
                        if (!s.unreadable) head.Add(Ui.Btn("Load", () => Continue(slot)));
                        if (!s.unreadable) head.Add(Ui.Btn("Export", () => Export(slot, s)));
                        head.Add(Ui.Btn("Delete", () =>
                        {
                            confirmDelete = slot;
                            Refresh();
                        }));
                    }
                    row.Add(head);
                    c.Add(row);
                }
            }
            if (!string.IsNullOrEmpty(titleError))
            {
                var e = Ui.T(titleError, 12, Palette.Hex("#ff7a7a"));
                e.style.marginTop = 10;
                c.Add(e);
            }
            else if (!string.IsNullOrEmpty(titleNotice))
            {
                var n = Ui.T(titleNotice, 12, Palette.Hex("#5fd38d"));
                n.style.marginTop = 10;
                c.Add(n);
            }
            // the footer
            var foot = Ui.Row(8);
            foot.style.marginTop = 16;
            foot.style.alignItems = Align.Center;
            var ver = Ui.T($"WareFlow {Application.version}", 11, Muted, false, false);
            Ui.Grow(ver);
            foot.Add(ver);
            foot.Add(Ui.Btn("Import a save", Import, false, true, "Add a save exported from WareFlow"));
            foot.Add(Ui.Btn("Settings", () =>
            {
                settingsOpen = true;
                Refresh();
            }));
            foot.Add(Ui.Btn("Quit", Quit));
            c.Add(foot);
        }

        void Continue(int slot)
        {
            if (!runner.LoadSlot(slot)) Refresh(null, $"The save in slot {slot} could not be read. It was kept as it is; load another or start a new game.");
            else
            {
                titleReplay = false;
                replacing = null;
                Refresh();
            }
        }

        void NewGame(bool tutorial)
        {
            // after "Replay the guided shift", New game is the practice run: no slot taken, nothing saved, the career
            // stays as it was (where there is a career to go back to)
            if (tutorial && titleReplay && runner.Slot > 0)
            {
                titleReplay = false;
                runner.StartPractice();
                Refresh();
                return;
            }
            int slot = runner.FreeSlot();
            if (slot == 0)
            {
                replacing = (tutorial, null);
                Refresh();
                return;
            }
            titleReplay = false;
            runner.StartNew(tutorial, slot);
            Refresh();
        }

        void Replace(int slot)
        {
            var r = replacing.Value;
            replacing = null;
            if (r.importPath != null) ImportInto(r.importPath, slot);
            else
            {
                runner.StartNew(r.tutorial, slot);
                Refresh();
            }
        }

        void Import()
        {
            var path = WinFileDialog.Open("Import a WareFlow save");
            if (string.IsNullOrEmpty(path)) return;
            int slot = runner.FreeSlot();
            if (slot == 0)
            {
                replacing = (false, path);
                Refresh();
                return;
            }
            ImportInto(path, slot);
        }

        void ImportInto(string path, int slot)
        {
            var why = runner.ImportFile(path, slot);
            if (why != null) Refresh(null, why);
            else Refresh($"Imported into slot {slot}: pick Load to carry on with it.");
        }

        void Export(int slot, SlotSummary s)
        {
            var name = $"wareflow-{Sites.SiteDef(s.siteId).@short.ToLowerInvariant().Replace(' ', '-')}-day{s.day}.json";
            var to = WinFileDialog.Save($"Export the save in slot {slot}", name);
            if (string.IsNullOrEmpty(to)) return;
            if (runner.ExportSlot(slot, to)) Refresh($"Slot {slot} exported to {to}.");
            else Refresh(null, "The save could not be exported.");
        }

        void Quit()
        {
            runner.OpenTitle();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ------------------------------------------------------------------ settings

        void BuildSettings(VisualElement c)
        {
            var head = Ui.Row(8);
            head.style.alignItems = Align.Center;
            var title = Ui.T("Settings", 22, Ink, true, false);
            Ui.Grow(title);
            head.Add(title);
            head.Add(Ui.Btn("Done", () =>
            {
                settingsOpen = false;
                settingsOverGame = false;
                settingsConfirmReset = false;
                Refresh();
            }, true));
            c.Add(head);
            void Section(string name)
            {
                var t = Ui.T(name.ToUpperInvariant(), 11, Muted, true, false);
                t.style.marginTop = 14;
                t.style.marginBottom = 4;
                c.Add(t);
            }
            void Line(string label, string hint, VisualElement control)
            {
                var row = Ui.Row(10);
                row.style.alignItems = Align.Center;
                row.style.marginTop = 6;
                var text = new VisualElement();
                Ui.Grow(text);
                text.Add(Ui.T(label, 13, Ink, false, false));
                if (hint != null) text.Add(Ui.T(hint, 11, Muted));
                row.Add(text);
                row.Add(control);
                c.Add(row);
            }
            VisualElement Toggle(string key, bool value) => Ui.Segmented(value, new[] { (true, "On"), (false, "Off") }, v => GameSettings.Set(key, v));
            VisualElement Choice(string key, string value, (string id, string label)[] options) => Ui.Segmented(value, options, v => GameSettings.Set(key, v));

            Section("Sound");
            Line("Sound", null, Toggle("sound", GameSettings.Sound));
            var vol = new Slider(0, 1) { value = GameSettings.Volume };
            vol.style.width = 200;
            vol.RegisterValueChangedCallback(e => GameSettings.Set("volume", Math.Round(e.newValue, 2)));
            Line("Volume", null, vol);
            Line("Yard ambience", "The yard's background sound", Toggle("ambience", GameSettings.Ambience));
            c.Add(SoundCreditsView.Build());
            Section("World");
            Line("Labels", "Chips over trucks and forklifts: the busy ones, all of them, or only what you select", Choice("labels", GameSettings.Labels, new[] { ("smart", "Smart"), ("all", "All"), ("off", "Off") }));
            Line("Cutaway", "The walls and roof come away close in or for something inside", Choice("cutaway", GameSettings.Cutaway, new[] { ("auto", "Auto"), ("on", "Always"), ("off", "Never") }));
            Line("Edge scrolling", "Pan when the pointer touches the screen edge.", Toggle("edgePan", GameSettings.EdgePan));
            Line("Reduced motion", "The camera jumps instead of gliding, and fewer UI animations. Also follows the system setting.", Toggle("reducedMotion", GameSettings.ReducedMotion));
            Line("Day and night", "Off keeps the early afternoon light", Toggle("dayNight", GameSettings.DayNight));
            Line("Weather", "Rain, snow and fog in the world (the weather still affects the work)", Toggle("weather", GameSettings.Weather));
            Section("Game");
            Line("Pause for decisions", "Stops the clock when an event needs your call, and carries on once you decide.", Toggle("pauseForDecisions", GameSettings.PauseForDecisions));
            Line("Pause in the background", "On: pauses when you switch to another window and carries on when you come back. Off: keeps running while the window can be seen (on a second monitor, say); a minimized window always stops.", Toggle("pauseInBackground", GameSettings.PauseInBackground));
            Line("Check for updates", "Look for a newer version when the game starts", Toggle("updateCheck", GameSettings.UpdateCheck));
            Line("Day report", "A summary of each day when it closes at midnight.", Toggle("dayReport", GameSettings.DayReport));
            Section("Display");
            Line("Interface size", null, Choice("uiScale", GameSettings.UiScale, new[] { ("compact", "Compact"), ("standard", "Standard"), ("large", "Large") }));
            Line("Graphics", "Ultra and High draw sharper, softer shadows. Balanced and Low draw the world at a lower resolution, Low without shadows or reflections: for integrated graphics and older laptops.", Choice("graphics", GameSettings.Graphics, new[] { ("ultra", "Ultra"), ("high", "High"), ("balanced", "Balanced"), ("low", "Low") }));
            Line("Upscaling", "AMD FSR 1 draws the world at a lower resolution and scales it up sharply, for more frames a second. It works on any graphics card.", Choice("upscaler", GameSettings.Upscaler, new[] { ("auto", "Auto"), ("fsr", "AMD FSR"), ("off", "Off") }));
            Line("Render scale", "The world's resolution as a share of the display's: lower is faster.", Ui.Segmented(GameSettings.RenderScale, System.Array.ConvertAll(GameSettings.RENDER_SCALES, v => (v, $"{v}%")), v => GameSettings.Set("renderScale", v)));
            // the upscaler's sharpening, 0 to 100 % in steps of 5, its value beside it; off with no upscaler, and (unlike the
            // original, whose upscalers sharpen at 100 % too) while the world is drawn at full resolution, where FSR does not run
            var sharp = Ui.Row(8);
            var sharpSlider = new Slider(0, 1) { value = GameSettings.Sharpness };
            sharpSlider.style.width = 160;
            var sharpShown = Ui.T($"{Mathf.RoundToInt(GameSettings.Sharpness * 100)}%", 12, Ink, true, false);
            sharpSlider.SetEnabled(GameSettings.Upscaler != "off" && GraphicsQuality.RenderScale < 0.999f);
            sharpSlider.RegisterValueChangedCallback(e =>
            {
                double v = Math.Round(Math.Floor(e.newValue / 0.05 + 0.5) * 0.05, 2);
                sharpSlider.SetValueWithoutNotify((float)v);
                GameSettings.Set("sharpness", v);
                sharpShown.text = $"{(int)Math.Round(v * 100)}%";
            });
            sharp.Add(sharpSlider);
            sharp.Add(sharpShown);
            Line("Sharpness", "How much the upscaler sharpens; 50% is the strength AMD and NVIDIA tune around.", sharp);
            Line("Vest colours", "Standard: orange operators, lime checkers, blue clerks, yellow sorters. Distinct: orange, white, blue and dark grey, told apart by brightness as well as hue, for colour-blind players. The Staff tab shows a role icon beside everyone either way.",
                Choice("vestPalette", GameSettings.VestPalette, new[] { ("standard", "Standard"), ("distinct", "Distinct") }));
            Line("Frame rate", "Lower it to keep a laptop cool", Ui.Segmented(GameSettings.FrameCap, new[] { (0, "Display"), (60, "60"), (30, "30") }, v => GameSettings.Set("frameCap", v)));
            Line("Frame counter", null, Toggle("showFps", GameSettings.ShowFps));
            BuildWindowSettings(c);
            BuildControlsSettings(c);
            // the operations settings belong to the site on screen, each site keeping its own (with a career behind the title screen)
            if (runner.Slot > 0)
            {
                var st = runner.Net.Active.state;
                var ops = st.settings;
                Section($"Operations at {Sites.SiteDef(st.siteId).@short}");
                c.Add(Ui.T("Each site keeps its own autopilot, job priority, forklifts per door and charge level. These apply to the site on screen.", 11, Muted));
                bool tutorial = st.tutorial != null && st.tutorial.active;
                Line("Yard autopilot", tutorial ? "Turns on when the tutorial ends." : "Assigns free docks to waiting trucks. When storage is full it moves a stuck delivery to staging to let an outbound truck in, or sends it away if staging is full too. Your own orders always win.",
                    Ui.Segmented(ops.autopilot, new[] { (true, "On"), (false, "Off") }, v =>
                    {
                        runner.Commands.SetAutopilot(v);
                        Refresh();
                    }));
                Line("Job priority", "Which work forklifts pick first when both are waiting.",
                    Ui.Segmented(ops.taskPolicy, new[] { (TaskPolicy.balanced, "Balanced"), (TaskPolicy.inbound, "Inbound"), (TaskPolicy.outbound, "Outbound") }, v =>
                    {
                        runner.Commands.SetTaskPolicy(v);
                        Refresh();
                    }));
                Line("Forklifts per door", "Two is a relay: one at the door while the other puts the pallet away and comes back, so trucks turn round sooner. One leaves the door idle between trips but keeps the cross aisle calmer with a big fleet.",
                    Ui.Segmented(ops.forkliftsPerDoor == 1 ? 1 : 2, new[] { (2, "Two"), (1, "One") }, v =>
                    {
                        runner.Commands.SetForkliftsPerDoor(v);
                        Refresh();
                    }));
                // 10 to 60 % in steps of 5, its value beside it
                var charge = Ui.Row(8);
                var slider = new Slider(10, 60) { value = (float)ops.chargeThreshold };
                slider.style.width = 160;
                var shown = Ui.T($"{Js.S(ops.chargeThreshold)}%", 12, Ink, true, false);
                slider.RegisterValueChangedCallback(e =>
                {
                    double v = Math.Floor(e.newValue / 5 + 0.5) * 5;
                    slider.SetValueWithoutNotify((float)v);
                    runner.Commands.SetChargeThreshold(v);
                    shown.text = $"{Js.S(runner.Net.Active.state.settings.chargeThreshold)}%";
                });
                charge.Add(slider);
                charge.Add(shown);
                Line("Auto-charge below", "Forklifts head to a charger after their job.", charge);
            }
            // the developer tools and the saved game (HudProfile)
            BuildAdvancedSettings(c, Section, Line);
            var where = Ui.T($"Saves and settings are kept in {GameRunner.SaveDir}", 11, Muted);
            where.style.marginTop = 16;
            c.Add(where);
        }
    }
}
