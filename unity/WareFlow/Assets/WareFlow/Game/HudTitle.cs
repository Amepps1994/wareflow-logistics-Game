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
        /// <summary>New game's difficulty (DIFFICULTY) and its seed as typed (blank: a new one), for New game and Quick start alike.</summary>
        Difficulty newDifficulty = Difficulty.standard;

        /// <summary>New game's books: the real business (Config/Business), the default from round 4, or the classic ones.</summary>
        bool newBusiness = true;
        string newSeedText = "";

        /// <summary>The seed typed at New game: a whole number, or null for a new one.</summary>
        int? NewSeed() => int.TryParse((newSeedText ?? "").Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : (int?)null;
        string titleError, titleNotice;
        bool titleWasOpen, titleHidRest;
        /// <summary>The card's frame (it scrolls when the card is taller than the window) and the title screen's wash behind it.</summary>
        ScrollView TsScroll;
        StyleTs.Wash TsWash;
        /// <summary>The wash is up (the title screen) rather than the dialog's dim (Settings over the game); null before the first frame.</summary>
        bool? TsWashOn;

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
            // TitleScreen .backdrop: a pale wash over the world, 24 px clear of the window's edges (UpdateTitle swaps it
            // for TopBar's .dialogBackdrop dim when Settings opens over the game)
            TsWash = new StyleTs.Wash();
            titleRoot.Add(TsWash);
            titleRoot.style.alignItems = Align.Center;
            titleRoot.style.justifyContent = Justify.Center;
            Pad(titleRoot, 24, 24);
            // the card's frame is the scroll view itself, so its thin bar runs inside the rounded card (TsFrame)
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.overflow = Overflow.Hidden;
            StyleTs.Scrollbar(scroll);
            TsScroll = scroll;
            titleCard = new VisualElement();
            scroll.Add(titleCard);
            titleRoot.Add(scroll);
            TsFrame(false);
            titleRoot.RegisterCallback<GeometryChangedEvent>(_ => TsFitFrame());
            root.Add(titleRoot);
            titleRoot.style.display = DisplayStyle.None;
            // (not while a slider drags: the card made again would drop it)
            titleSettingsChanged = key =>
            {
                if (!GameSettings.FromSlider(key)) titleDirty = true;
            };
            GameSettings.Changed += titleSettingsChanged;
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
            challengesOpen = false;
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
            if (open && TsWashOn != runner.InTitle)
            {
                // the title screen's wash, or ink at 28 % behind Settings over the game (TopBar.module.css .dialogBackdrop)
                TsWashOn = runner.InTitle;
                TsWash.style.display = runner.InTitle ? DisplayStyle.Flex : DisplayStyle.None;
                titleRoot.style.backgroundColor = runner.InTitle ? Color.clear : StyleTs.DialogScrim;
            }
            if (open && !titleWasOpen) titleDirty = true;
            titleWasOpen = open;
            if (!open || !titleDirty) return;
            titleDirty = false;
            titleCard.Clear();
            TsFrame(settingsOpen);
            if (settingsOpen) BuildSettings(titleCard);
            else if (challengesOpen) BuildChallenges(titleCard);
            else BuildMenu(titleCard);
        }

        /// <summary>
        /// The card's frame: the title card (TitleScreen .card: 520 px, white at 97 %, a hairline, a 22 px radius, 30 px
        /// inside and 20 px at the foot) or the Settings dialog (TopBar.module.css .settingsDialog: 440 px, white, a 20 px
        /// radius, 16 px inside at the top and 18 px elsewhere; its shadow is the hairline here).
        /// </summary>
        void TsFrame(bool settings)
        {
            var f = TsScroll;
            f.style.width = settings ? 440 : 520;
            f.style.maxWidth = Length.Percent(100);
            f.style.backgroundColor = settings ? Theme.Paper : StyleTs.CardGlass;
            Theme.Border(f, Theme.Hairline);
            Round(f, settings ? 20 : 22);
            titleCard.style.paddingTop = settings ? 16 : 30;
            titleCard.style.paddingBottom = settings ? 18 : 20;
            titleCard.style.paddingLeft = settings ? 18 : 30;
            titleCard.style.paddingRight = settings ? 18 : 30;
            TsFitFrame();
        }

        /// <summary>The frame's height: the dialog's min(85 % of the window, 760 px); the title card, the window inside the backdrop's padding.</summary>
        void TsFitFrame()
        {
            if (TsScroll == null) return;
            float h = titleRoot.layout.height;
            if (!(h > 1))
            {
                TsScroll.style.maxHeight = Length.Percent(settingsOpen ? 85 : 100);
                return;
            }
            TsScroll.style.maxHeight = settingsOpen ? Mathf.Min(h * 0.85f, 760) : h - 48;
        }

        void Refresh(string notice = null, string error = null)
        {
            titleNotice = notice;
            titleError = error;
            titleDirty = true;
        }

        void BuildMenu(VisualElement c)
        {
            // TitleScreen .brand: the cube mark, the name (34 px extra bold, drawn in tight) and its line in spaced blue capitals
            var brand = Ui.Row(14);
            brand.style.alignItems = Align.Center;
            brand.Add(new StyleTs.Logo(52));
            var names = new VisualElement();
            names.style.marginLeft = 14;
            var wordmark = Ui.T("WareFlow", Theme.FsHero, Theme.Ink900, false, false);
            Theme.Weight(wordmark, 800);
            wordmark.style.letterSpacing = -1f;
            names.Add(wordmark);
            var tagline = Ui.T("LOGISTICS COMMAND", Theme.FsCaption, Theme.Blue600, false, false);
            Theme.Weight(tagline, 700);
            tagline.style.letterSpacing = 2.6f;
            tagline.style.marginTop = 5;
            names.Add(tagline);
            brand.Add(names);
            // the player's badge, to edit the profile, and until there is one the form to make it (HudProfile)
            bool profileForm = TitleProfileForm;
            if (!profileForm)
            {
                brand.Add(Ui.Spacer());
                brand.Add(TitleProfileChip());
            }
            c.Add(brand);
            // .pitch: a new career's small unit is a parcel hub for vans (CreateInitialState with unit), as the guided shift says
            var pitch = Ui.T("Start with a small parcel hub at Southfield, a unit for vans. Dock the trucks, keep the sorters and forklifts busy and every shipment on time, then grow into a warehouse for lorries, a distribution centre for artics, and a logistics network.", Theme.FsBody, Theme.Ink600);
            pitch.style.marginTop = 18;
            pitch.style.marginBottom = 20;
            c.Add(pitch);
            if (profileForm) TitleProfileFormCard(c);

            var sums = runner.Summaries();
            int used = 0;
            foreach (var s in sums)
                if (s != null) used++;
            // by the time each was saved (not its text), the lower slot on a tie
            var latest = SlotStore.Latest(sums);
            // Continue: the career saved last (or the one waiting behind the title screen)
            if (latest != null && replacing == null && !profileForm)
            {
                // .continue: a blue gradient face, the play icon on a light tile, three lines of white text; it lifts under the pointer
                var cont = new VisualElement();
                cont.style.flexDirection = FlexDirection.Row;
                cont.style.alignItems = Align.Center;
                cont.style.marginBottom = 10;
                Pad(cont, 14, 16);
                StyleTs.Gradient(cont, Theme.Blue600, Theme.Blue700, 14);
                var tile = new VisualElement { pickingMode = PickingMode.Ignore };
                tile.style.width = 40;
                tile.style.height = 40;
                tile.style.flexShrink = 0;
                tile.style.alignItems = Align.Center;
                tile.style.justifyContent = Justify.Center;
                tile.style.backgroundColor = StyleTs.Alpha(Theme.Paper, 0.18f);
                Round(tile, 12);
                tile.Add(new StyleTs.Glyph("play", 18, Theme.Paper));
                cont.Add(tile);
                var lines = new VisualElement();
                lines.style.marginLeft = 14;
                Ui.Grow(lines);
                var head = Ui.T("Continue", Theme.FsSub, Theme.Paper, false, false);
                Theme.Weight(head, 800);
                lines.Add(head);
                var sum = Ui.T(SummaryLine(latest), Theme.FsMeta, StyleTs.Alpha(Theme.Paper, 0.92f), false, false);
                sum.style.marginTop = 2;
                lines.Add(sum);
                var when = Ui.T($"{(used > 1 ? $"Slot {latest.slot} · " : "")}Saved {Ago(latest.savedAt)}", Theme.FsCaption, StyleTs.Alpha(Theme.Paper, 0.7f), false, false);
                when.style.marginTop = 2;
                lines.Add(when);
                cont.Add(lines);
                c.Add(StyleTs.Press(cont, () => Continue(latest.slot), hover => cont.style.translate = new Translate(0, hover ? -1 : 0)));
            }
            // a note in a tinted box with a line round it (.update, .replaceNote)
            VisualElement NoteBox(Color edge, Color face)
            {
                var box = Ui.Row(10);
                box.style.alignItems = Align.Center;
                Theme.Border(box, edge);
                box.style.backgroundColor = face;
                Round(box, 14);
                return box;
            }
            // a newer version (.update: blue-edged, the sparkles icon, its text and the action)
            var u = UpdateCheck.Result;
            if (u != null)
            {
                var row = NoteBox(Theme.Blue200, Theme.Blue50);
                row.style.marginBottom = 14;
                row.style.paddingTop = 9;
                row.style.paddingBottom = 9;
                row.style.paddingLeft = 12;
                row.style.paddingRight = 10;
                var text = Ui.T(UpdateCheck.Text(u, Application.version), Theme.FsBody, Theme.Ink800);
                Ui.Grow(text);
                Ui.Kids(row, new StyleTs.Glyph("sparkles", 16, Theme.Blue600), text, StyleTs.Btn("Get it", () => Application.OpenURL(u.url)));
                c.Add(row);
            }
            // the last run never quit (ProblemReporter): amber-edged as .replaceNote, the alert icon, its words, and a report
            // (without the save: Settings → Advanced can add it) or Not now
            if (ProblemReporter.NoticeOpen)
            {
                var row = NoteBox(Theme.Amber100, Theme.Amber50);
                row.style.alignItems = Align.FlexStart;
                row.style.marginBottom = 14;
                row.style.paddingTop = 10;
                row.style.paddingBottom = 10;
                row.style.paddingLeft = 12;
                row.style.paddingRight = 12;
                var alert = new StyleTs.Glyph("triangle-alert", 16, Theme.Amber700);
                alert.style.marginTop = 2;
                var noticeBody = new VisualElement();
                Ui.Grow(noticeBody);
                noticeBody.Add(Ui.T(ProblemReporter.NoticeText(), Theme.FsBody, Theme.Ink800));
                var noticeButtons = Ui.Row(6);
                noticeButtons.style.marginTop = 8;
                Ui.Kids(noticeButtons, StyleTs.Btn("Save a report", () => SaveProblemReport(false, true)), StyleTs.Btn("Not now", () =>
                {
                    ProblemReporter.DismissNotice();
                    Refresh();
                }, StyleTs.Kind.Ghost));
                noticeBody.Add(noticeButtons);
                Ui.Kids(row, alert, noticeBody);
                c.Add(row);
            }
            if (profileForm)
            {
                // the form stands in for the new game options until it is saved or skipped
            }
            else if (replacing != null)
            {
                // .replaceNote: amber-edged on a warm white, Cancel beside it
                var row = NoteBox(Theme.Amber100, Theme.Amber50);
                row.style.justifyContent = Justify.SpaceBetween;
                row.style.paddingTop = 11;
                row.style.paddingBottom = 11;
                row.style.paddingLeft = 14;
                row.style.paddingRight = 12;
                var what = replacing.Value.importPath != null ? "the imported save" : replacing.Value.tutorial ? "your new game" : "your quick start";
                var note = Ui.T($"All {SAVE.slots} save slots are in use. Pick the career to replace with {what}.", Theme.FsBody, Theme.Ink800);
                Ui.Grow(note);
                Ui.Kids(row, note, StyleTs.Btn("Cancel", () =>
                {
                    replacing = null;
                    Refresh();
                }, StyleTs.Kind.Ghost));
                c.Add(row);
            }
            else
            {
                // after "Replay the guided shift" in the account menu (HudProfile)
                TitleReplayNote(c);
                // .grid of two .option cards: white, a light line, the icon in blue; blue-edged and lifted under the pointer
                var grid = Ui.Row(10);
                grid.style.alignItems = Align.Stretch;
                VisualElement Option(string title, string sub, bool tutorial, string icon)
                {
                    var o = new VisualElement();
                    o.style.flexGrow = 1;
                    o.style.flexShrink = 1;
                    o.style.flexBasis = 0;
                    o.style.minWidth = 0;
                    o.style.paddingTop = 14;
                    o.style.paddingBottom = 13;
                    o.style.paddingLeft = 14;
                    o.style.paddingRight = 14;
                    Round(o, 14);
                    o.Add(new StyleTs.Glyph(icon, 20, Theme.Blue600));
                    var t = Ui.T(title, Theme.FsBody, Theme.Ink900, false, false);
                    Theme.Weight(t, 700);
                    t.style.marginTop = 8;
                    o.Add(t);
                    var s = Ui.T(sub, Theme.FsMeta, Theme.Ink500);
                    s.style.marginTop = 4;
                    o.Add(s);
                    return StyleTs.Press(o, () => NewGame(tutorial), hover =>
                    {
                        o.style.backgroundColor = hover ? Theme.Blue50 : Theme.Paper;
                        Theme.Border(o, hover ? Theme.Blue300 : Theme.Ink150);
                        o.style.translate = new Translate(0, hover ? -1 : 0);
                    });
                }
                Ui.Kids(grid, Option("New game", "With a guided first-shift mission", true, "graduation-cap"), Option("Quick start", "Skip the tutorial, autopilot on", false, "fast-forward"));
                c.Add(grid);
                // how hard the new career plays, and its seed (blank: a new one), for either option
                var setup = new VisualElement();
                setup.style.marginTop = 10;
                var diffRow = Ui.Row(8);
                diffRow.style.alignItems = Align.Center;
                var diffLabel = Ui.T("Difficulty", Theme.FsMeta, Theme.Ink500, false, false);
                diffLabel.style.width = 70;
                diffLabel.style.flexShrink = 0;
                var diffOptions = Array.ConvertAll(DIFFICULTY.ALL, d => (d.id, d.label));
                Ui.Kids(diffRow, diffLabel, Ui.Segmented(newDifficulty, diffOptions, v =>
                {
                    newDifficulty = v;
                    Refresh();
                }));
                setup.Add(diffRow);
                var diffBlurb = Ui.T(DIFFICULTY.Of(newDifficulty).blurb, Theme.FsCaption, Theme.Ink500);
                diffBlurb.style.marginTop = 3;
                diffBlurb.style.marginLeft = 78;
                setup.Add(diffBlurb);
                // the books: a real business's (invoices on terms, rent, payroll, recruitment) or the classic game's
                var bizRow = Ui.Row(8);
                bizRow.style.alignItems = Align.Center;
                bizRow.style.marginTop = 8;
                var bizLabel = Ui.T("Business", Theme.FsMeta, Theme.Ink500, false, false);
                bizLabel.style.width = 70;
                bizLabel.style.flexShrink = 0;
                Ui.Kids(bizRow, bizLabel, Ui.Segmented(newBusiness, new[] { (true, "Real business"), (false, "Classic") }, v =>
                {
                    newBusiness = v;
                    Refresh();
                }));
                setup.Add(bizRow);
                var bizBlurb = Ui.T(newBusiness
                    ? "Real books: clients pay their invoices on terms and some pay late, rent and payroll go out on time, pay rises every April, people resign and are recruited. The Company tab keeps the accounts."
                    : "The classic game: every delivery is paid in cash at once, and the running costs are a single line.", Theme.FsCaption, Theme.Ink500);
                bizBlurb.style.marginTop = 3;
                bizBlurb.style.marginLeft = 78;
                setup.Add(bizBlurb);
                var seedRow = Ui.Row(8);
                seedRow.style.alignItems = Align.Center;
                seedRow.style.marginTop = 8;
                var seedLabel = Ui.T("Seed", Theme.FsMeta, Theme.Ink500, false, false);
                seedLabel.style.width = 70;
                seedLabel.style.flexShrink = 0;
                var seedField = ProfileInput(newSeedText, 10, "A new one", out _);
                seedField.style.width = 130;
                seedField.style.marginTop = 0;
                seedField.style.flexShrink = 0;
                seedField.RegisterValueChangedCallback(e => newSeedText = e.newValue);
                var seedNote = Ui.T("The same seed starts the same career: replay a start, or share one.", Theme.FsCaption, Theme.Ink500);
                Ui.Kids(seedRow, seedLabel, seedField, Ui.Grow(seedNote));
                setup.Add(seedRow);
                c.Add(setup);
                // the challenges: set starts with stars to earn, in a save of their own (HudChallenges)
                c.Add(ChallengesEntry());
            }
            // the save slots
            if (used > 0 && !profileForm)
            {
                // .slots: the heading in spaced capitals, then a white row for each career
                var slots = new VisualElement();
                slots.style.marginTop = 16;
                var slotsTitle = Ui.T("SAVED GAMES", Theme.FsCaption, Theme.Ink500, false, false);
                Theme.Weight(slotsTitle, 700);
                slotsTitle.style.letterSpacing = 0.96f;
                slotsTitle.style.marginBottom = 6;
                slots.Add(slotsTitle);
                bool firstSlot = true;
                foreach (var s in sums)
                {
                    if (s == null) continue;
                    // .slot: white, an Ink100 line, a 12 px radius, at least 48 px tall
                    var row = Ui.Row(10);
                    row.style.minHeight = 48;
                    row.style.paddingTop = 6;
                    row.style.paddingBottom = 6;
                    row.style.paddingLeft = 10;
                    row.style.paddingRight = 8;
                    row.style.backgroundColor = Theme.Paper;
                    Theme.Border(row, Theme.Ink100);
                    Round(row, 12);
                    if (!firstSlot) row.style.marginTop = 6;
                    firstSlot = false;
                    // .slotText: the career in semibold ink, its lines in Ink500
                    var info = new VisualElement();
                    Ui.Grow(info);
                    var slotName = Ui.T($"Slot {s.slot}{(s.slot == runner.Slot && !runner.Practice ? " · playing" : "")}", Theme.FsBody, Theme.Ink900, false, false);
                    Theme.Weight(slotName, 600);
                    info.Add(slotName);
                    // a save this game cannot load says why in words: a newer version wrote it, or it could not be read
                    string state = !s.unreadable ? SummaryLine(s) : s.newer ? "Saved by a newer version of WareFlow. Update the game to load it." : "This save could not be read.";
                    var sumLine = Ui.T(state, Theme.FsCaption, !s.unreadable ? Theme.Ink500 : s.newer ? Theme.Amber700 : Theme.Red700);
                    sumLine.style.marginTop = 1;
                    info.Add(sumLine);
                    if (!s.unreadable)
                    {
                        var saved = Ui.T($"Saved {Ago(s.savedAt)}{(s.devToolsUsed ? " · Developer tools used" : "")}", Theme.FsCaption, Theme.Ink500, false, false);
                        saved.style.marginTop = 1;
                        info.Add(saved);
                    }
                    else if (s.backup != null)
                    {
                        // what Restore the backup brings back (the save before the last one)
                        var bak = Ui.T($"Its backup loads: {SummaryLine(s.backup)} · saved {Ago(s.backup.savedAt)}", Theme.FsCaption, Theme.Ink500);
                        bak.style.marginTop = 1;
                        info.Add(bak);
                    }
                    row.Add(info);
                    // .slotActions: Load as a secondary button, Export and Delete quiet (blue and red under the pointer)
                    var actions = Ui.Row(4);
                    actions.style.flexShrink = 0;
                    int slot = s.slot;
                    if (replacing != null)
                        Ui.Kids(actions, StyleTs.Btn("Replace", () => Replace(slot), StyleTs.Kind.Danger));
                    else if (confirmDelete == slot)
                    {
                        // .confirm: the question in red, Cancel quiet and Delete in the danger style
                        Ui.Kids(actions, Ui.T("Delete this career?", Theme.FsMeta, Theme.Red700, false, false), StyleTs.Btn("Cancel", () =>
                        {
                            confirmDelete = 0;
                            Refresh();
                        }, StyleTs.Kind.Ghost), StyleTs.Btn("Delete", () =>
                        {
                            confirmDelete = 0;
                            runner.DeleteSlot(slot);
                            Refresh($"Slot {slot} deleted.");
                        }, StyleTs.Kind.Danger));
                    }
                    else
                    {
                        if (!s.unreadable) Ui.Kids(actions, StyleTs.Btn("Load", () => Continue(slot)));
                        // never for a newer version's save, which that version may read: only a save that could not be read gives way to its backup
                        if (s.unreadable && !s.newer && s.backup != null)
                            Ui.Kids(actions, StyleTs.Btn("Restore the backup", () => RestoreBackup(slot), StyleTs.Kind.Secondary, null, "Put the save from before the last one in its place. The file that could not be read is kept beside it."));
                        // a save that cannot be loaded is exported as it is too, to send it for help
                        Ui.Kids(actions, StyleTs.Btn("Export", () => Export(slot, s), StyleTs.Kind.Quiet));
                        Ui.Kids(actions, StyleTs.Btn("Delete", () =>
                        {
                            confirmDelete = slot;
                            Refresh();
                        }, StyleTs.Kind.QuietDanger));
                    }
                    Ui.Kids(row, actions);
                    slots.Add(row);
                }
                c.Add(slots);
            }
            // .error and .notice: a line in red or green with its icon
            VisualElement Said(string icon, string text, Color ink)
            {
                var r = Ui.Row(6, false);
                r.style.marginTop = 12;
                var g = new StyleTs.Glyph(icon, 14, ink);
                g.style.marginTop = 1;
                var t = Ui.T(text, Theme.FsMeta, ink);
                Ui.Grow(t);
                return Ui.Kids(r, g, t);
            }
            // the career behind the title screen could not be saved (HudSaveNotice says the same over the game)
            if (runner.SaveError != null && runner.CanSave) c.Add(Said("triangle-alert", SaveFailedText(), Theme.Red700));
            if (!string.IsNullOrEmpty(titleError)) c.Add(Said("triangle-alert", titleError, Theme.Red700));
            else if (!string.IsNullOrEmpty(titleNotice)) c.Add(Said("circle-check", titleNotice, Theme.Green700));
            // .footer and .meta: a rule, the version, and the quiet buttons at the right
            var foot = Ui.Row(4);
            foot.style.marginTop = 18;
            foot.style.paddingTop = 14;
            foot.style.borderTopWidth = 1;
            foot.style.borderTopColor = Theme.Ink100;
            foot.style.alignItems = Align.Center;
            var ver = Ui.T($"WareFlow {Application.version}", Theme.FsCaption, Theme.Ink400, false, false);
            Ui.Grow(ver);
            Ui.Kids(foot, ver,
                StyleTs.Btn("Import a save", Import, StyleTs.Kind.Ghost, "arrow-up-from-line", "Add a save exported from WareFlow"),
                StyleTs.Btn("Settings", () =>
                {
                    settingsOpen = true;
                    // the problem report's switch off and its last word gone, each time Settings opens (HudProblemReport)
                    ProblemReportReset();
                    Refresh();
                }, StyleTs.Kind.Ghost),
                StyleTs.Btn("Quit", Quit, StyleTs.Kind.Ghost, "log-out"));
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
            runner.StartNew(tutorial, slot, NewSeed(), newDifficulty, newBusiness);
            Refresh();
        }

        void Replace(int slot)
        {
            var r = replacing.Value;
            replacing = null;
            if (r.importPath != null) ImportInto(r.importPath, slot);
            else
            {
                runner.StartNew(r.tutorial, slot, NewSeed(), newDifficulty, newBusiness);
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
            var to = WinFileDialog.Save($"Export the save in slot {slot}", SlotStore.ExportName(s));
            if (string.IsNullOrEmpty(to)) return;
            if (runner.ExportSlot(slot, to)) Refresh($"Slot {slot} exported to {to}.");
            else Refresh(null, "The save could not be exported.");
        }

        void RestoreBackup(int slot)
        {
            var why = runner.RestoreBackup(slot, out var kept);
            if (why != null) Refresh(null, why);
            else Refresh($"Slot {slot}'s backup is back in place: pick Load to carry on with it.{(kept != null ? $" The save that could not be read is kept beside it as {System.IO.Path.GetFileName(kept)}." : "")}");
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
            // SettingsMenu .title: 16 px bold ink, with Done at the right
            var head = Ui.Row(8);
            head.style.alignItems = Align.Center;
            var title = Ui.T("Settings", Theme.FsSub, Theme.Ink900, false, false);
            Theme.Weight(title, 700);
            Ui.Grow(title);
            head.Add(title);
            head.Add(StyleTs.Btn("Done", () =>
            {
                settingsOpen = false;
                settingsOverGame = false;
                settingsConfirmReset = false;
                Refresh();
            }, StyleTs.Kind.Primary));
            c.Add(head);
            // SettingsMenu .group h3 and primitives' .field (the last line of a group drops its rule: StyleTs.EndGroups)
            bool firstGroup = true;
            void Section(string name)
            {
                c.Add(StyleTs.GroupHead(name, firstGroup ? 12 : 18));
                firstGroup = false;
            }
            void Line(string label, string hint, VisualElement control) => c.Add(StyleTs.Field(label, hint, control));
            // primitives' .toggle for the on/off settings, .segmented for the choices
            VisualElement Toggle(string key, bool value, bool enabled = true) => StyleTs.Toggle(value, v => GameSettings.Set(key, v), enabled);
            VisualElement Choice(string key, string value, (string id, string label)[] options) => Ui.Segmented(value, options, v => GameSettings.Set(key, v));

            // (the original's wording; Volume and Ambience wait at half strength while the sound is off)
            Section("Sound");
            bool sound = GameSettings.Sound;
            Line("Sound effects", null, Toggle("sound", sound));
            var vol = StyleTs.Range(new Slider(0, 1) { value = GameSettings.Volume }, 120, sound);
            vol.RegisterValueChangedCallback(e => GameSettings.Set("volume", Math.Round(e.newValue, 2)));
            Line("Volume", null, vol);
            Line("Ambience", "Truck engines, forklift motors and the yard in the background.", Toggle("ambience", GameSettings.Ambience, sound));
            // the level of each kind of sound under Volume (HudAccess)
            BuildSoundLevels(Line, sound);
            c.Add(SoundCreditsView.Build());
            Section("World");
            Line("Labels", "Chips over trucks and forklifts: the busy ones, all of them, or only what you select", Choice("labels", GameSettings.Labels, new[] { ("smart", "Smart"), ("all", "All"), ("off", "Off") }));
            Line("Cutaway", "The walls and roof come away close in or for something inside", Choice("cutaway", GameSettings.Cutaway, new[] { ("auto", "Auto"), ("on", "Always"), ("off", "Never") }));
            Line("Edge scrolling", "Pan when the pointer touches the screen edge.", Toggle("edgePan", GameSettings.EdgePan));
            Line("Reduced motion", "The camera jumps instead of gliding, and the selection, pins and figures hold still. Also follows the system setting.", Toggle("reducedMotion", GameSettings.ReducedMotion));
            Line("Day and night", "Off keeps the early afternoon light", Toggle("dayNight", GameSettings.DayNight));
            Line("Weather", "Rain, snow and fog in the world (the weather still affects the work)", Toggle("weather", GameSettings.Weather));
            Section("Game");
            Line("Pause for decisions", "Stops the clock when an event needs your call, and carries on once you decide.", Toggle("pauseForDecisions", GameSettings.PauseForDecisions));
            Line("Pause in the background", "On: pauses when you switch to another window and carries on when you come back. Off: keeps running while the window can be seen (on a second monitor, say); a minimized window always stops.", Toggle("pauseInBackground", GameSettings.PauseInBackground));
            // the GitHub copy's launch check; the Steam copy has none, as Steam keeps it up to date (BuildChannel)
            if (UpdateCheck.Offered) Line("Check for updates", "Look for a newer version when the game starts", Toggle("updateCheck", GameSettings.UpdateCheck));
            string reportKey = Keybinds.CapIfFires("lastReport");
            Line("Day report", $"A summary of each day when it closes at midnight. Either way, {(reportKey != null ? $"{reportKey} or " : "")}the Performance tab opens the last one again.", Toggle("dayReport", GameSettings.DayReport));
            // the career on screen: its difficulty and its seed, to start the same career again (over a game only)
            if (!runner.InTitle && runner.Net != null)
            {
                int careerSeed = runner.Net.CareerSeed;
                var copy = StyleTs.Btn($"{careerSeed} · Copy", () => GUIUtility.systemCopyBuffer = careerSeed.ToString(System.Globalization.CultureInfo.InvariantCulture), StyleTs.Kind.Secondary);
                Line("Career seed", $"{DIFFICULTY.Of(runner.Net.progress).label} difficulty. Type the seed at New game to start this career again from day 1.", copy);
            }
            Line("Rescue loan", "On: the first time a career's cash falls below the credit line, the bank lends enough to carry on, repaid from a quarter of each day's takings. Once a career. Off: the career ends there.", Toggle("rescueLoan", GameSettings.RescueLoan));
            // high contrast, the camera's speed and pause while reading (HudAccess)
            BuildAccessSettings(c, Section, Line);
            Section("Display");
            Line("Interface size", UiScaleHint(), Choice("uiScale", GameSettings.UiScale, Array.ConvertAll(Accessibility.UI_SCALES, u => (u.id, u.label))));
            Line("Graphics", "Ultra and High draw the finest shapes and surfaces (photo-scanned concrete, asphalt, sheeting, timber, cartons, plastic and steel up close), crisp shadows fitted to the view, shading in corners and wherever racks, walls and trailers hide the sky, smooth edges and a glow round lights at night. Ultra is the sharpest: multisampled edges, reflections on wet ground and glossy floors at all times, and every lamp a real light. High shows reflections in the wet and its yard and dock lamps are real lights, though not on integrated graphics, where it paints the lamps' pools of light and draws no reflections. Balanced draws plainer shapes and its surfaces at less detail, with coarser shadows and corner shading (the shade where the sky is hidden stays), smooths edges more cheaply and keeps the glow round lights at night. Low draws the world at 85% resolution in its plainest shapes, without shadows, corner shading, surface or ground texture or the glow round lights: for integrated graphics and older laptops.", Choice("graphics", GameSettings.Graphics, new[] { ("ultra", "Ultra"), ("high", "High"), ("balanced", "Balanced"), ("low", "Low") }));
            // the upscalers this card can run (UpscalerChoice); a saved choice it cannot run shows, and plays, as Auto
            Line("Upscaling", UpscalingHint(), Choice("upscaler", UpscalerChoice.Shown(GameSettings.Upscaler), UpscalerChoice.Choices()));
            Line("Render scale", RenderScaleHint(), Ui.Segmented(GameSettings.RenderScale, System.Array.ConvertAll(GameSettings.RENDER_SCALES, v => (v, $"{v}%")), v => GameSettings.Set("renderScale", v)));
            // the upscaler's sharpening, 0 to 100 % in steps of 5, its value beside it; off when the upscaler running has
            // none (STP, none at all, FSR 1 at full resolution, where it does not run)
            var sharpSlider = StyleTs.Range(new Slider(0, 1) { value = GameSettings.Sharpness }, 96, UpscalerChoice.Sharpens(UpscalerChoice.Running));
            var sharpShown = StyleTs.RangeValue($"{Mathf.RoundToInt(GameSettings.Sharpness * 100)}%");
            sharpSlider.RegisterValueChangedCallback(e =>
            {
                double v = Math.Round(Math.Floor(e.newValue / 0.05 + 0.5) * 0.05, 2);
                sharpSlider.SetValueWithoutNotify((float)v);
                GameSettings.Set("sharpness", v);
                sharpShown.text = $"{(int)Math.Round(v * 100)}%";
            });
            Line("Sharpness", "How much the upscaler sharpens; 50% is the strength AMD and NVIDIA tune around.", StyleTs.RangeWrap(sharpSlider, sharpShown));
            // who makes DLSS and FSR 2 (NVIDIA's licence asks for the credit), as the Sound credits are shown
            c.Add(UpscalerCreditsView.Build());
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
                c.Add(StyleTs.Note("Each site keeps its own autopilot, job priority, forklifts per door and charge level. These apply to the site on screen."));
                // while the guided shift runs, what the autopilot does as the shift and the toggle beside it stand, its waits
                // from the Sim's own (TutorialContext.AutopilotHint, rebuilt as the toggle is switched); otherwise what it always does
                Line("Yard autopilot", Sim.UiModel.TutorialContext.AutopilotHint(st) ?? "Assigns free docks to waiting trucks. When storage is full it moves a stuck delivery to staging to let an outbound truck in, or sends it away if staging is full too. Your own orders always win.",
                    StyleTs.Toggle(ops.autopilot, v =>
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
                var slider = StyleTs.Range(new Slider(10, 60) { value = (float)ops.chargeThreshold }, 96);
                var shown = StyleTs.RangeValue($"{Js.S(ops.chargeThreshold)}%");
                slider.RegisterValueChangedCallback(e =>
                {
                    double v = Math.Floor(e.newValue / 5 + 0.5) * 5;
                    slider.SetValueWithoutNotify((float)v);
                    runner.Commands.SetChargeThreshold(v);
                    shown.text = $"{Js.S(runner.Net.Active.state.settings.chargeThreshold)}%";
                });
                Line("Auto-charge below", "Forklifts head to a charger after their job.", StyleTs.RangeWrap(slider, shown));
            }
            // the developer tools, the saved game (HudProfile) and the problem report (HudProblemReport)
            BuildAdvancedSettings(c, Section, Line);
            c.Add(StyleTs.Note($"Saves and settings are kept in {GameRunner.SaveDir}", 16));
            StyleTs.EndGroups(c);
        }

        /// <summary>What the Upscaling setting does, naming only the upscalers this card can run (UpscalerChoice).</summary>
        static string UpscalingHint()
        {
            var sb = new System.Text.StringBuilder("Draws the world below full resolution and scales it up, for more frames a second. ");
            bool dlss = UpscalerChoice.DlssAvailable, fsr2 = UpscalerChoice.Fsr2Available, stp = UpscalerChoice.StpAvailable;
            if (dlss || fsr2 || stp)
            {
                var names = new System.Collections.Generic.List<string>();
                if (dlss) names.Add("NVIDIA DLSS");
                if (fsr2) names.Add("AMD FSR 2");
                if (stp) names.Add("Unity STP");
                string list = names.Count == 1 ? names[0] : string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
                sb.Append($"{list} build a sharp picture from several frames and smooth edges in place of the Graphics setting's own, even at 100%{(dlss ? " (DLSS needs an NVIDIA RTX card)" : "")}. ");
            }
            sb.Append("AMD FSR 1 is the cheapest and works on any card, below 100% only. ");
            sb.Append(dlss ? "Auto uses DLSS below 100% on this card." : "Auto uses FSR 1 below 100%.");
            return sb.ToString();
        }

        /// <summary>The Render scale setting's line, with DLSS's own steps when DLSS runs.</summary>
        static string RenderScaleHint()
        {
            const string plain = "The world's resolution as a share of the display's: lower is faster.";
            if (UpscalerChoice.Running != UpscalerChoice.DLSS) return plain;
            return plain + $" DLSS takes the nearest of its own steps: 100% is DLAA (edges smoothed at full resolution), 77% and 67% Quality, 59% Balanced, 50% Performance. Now: {UpscalerChoice.DlssModeName(GraphicsQuality.RenderScale)}.";
        }
    }
}
