using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using static WareFlow.Sim.Config.Tutorial;

namespace WareFlow.Game
{
    /// <summary>
    /// The player's profile and the account side of the top bar (the original `components/ui/Profile.tsx`, TopBar's
    /// Profile, PracticeChip and SettingsButton, and `hud/startCareer.ts`'s practice run): the badge with the player's
    /// initials, the profile editor (name, job title, badge colour, with a live preview), the account menu under the
    /// badge (edit profile, save now or back to the career, the main menu, save and quit, goals, replay the guided shift,
    /// settings, controls and help, and the question when the game cannot be saved before leaving), the gear that opens
    /// Settings over the game, and a practice run's chip with the way back to the career. Also the title screen's profile
    /// chip and form, its note after "Replay the guided shift", the welcome title with the player's first name, and the
    /// Settings card's sound credits and Advanced section (developer tools, the saved game).
    /// </summary>
    public sealed partial class Hud
    {
        enum AccountView { none, menu, editor }

        VisualElement profileButton, profileText, gearButton, practiceChip;
        ProfileAvatar profileAvatar;
        Label profileName, profileRole;
        Button practiceBack;
        bool profileHover, practiceOver;
        string profileBarSig;

        VisualElement accountPop, profilePop;
        AccountView account;
        bool accountDirty;
        /// <summary>Where the player is going when the game could not be saved first, until they say so ("menu", "replay" or "quit").</summary>
        string accountLeaving;
        string accountSaved = "";
        float accountSavedUntil;
        ProfileDraft accountDraft;

        /// <summary>Settings is open over the game (from the gear or the account menu), not on the title screen.</summary>
        bool settingsOverGame;
        /// <summary>The account menu's "Replay the guided shift" opened the title screen: New game there is a practice run.</summary>
        bool titleReplay;
        /// <summary>The title screen's profile form is open by the player's choice (it also opens by itself until there is a profile).</summary>
        bool titleEditingProfile;
        ProfileDraft titleDraft;
        /// <summary>The Settings card's Reset of the saved game waits for Delete.</summary>
        bool settingsConfirmReset;

        // the account side's inks on white (TopBar.module.css .menuNote, .menuConfirm and .practice; Profile.module.css .error)
        static Color ProfileGreen => Theme.Green700;
        static Color ProfileRed => Theme.Red700;
        static Color ProfileBlueInk => Theme.Blue700;

        /// <summary>The gear's icon, and whether the pointer is on the gear or the profile button; their looks last applied.</summary>
        ProfileGlyph TbGearGlyph;
        bool TbGearHover;
        int TbGearLook = -1, TbProfileLook = -1;

        /// <summary>What the profile editor holds while the player types.</summary>
        sealed class ProfileDraft
        {
            public string name, title, badge;
            public string error = "";

            public static ProfileDraft From(PlayerProfile p) => new ProfileDraft { name = p?.name ?? "", title = p?.title ?? "", badge = p?.badge ?? "amber" };
        }

        // -------------------------------------------------------------------------------------------------------------
        // The top bar

        /// <summary>A practice run's chip (first on the bar, as the original's sits before the site): it says nothing is saved, with the way back to the career.</summary>
        void BuildPracticeChip(VisualElement bar)
        {
            // TopBar.module.css .practice: a pale blue pill with a blue line, in blue ink; the button at its end is a full pill
            practiceChip = Ui.Row(6);
            Ui.Round(practiceChip, 15);
            practiceChip.style.height = 30;
            practiceChip.style.paddingLeft = 10;
            practiceChip.style.paddingRight = 2;
            practiceChip.style.paddingTop = 0;
            practiceChip.style.paddingBottom = 0;
            practiceChip.style.marginRight = 10;
            practiceChip.style.flexShrink = 0;
            practiceChip.style.backgroundColor = Theme.Blue50;
            Theme.Border(practiceChip, Theme.Blue200);
            practiceChip.tooltip = "Practice run: nothing here is saved. Your career stays as you left it.";
            var text = Ui.T("Practice run · not saved", Theme.FsMeta, ProfileBlueInk, true, false);
            practiceBack = StyleTb.Btn("Back to my career", PracticeBackToCareer, StyleTb.Variant.secondary, true, "Back to my career");
            Ui.Round(practiceBack, 13);
            Ui.Kids(practiceChip, new ProfileGlyph(ProfileGlyph.Kind.graduation, 14, ProfileBlueInk), text, practiceBack);
            practiceChip.style.display = DisplayStyle.None;
            bar.Add(practiceChip);
        }

        /// <summary>The badge, name and job title with the account menu, and the gear for Settings (after the bell, as in the original).</summary>
        void BuildProfileButton(VisualElement bar)
        {
            // TopBar.module.css .profile: as the site button, a 42 px button with no face of its own (UpdateProfileBar)
            profileButton = Ui.Row(9);
            profileButton.style.height = 42;
            profileButton.style.paddingTop = 0;
            profileButton.style.paddingBottom = 0;
            profileButton.style.paddingLeft = 6;
            profileButton.style.paddingRight = 10;
            Theme.Border(profileButton, StyleTb.Clear);
            Ui.Round(profileButton, 11);
            profileButton.style.marginLeft = 0;
            profileButton.style.marginRight = 10;
            profileButton.style.flexShrink = 0;
            profileAvatar = new ProfileAvatar(34);
            profileText = new VisualElement();
            profileText.style.maxWidth = 168;
            profileText.style.minWidth = 0;
            profileName = Ui.T("", Theme.FsBody, Theme.Ink900, true, false);
            profileRole = Ui.T("", Theme.FsCaption, Theme.Ink500, false, false);
            foreach (var l in new[] { profileName, profileRole })
            {
                l.style.overflow = Overflow.Hidden;
                l.style.textOverflow = TextOverflow.Ellipsis;
            }
            profileText.Add(profileName);
            profileText.Add(profileRole);
            Ui.Kids(profileButton, profileAvatar, profileText, new HudGlyphView(HudGlyph.chevron, 15, Theme.Ink500));
            profileButton.RegisterCallback<PointerEnterEvent>(_ => profileHover = true);
            profileButton.RegisterCallback<PointerLeaveEvent>(_ => profileHover = false);
            profileButton.RegisterCallback<ClickEvent>(_ =>
            {
                if (account != AccountView.none) CloseAccount();
                else OpenAccount(AccountView.menu);
            });
            bar.Add(profileButton);

            // .iconBtn, as the bell
            gearButton = new Button(() =>
            {
                if (settingsOverGame) CloseSettingsOverGame();
                else OpenSettingsOverGame();
            }) { text = "", tooltip = "Settings" };
            gearButton.style.width = 36;
            gearButton.style.height = 36;
            gearButton.style.backgroundColor = StyleTb.Clear;
            Theme.Border(gearButton, StyleTb.Clear, 0);
            Ui.Round(gearButton, Theme.RadiusMd);
            Ui.Pad(gearButton, 0, 0);
            gearButton.style.marginLeft = 0;
            gearButton.style.marginRight = 6;
            gearButton.style.marginTop = 0;
            gearButton.style.marginBottom = 0;
            gearButton.style.flexShrink = 0;
            gearButton.style.alignItems = Align.Center;
            gearButton.style.justifyContent = Justify.Center;
            TbGearGlyph = new ProfileGlyph(ProfileGlyph.Kind.settings, 18, Theme.Ink600);
            gearButton.Add(TbGearGlyph);
            gearButton.RegisterCallback<PointerEnterEvent>(_ => TbGearHover = true);
            gearButton.RegisterCallback<PointerLeaveEvent>(_ => TbGearHover = false);
            bar.Add(gearButton);
        }

        /// <summary>The account menu and the profile editor, over the panel (with the other top bar menus).</summary>
        void BuildProfileMenus(VisualElement root)
        {
            accountPop = BarUi.Popover(270);
            accountPop.name = "Account menu";
            Ui.Pad(accountPop, 6, 6);
            root.Add(accountPop);
            profilePop = BarUi.Popover(316);
            profilePop.name = "Profile";
            Ui.Pad(profilePop, 16, 16);
            root.Add(profilePop);
            runner.CareerSwapped -= ProfileCareerSwapped;
            runner.CareerSwapped += ProfileCareerSwapped;
            ProfileStore.Changed -= ProfileChanged;
            ProfileStore.Changed += ProfileChanged;
        }

        void ProfileCareerSwapped(bool guided)
        {
            CloseAccount();
            settingsOverGame = false;
            titleReplay = false;
        }

        void ProfileChanged()
        {
            profileBarSig = null;
            titleDirty = true;
            accountDirty = true;
        }

        void OpenAccount(AccountView view)
        {
            CloseTopMenus();
            if (profilePop != null) profilePop.Clear();
            account = view;
            accountLeaving = null;
            accountDirty = true;
            if (view == AccountView.editor) accountDraft = ProfileDraft.From(ProfileStore.Profile);
        }

        void CloseAccount()
        {
            account = AccountView.none;
            accountLeaving = null;
            accountDraft = null;
            accountDirty = true;
            if (accountPop != null) BarUi.Show(accountPop, false);
            if (profilePop != null)
            {
                BarUi.Show(profilePop, false);
                profilePop.Clear();
            }
        }

        /// <summary>The account menu, the profile editor or Settings is open over the game (Escape closes it; the other keys wait).</summary>
        bool ProfileOverlayOpen => account != AccountView.none || settingsOverGame;

        /// <summary>Escape: Settings over the game, else the account menu or the profile editor. False when none is open.</summary>
        bool CloseProfileOverlay()
        {
            if (settingsOverGame)
            {
                CloseSettingsOverGame();
                return true;
            }
            if (account == AccountView.none) return false;
            CloseAccount();
            return true;
        }

        void OpenSettingsOverGame()
        {
            if (runner.InTitle) return;
            CloseAccount();
            CloseTopMenus();
            settingsOverGame = true;
            settingsOpen = true;
            settingsConfirmReset = false;
            ProblemReportReset();
            titleDirty = true;
        }

        void CloseSettingsOverGame()
        {
            settingsOverGame = false;
            settingsOpen = false;
            settingsConfirmReset = false;
            titleDirty = true;
        }

        void PracticeBackToCareer()
        {
            CloseAccount();
            settingsOverGame = false;
            settingsOpen = false;
            if (!runner.BackToCareer()) titleDirty = true;
        }

        /// <summary>Every frame (from the top bar's update): the practice chip, the badge and name, the menus, the camera's view of a dialog, the vest palette.</summary>
        void UpdateProfileBar(GameState s)
        {
            GameSettings.SyncVestPalette();
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig != null) rig.dialogOpen = settingsOverGame && !runner.InTitle;
            if (profileButton == null) return;
            bool practice = runner.Practice && !runner.InTitle;
            BarUi.Show(practiceChip, practice);
            bool over = practice && s.tutorial != null && s.tutorial.done;
            if (practice && over != practiceOver)
            {
                practiceOver = over;
                // the way back stands out once the guided shift is over (a primary button, else a secondary one)
                StyleTb.SetVariant(practiceBack, over ? StyleTb.Variant.primary : StyleTb.Variant.secondary);
            }
            var p = ProfileStore.Profile;
            string sig = $"{p?.name}|{p?.title}|{p?.badge}|{practice}|{TbTight}";
            if (sig != profileBarSig)
            {
                profileBarSig = sig;
                string name = p?.name ?? "Your profile", role = p?.title ?? "Not set up yet";
                profileName.text = name;
                profileRole.text = role;
                profileButton.tooltip = $"{name} · {role}";
                profileAvatar.Set(p);
                // a practice run's chip takes the room of the name and title (the account menu still shows them), and of
                // the brand's name; a tight bar has no room for the name and title either (TopBar.module.css)
                BarUi.Show(profileText, !practice && !TbTight);
                if (TbWordmark != null) BarUi.Show(TbWordmark, !practice);
            }
            // the profile button as the site button (blue while its menu is open), the gear as the bell
            bool open = account != AccountView.none;
            int profileLook = open ? 2 : profileHover ? 1 : 0;
            if (profileLook != TbProfileLook)
            {
                TbProfileLook = profileLook;
                profileButton.style.backgroundColor = open ? Theme.Blue50 : profileHover ? Theme.Ink50 : StyleTb.Clear;
                Theme.Border(profileButton, open ? Theme.Blue200 : StyleTb.Clear);
            }
            int gearLook = settingsOverGame ? 2 : TbGearHover ? 1 : 0;
            if (gearLook != TbGearLook)
            {
                TbGearLook = gearLook;
                TbGearGlyph.Tint = TbIconLook(gearButton, settingsOverGame, TbGearHover);
            }
            UpdateAccountPops();
        }

        void UpdateAccountPops()
        {
            // the title screen, or another of the bar's menus opening, closes them
            if (account != AccountView.none && (runner.InTitle || topMenu != TopMenu.none)) CloseAccount();
            bool menu = account == AccountView.menu, editor = account == AccountView.editor;
            BarUi.Show(accountPop, menu);
            BarUi.Show(profilePop, editor);
            if (account == AccountView.none) return;
            if (accountSavedUntil > 0 && Time.unscaledTime >= accountSavedUntil)
            {
                accountSavedUntil = 0;
                accountSaved = "";
                accountDirty = true;
            }
            // a press anywhere else (the HUD or the world) closes it
            var mouse = Mouse.current;
            VisualElement pop = menu ? accountPop : profilePop;
            if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame))
            {
                var hit = BarPickAt(mouse.position.ReadValue());
                if (!BarUi.Inside(hit, pop) && !BarUi.Inside(hit, profileButton))
                {
                    CloseAccount();
                    return;
                }
            }
            var at = profileButton.worldBound;
            float width = menu ? 270 : 316;
            if (!float.IsNaN(at.xMax)) pop.style.left = Mathf.Max(8, at.xMax - width);
            if (!float.IsNaN(at.yMax)) pop.style.top = at.yMax + 6;
            if (!accountDirty) return;
            // never between a press and its release: the item pressed would be gone before its click
            if (mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed)) return;
            accountDirty = false;
            if (menu) BuildAccountMenu(accountPop);
            else if (profilePop.childCount == 0)
            {
                var p = ProfileStore.Profile;
                accountDraft ??= ProfileDraft.From(p);
                profilePop.Add(ProfileEditorForm(accountDraft, p != null ? "Edit profile" : "Create your profile",
                    p != null ? null : "Your name and badge show at the top of the screen. They stay on this computer.",
                    p != null ? "Save" : "Create profile", "Back", CloseAccount, () => OpenAccount(AccountView.menu)));
            }
        }

        /// <summary>The account menu: who is playing, then the items, and the question when the game could not be saved before leaving.</summary>
        void BuildAccountMenu(VisualElement c)
        {
            c.Clear();
            var p = ProfileStore.Profile;
            bool practice = runner.Practice;
            if (p != null)
            {
                // TopBar.module.css .menuHead: the badge, the name in dark ink over the title in slate, a rule under them
                var head = Ui.Row(10);
                Ui.Pad(head, 8, 10);
                head.style.paddingBottom = 10;
                head.style.marginBottom = 4;
                head.style.borderBottomWidth = 1;
                head.style.borderBottomColor = Theme.Ink100;
                var av = new ProfileAvatar(38);
                av.Set(p);
                var text = new VisualElement();
                Ui.Grow(text);
                var n = Ui.T(p.name, Theme.FsBody, Theme.Ink900, true, false);
                var t = Ui.T(p.title, Theme.FsMeta, Theme.Ink500, false, false);
                t.style.marginTop = 1;
                foreach (var l in new[] { n, t })
                {
                    l.style.overflow = Overflow.Hidden;
                    l.style.textOverflow = TextOverflow.Ellipsis;
                }
                text.Add(n);
                text.Add(t);
                Ui.Kids(head, av, text);
                c.Add(head);
            }
            c.Add(AccountItem(ProfileGlyph.Kind.idCard, p != null ? "Edit profile" : "Create your profile", () => OpenAccount(AccountView.editor)));
            if (practice) c.Add(AccountItem(ProfileGlyph.Kind.play, "Back to my career", PracticeBackToCareer));
            else
                c.Add(AccountItem(ProfileGlyph.Kind.save, "Save now", () =>
                {
                    bool ok = runner.Save();
                    accountSaved = ok ? "Saved" : "Storage unavailable";
                    accountSavedUntil = Time.unscaledTime + 1.6f;
                    accountDirty = true;
                }, accountSaved));
            c.Add(AccountItem(ProfileGlyph.Kind.gamepad, "Main menu (saved games, new game)", () => AccountSaveAndLeave("menu")));
            c.Add(AccountItem(ProfileGlyph.Kind.logout, practice ? "Quit" : "Save and quit", () => AccountSaveAndLeave("quit")));
            c.Add(AccountItem(ProfileGlyph.Kind.target, "Goals", () =>
            {
                CloseAccount();
                ShowTab(HudTab.goals);
            }));
            if (!practice) c.Add(AccountItem(ProfileGlyph.Kind.graduation, "Replay the guided shift", () => AccountSaveAndLeave("replay")));
            c.Add(AccountItem(ProfileGlyph.Kind.settings, "Settings", OpenSettingsOverGame));
            c.Add(AccountItem(ProfileGlyph.Kind.help, "Controls & help", () =>
            {
                CloseAccount();
                OpenHelp();
            }));
            if (accountLeaving != null)
            {
                // .menuConfirm: under a rule, the question in dark red, Stay (ghost) and Leave (danger) at the right
                string to = accountLeaving;
                var box = new VisualElement();
                box.style.marginTop = 4;
                Ui.Pad(box, 10, 10);
                box.style.borderTopWidth = 1;
                box.style.borderTopColor = Theme.Ink100;
                box.Add(Ui.T($"This game can’t be saved in this window. {(to == "quit" ? "Quit" : "Leave it")} anyway?", Theme.FsMeta, ProfileRed));
                var actions = Ui.Row(4);
                actions.style.justifyContent = Justify.FlexEnd;
                actions.style.marginTop = 8;
                var stay = StyleTb.Btn("Stay", () =>
                {
                    accountLeaving = null;
                    accountDirty = true;
                }, StyleTb.Variant.ghost);
                var leave = StyleTb.Btn(to == "quit" ? "Quit" : "Leave", () => AccountLeave(to), StyleTb.Variant.danger);
                Ui.Kids(actions, stay, leave);
                box.Add(actions);
                c.Add(box);
            }
        }

        static VisualElement AccountItem(ProfileGlyph.Kind icon, string label, Action onClick, string note = null)
        {
            // TopBar.module.css .menuItem: 36 px, slate icon, dark semibold label, a pale wash under the pointer; .menuNote in green
            var row = Ui.Row(10);
            row.style.height = 36;
            Ui.Pad(row, 0, 10);
            Ui.Round(row, 8);
            var text = Ui.T(label, Theme.FsBody, Theme.Ink800, false, false);
            Theme.Weight(text, 600);
            Ui.Grow(text);
            Ui.Kids(row, new ProfileGlyph(icon, 16, Theme.Ink500), text);
            if (!string.IsNullOrEmpty(note)) Ui.Kids(row, Ui.T(note, Theme.FsCaption, ProfileGreen, false, false));
            return StyleTb.Clickable(row, StyleTb.Clear, Theme.Ink50, onClick);
        }

        /// <summary>
        /// The title screen (or a closed window) has no way back to the game in memory, so when the save fails the player
        /// decides. A finished run and a practice run save nothing anyway and leave at once.
        /// </summary>
        void AccountSaveAndLeave(string to)
        {
            bool ok = runner.Save();
            if (ok || runner.Net.GameOver || runner.Practice) AccountLeave(to);
            else
            {
                accountLeaving = to;
                accountDirty = true;
            }
        }

        void AccountLeave(string to)
        {
            CloseAccount();
            settingsOverGame = false;
            if (to == "quit")
            {
                Quit();
                return;
            }
            // back to the main menu with a note: New game there runs the guided shift again, as a practice run
            if (to == "replay") titleReplay = true;
            settingsOpen = false;
            runner.OpenTitle();
            titleDirty = true;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The profile editor

        /// <summary>
        /// Make or change the profile (the original ProfileEditor): name, job title and badge colour, with a live preview of
        /// the badge. Saving writes it to this computer. Typing changes the form in place, so the field keeps the keys.
        /// </summary>
        VisualElement ProfileEditorForm(ProfileDraft d, string heading, string intro, string submitLabel, string cancelLabel, Action onDone, Action onCancel)
        {
            // Profile.module.css .editor: the preview (the badge, the heading over the name and title), the fields, the swatches, the buttons
            var form = new VisualElement { name = heading };
            var preview = Ui.Row(12);
            var av = new ProfileAvatar(46);
            var previewText = new VisualElement();
            Ui.Grow(previewText);
            previewText.Add(Ui.T(heading, Theme.FsSub, Theme.Ink900, true, false));
            var line = Ui.T("", Theme.FsMeta, Theme.Ink500, false, false);
            line.style.overflow = Overflow.Hidden;
            line.style.textOverflow = TextOverflow.Ellipsis;
            line.style.marginTop = 2;
            previewText.Add(line);
            Ui.Kids(preview, av, previewText);
            form.Add(preview);
            if (!string.IsNullOrEmpty(intro))
            {
                // .intro
                var i = Ui.T(intro, Theme.FsBody, Theme.Ink600);
                i.style.marginTop = 12;
                form.Add(i);
            }
            form.Add(FieldLabel("Your name"));
            var name = ProfileInput(d.name, Profiles.NAME_MAX, "e.g. Sam Rivera", out var nameFrame);
            form.Add(name);
            form.Add(FieldLabel("Job title"));
            var title = ProfileInput(d.title, Profiles.TITLE_MAX, Profiles.DEFAULT_TITLE, out _);
            form.Add(title);
            form.Add(FieldLabel("Badge colour"));
            // why it cannot be saved yet (made here: the swatches redraw the form): .error, in dark red
            var error = Ui.Row(6);
            error.style.marginTop = 12;
            var errorText = Ui.T("", Theme.FsMeta, ProfileRed, false, false);
            Ui.Kids(error, new ProfileGlyph(ProfileGlyph.Kind.alert, 14, ProfileRed), errorText);
            // .swatches: the badge colours, the chosen one with a white tick and a dark ring outside a white gap (.swatchOn)
            var swatches = new VisualElement();
            swatches.style.flexDirection = FlexDirection.Row;
            swatches.style.flexWrap = Wrap.Wrap;
            swatches.style.marginTop = 5;
            var swatchViews = new List<(string id, StyleTb.Rings ring, ProfileGlyph check)>();
            foreach (var b in Profiles.BADGES)
            {
                string id = b.id;
                var sw = new VisualElement { tooltip = b.label };
                sw.style.width = 28;
                sw.style.height = 28;
                sw.style.marginRight = 8;
                sw.style.marginBottom = 4;
                Ui.Round(sw, 14);
                sw.style.backgroundImage = new StyleBackground(ProfileAvatar.BadgeTexture(id));
                sw.style.alignItems = Align.Center;
                sw.style.justifyContent = Justify.Center;
                var check = new ProfileGlyph(ProfileGlyph.Kind.check, 14, Color.white, 3);
                sw.Add(check);
                var ring = new StyleTb.Rings(sw, 2, Theme.Ink700, 2) { On = false };
                sw.RegisterCallback<ClickEvent>(_ =>
                {
                    d.badge = id;
                    Redraw();
                });
                swatchViews.Add((id, ring, check));
                swatches.Add(sw);
            }
            form.Add(swatches);
            form.Add(error);
            // .actions: the way back as a ghost button, then the primary one
            var actions = Ui.Row(6);
            actions.style.justifyContent = Justify.FlexEnd;
            actions.style.marginTop = 12;
            var cancel = StyleTb.Btn(cancelLabel, onCancel, StyleTb.Variant.ghost);
            Ui.Kids(actions, cancel, StyleTb.Btn(submitLabel, Submit, StyleTb.Variant.primary));
            form.Add(actions);

            void Redraw()
            {
                av.Set(d.name, d.badge);
                string n = Profiles.CleanText(d.name, Profiles.NAME_MAX), t = Profiles.CleanText(d.title, Profiles.TITLE_MAX);
                line.text = $"{(n.Length > 0 ? n : "Your name")} · {(t.Length > 0 ? t : Profiles.DEFAULT_TITLE)}";
                foreach (var (id, ring, check) in swatchViews)
                {
                    bool on = id == d.badge;
                    ring.On = on;
                    check.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                }
                bool bad = !string.IsNullOrEmpty(d.error);
                errorText.text = d.error ?? "";
                error.style.display = bad ? DisplayStyle.Flex : DisplayStyle.None;
                // .inputBad
                if (nameFrame != null) nameFrame.Bad = bad;
            }

            void Submit()
            {
                var problem = Profiles.Problem(d.name);
                if (problem != null || !ProfileStore.Save(d.name, d.title, d.badge))
                {
                    d.error = problem ?? "Enter your name.";
                    Redraw();
                    return;
                }
                onDone();
            }

            name.RegisterValueChangedCallback(e =>
            {
                d.name = e.newValue;
                d.error = "";
                Redraw();
            });
            title.RegisterValueChangedCallback(e =>
            {
                d.title = e.newValue;
                Redraw();
            });
            // Enter in either field saves, as the form's submit
            foreach (var f in new[] { name, title })
                f.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                    Submit();
                }, TrickleDown.TrickleDown);
            Redraw();
            // the name field has the keys when the form opens
            form.schedule.Execute(() => name.Focus()).StartingIn(30);
            return form;
        }

        static Label FieldLabel(string text)
        {
            // Profile.module.css .label > span: small bold capitals in slate, 5 px over the field
            var l = Ui.T(text.ToUpperInvariant(), Theme.FsCaption, Theme.Ink500, true, false);
            l.style.letterSpacing = 1f;
            l.style.marginTop = 12;
            return l;
        }

        /// <summary>
        /// A one-line text field in the original's look (Profile.module.css .input: a pale 36 px box with a light line, white
        /// with a blue line while it has the keys, a red line when it is wrong), with its placeholder drawn over it while it is empty.
        /// </summary>
        static TextField ProfileInput(string value, int max, string placeholder, out StyleTb.FieldFrame frame)
        {
            var f = new TextField { value = value ?? "", maxLength = max };
            f.style.marginLeft = 0;
            f.style.marginRight = 0;
            f.style.marginTop = 5;
            f.style.marginBottom = 0;
            Theme.Weight(f, 500);
            var box = f.Q(TextField.textInputUssName);
            var ghost = Ui.T(placeholder, Theme.FsBody, Theme.Ink400, false, false);
            ghost.pickingMode = PickingMode.Ignore;
            ghost.style.position = Position.Absolute;
            ghost.style.left = 11;
            ghost.style.top = 0;
            ghost.style.bottom = 0;
            ghost.style.unityTextAlign = TextAnchor.MiddleLeft;
            frame = null;
            if (box != null)
            {
                Ui.Round(box, Theme.RadiusMd);
                box.style.height = 36;
                box.style.paddingLeft = 11;
                box.style.paddingRight = 11;
                box.style.paddingTop = 0;
                box.style.paddingBottom = 0;
                box.style.fontSize = Theme.FsBody;
                StyleTb.FieldInk(f, box);
                frame = new StyleTb.FieldFrame(box, f, Theme.Ink50, Theme.Ink150, Theme.Paper, Theme.Blue300, Theme.Red500);
                box.Add(ghost);
            }
            else
            {
                StyleTb.FieldInk(f, null);
                f.Add(ghost);
            }
            ghost.style.display = string.IsNullOrEmpty(f.value) ? DisplayStyle.Flex : DisplayStyle.None;
            f.RegisterValueChangedCallback(e => ghost.style.display = string.IsNullOrEmpty(e.newValue) ? DisplayStyle.Flex : DisplayStyle.None);
            return f;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The title screen

        /// <summary>Until the player has a profile the title screen opens on the form to make one (which they can skip); the badge in the corner opens it again.</summary>
        bool TitleProfileForm => titleEditingProfile || (ProfileStore.Profile == null && !ProfileStore.Skipped);

        /// <summary>The player's badge at the right of the brand, to edit the profile (not while the form is open).</summary>
        VisualElement TitleProfileChip()
        {
            // TitleScreen.module.css .profileChip: a white pill with a light line, the name over "Edit profile" in blue; blue under the pointer
            var p = ProfileStore.Profile;
            var chip = Ui.Row(9);
            Ui.Round(chip, 20);
            chip.style.paddingTop = 4;
            chip.style.paddingBottom = 4;
            chip.style.paddingLeft = 5;
            chip.style.paddingRight = 12;
            chip.style.minWidth = 0;
            chip.style.backgroundColor = Theme.Paper;
            Theme.Border(chip, Theme.Ink150);
            var av = new ProfileAvatar(30);
            av.Set(p);
            var text = new VisualElement();
            text.style.maxWidth = 150;
            text.style.minWidth = 0;
            var a = Ui.T(p != null ? p.name : "Create profile", Theme.FsBody, Theme.Ink900, true, false);
            var b = Ui.T(p != null ? "Edit profile" : "Not set up yet", Theme.FsCaption, Theme.Blue600, false, false);
            foreach (var l in new[] { a, b })
            {
                l.style.overflow = Overflow.Hidden;
                l.style.textOverflow = TextOverflow.Ellipsis;
            }
            text.Add(a);
            text.Add(b);
            Ui.Kids(chip, av, text);
            chip.tooltip = p != null ? "Edit your profile" : "Create your profile";
            chip.RegisterCallback<PointerEnterEvent>(_ =>
            {
                chip.style.backgroundColor = Theme.Blue50;
                Theme.Border(chip, Theme.Blue300);
            });
            chip.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                chip.style.backgroundColor = Theme.Paper;
                Theme.Border(chip, Theme.Ink150);
            });
            chip.RegisterCallback<ClickEvent>(_ =>
            {
                titleError = null;
                titleNotice = null;
                replacing = null;
                confirmDelete = 0;
                titleEditingProfile = true;
                titleDraft = null;
                titleDirty = true;
            });
            return chip;
        }

        /// <summary>The title screen's profile form, when it is open.</summary>
        void TitleProfileFormCard(VisualElement c)
        {
            var p = ProfileStore.Profile;
            titleDraft ??= ProfileDraft.From(p);
            // TitleScreen.module.css .profileCard: white, a light line, the extra-large radius
            var card = Ui.CardBox();
            card.style.backgroundColor = Theme.Paper;
            Theme.Border(card, Theme.Ink150);
            Ui.Round(card, Theme.RadiusXl);
            Ui.Pad(card, 16, 16);
            card.style.marginBottom = 12;
            card.Add(ProfileEditorForm(titleDraft, p != null ? "Edit profile" : "Create your profile",
                p != null ? null : "Pick the name and badge you play under. They show at the top of the screen in every game on this computer.",
                p != null ? "Save" : "Create profile", p != null ? "Cancel" : "Skip for now",
                () =>
                {
                    titleEditingProfile = false;
                    titleDraft = null;
                    titleDirty = true;
                },
                () =>
                {
                    if (ProfileStore.Profile == null) ProfileStore.Skip();
                    titleEditingProfile = false;
                    titleDraft = null;
                    titleDirty = true;
                }));
            c.Add(card);
        }

        /// <summary>After "Replay the guided shift": New game is the guided first shift again, as a practice run.</summary>
        void TitleReplayNote(VisualElement c)
        {
            if (!titleReplay) return;
            // TitleScreen.module.css .update: a pale blue note with a blue line, the icon in blue, the words in dark ink
            var row = Ui.Row(10);
            row.style.marginBottom = 14;
            row.style.paddingTop = 9;
            row.style.paddingBottom = 9;
            row.style.paddingLeft = 12;
            row.style.paddingRight = 10;
            row.style.backgroundColor = Theme.Blue50;
            Theme.Border(row, Theme.Blue200);
            Ui.Round(row, 14);
            var text = Ui.T(runner.Slot > 0
                ? "Pick New game to play the guided first shift again as a practice run: it is not saved, and your career stays as you left it."
                : "Pick New game to play the guided first shift again.", Theme.FsBody, Theme.Ink800);
            Ui.Grow(text);
            Ui.Kids(row, new ProfileGlyph(ProfileGlyph.Kind.graduation, 16, Theme.Blue600), text);
            c.Add(row);
        }

        /// <summary>The guided shift's welcome greets the player by their first name.</summary>
        static string WelcomeTitle(int step, string title)
        {
            var p = ProfileStore.Profile;
            return step == TUTORIAL_STEP.welcome && p != null ? $"{title}, {Profiles.FirstName(p)}" : title;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The Settings card: the Advanced section

        /// <summary>The Advanced section: the developer tools (where this copy offers them), the saved game, its folder and the problem report.</summary>
        void BuildAdvancedSettings(VisualElement c, Action<string> section, Action<string, string, VisualElement> line)
        {
            section("Advanced");
            if (GameSettings.DevToolsOffered)
                line("Developer tools", "Shows the debug panel (the ` backtick key also toggles it). A career changed with the panel is marked “Developer tools used” on its saved game.",
                    StyleTs.Toggle(GameSettings.DevTools, v => GameSettings.Set("devTools", v)));
            int slot = runner.Slot;
            bool practice = runner.Practice;
            bool resetting = settingsConfirmReset && !practice && slot > 0;
            string hint = practice
                ? $"Practice run: not saved. Your career in slot {slot} stays as you left it."
                : resetting
                    ? $"This deletes the career in slot {slot}. Sure?"
                    : runner.CanSave
                        ? $"Saves to slot {slot} automatically every 30 seconds."
                        : runner.noSave
                            ? "Not saving: this game was started not to touch the saved games."
                            : "No career is open: Continue, New game or Load on the main menu opens one.";
            // SettingsMenu.tsx's Advanced: Reset a small secondary button; its question Keep (ghost) or Delete (danger)
            VisualElement control;
            if (resetting)
            {
                control = Ui.Row(6);
                var keep = StyleTb.Btn("Keep", () =>
                {
                    settingsConfirmReset = false;
                    titleDirty = true;
                }, StyleTb.Variant.ghost);
                var del = StyleTb.Btn("Delete", () =>
                {
                    settingsConfirmReset = false;
                    settingsOpen = false;
                    settingsOverGame = false;
                    runner.DeleteSlot(slot);
                    runner.OpenTitle();
                    Refresh($"Slot {slot} deleted.");
                }, StyleTb.Variant.danger);
                Ui.Kids(control, keep, del);
            }
            else
                control = StyleTb.Btn("Reset", () =>
                {
                    settingsConfirmReset = true;
                    titleDirty = true;
                }, StyleTb.Variant.secondary, !practice && slot > 0 && !runner.noSave);
            line("Saved game", hint, control);
            // where it is kept, how big it is and when it was last written
            if (slot > 0)
            {
                var path = GameRunner.SlotPath(slot);
                var info = new FileInfo(path);
                if (info.Exists)
                    line("Save file", $"Slot {slot} · {Path.GetFileName(path)} · {FileSize(info.Length)} · saved {Ago(info.LastWriteTimeUtc.ToString("o", CultureInfo.InvariantCulture))}", new VisualElement());
            }
            string folder = GameRunner.SaveDir;
            line("Folder", folder, StyleTb.Btn("Open folder", () =>
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    Application.OpenURL(new Uri(folder).AbsoluteUri);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"WareFlow: could not open {folder} ({e.Message}).");
                }
            }, StyleTb.Variant.secondary));
            // the logs, the version and build, the computer and the settings (and the save when asked) zipped into a file of
            // the player's choosing (HudProblemReport); nothing is sent
            BuildProblemReportSettings(line);
        }

        static string FileSize(long bytes)
        {
            if (bytes < 1024) return $"{bytes} bytes";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }
    }

    /// <summary>
    /// Where the player's profile is kept (the original's profileStore and the storage half of profile.ts): profile.json
    /// beside the save slots and settings, read once, written at once on saving; "Skip for now" is remembered in
    /// profile.skipped, so the title screen does not ask again at every launch. Without a usable folder the profile still
    /// lasts the session.
    /// </summary>
    public static class ProfileStore
    {
        static bool loaded;
        static PlayerProfile profile;
        static bool skipped;

        /// <summary>Raised after the profile is made, changed or skipped.</summary>
        public static event Action Changed;

        static string FilePath => Path.Combine(GameRunner.SaveDir, "profile.json");
        static string SkippedPath => Path.Combine(GameRunner.SaveDir, "profile.skipped");

        static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                if (File.Exists(FilePath)) profile = Profiles.Parse(File.ReadAllText(FilePath));
                skipped = File.Exists(SkippedPath) && File.ReadAllText(SkippedPath).Trim() == "1";
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: the profile could not be read ({e.Message}).");
            }
        }

        /// <summary>The player's profile, or null until they make one.</summary>
        public static PlayerProfile Profile
        {
            get
            {
                Load();
                return profile;
            }
        }

        /// <summary>The player chose to play without a profile for now.</summary>
        public static bool Skipped
        {
            get
            {
                Load();
                return skipped;
            }
        }

        /// <summary>Make or change the profile; false when the name is empty.</summary>
        public static bool Save(string name, string title, string badge)
        {
            var p = Profiles.Make(name, title, badge, Profile?.createdAt);
            if (p == null) return false;
            try
            {
                // written whole or not at all, so a failure keeps the profile there was
                string why = SafeFile.WriteAtomic(FilePath, p.ToJson(), null);
                if (why != null) throw new IOException(why);
                // a profile lost later (damaged, deleted) is asked for again
                if (File.Exists(SkippedPath)) File.Delete(SkippedPath);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: the profile could not be written ({e.Message}); it lasts this session.");
            }
            profile = p;
            skipped = false;
            Changed?.Invoke();
            return true;
        }

        /// <summary>"Skip for now" on the title screen's form.</summary>
        public static void Skip()
        {
            Load();
            try
            {
                Directory.CreateDirectory(GameRunner.SaveDir);
                File.WriteAllText(SkippedPath, "1");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: could not note the skipped profile ({e.Message}).");
            }
            skipped = true;
            Changed?.Invoke();
        }
    }

    /// <summary>The player's badge: their initials on its colour's gradient, or a person outline when there is no profile (the original Avatar).</summary>
    public sealed class ProfileAvatar : VisualElement
    {
        readonly Label initials;
        readonly ProfileGlyph empty;

        public ProfileAvatar(float size)
        {
            style.width = size;
            style.height = size;
            style.flexShrink = 0;
            style.alignItems = Align.Center;
            style.justifyContent = Justify.Center;
            Ui.Round(this, size / 2);
            pickingMode = PickingMode.Ignore;
            // Profile.module.css .avatar: white initials at 800 on the badge; outside it a 2 px white gap and a 1 px light line
            _ = new StyleTb.Rings(this, 2, Theme.Ink150, 1);
            initials = Ui.T("", Mathf.RoundToInt(size * 0.37f), Color.white, false, false);
            Theme.Weight(initials, 800);
            initials.pickingMode = PickingMode.Ignore;
            initials.style.unityTextAlign = TextAnchor.MiddleCenter;
            // .avatarEmpty: a person outline in the quieter ink on the light grey
            empty = new ProfileGlyph(ProfileGlyph.Kind.user, Mathf.Round(size * 0.5f), Theme.Ink400);
            Add(initials);
            Add(empty);
            Set(null, null);
        }

        public void Set(PlayerProfile p) => Set(p?.name, p?.badge);

        public void Set(string name, string badge)
        {
            string text = name != null ? Profiles.Initials(name) : "";
            bool has = text.Length > 0;
            initials.text = text;
            initials.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            empty.style.display = has ? DisplayStyle.None : DisplayStyle.Flex;
            style.backgroundImage = has ? new StyleBackground(BadgeTexture(badge)) : new StyleBackground(StyleKeyword.None);
            style.backgroundColor = has ? StyleTb.Clear : Theme.Ink100;
        }

        static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();

        /// <summary>A badge colour's gradient (CSS's linear-gradient(150deg, light, dark)), made once.</summary>
        public static Texture2D BadgeTexture(string badge)
        {
            var (light, dark) = Profiles.BadgeColors(badge);
            string key = light + dark;
            if (textures.TryGetValue(key, out var t) && t != null) return t;
            const int N = 32;
            t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = $"badge {badge}", hideFlags = HideFlags.DontSave };
            Color a = Palette.Hex(light), b = Palette.Hex(dark);
            // 150° points down and a little right on screen; the gradient line spans the square's corners along it
            float ang = 150 * Mathf.Deg2Rad;
            float dx = Mathf.Sin(ang), dy = -Mathf.Cos(ang);
            float len = Mathf.Abs(dx) + Mathf.Abs(dy);
            var px = new Color32[N * N];
            for (int row = 0; row < N; row++)
                for (int x = 0; x < N; x++)
                {
                    // the texture's first row is the bottom of the picture
                    float u = (x + 0.5f) / N - 0.5f, v = 1 - (row + 0.5f) / N - 0.5f;
                    px[row * N + x] = Color.Lerp(a, b, Mathf.Clamp01(0.5f + (u * dx + v * dy) / len));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            textures[key] = t;
            return t;
        }
    }

    /// <summary>The account side's line icons, in the original's style (lucide, on a 24-unit grid), drawn in one colour.</summary>
    public sealed class ProfileGlyph : VisualElement
    {
        public enum Kind { user, idCard, save, gamepad, logout, target, graduation, settings, help, play, check, alert }

        readonly Kind kind;
        readonly float stroke;
        Color tint;

        /// <summary>An icon of `size` px in one colour, its lines `stroke` units wide on the 24-unit grid (lucide's 2; the swatch's tick is 3).</summary>
        public ProfileGlyph(Kind kind, float size, Color tint, float stroke = 2f)
        {
            this.kind = kind;
            this.tint = tint;
            this.stroke = stroke;
            style.width = size;
            style.height = size;
            style.flexShrink = 0;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        /// <summary>The icon's colour (a button's ink as it is pointed at or turned on).</summary>
        public Color Tint
        {
            get => tint;
            set
            {
                if (tint == value) return;
                tint = value;
                MarkDirtyRepaint();
            }
        }

        static Angle Deg(float d) => Angle.Degrees(d);

        void Draw(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (!(r.width > 0) || !(r.height > 0)) return;
            float k = Mathf.Min(r.width, r.height) / 24f;
            float ox = r.x + (r.width - 24 * k) / 2, oy = r.y + (r.height - 24 * k) / 2;
            var p = mgc.painter2D;
            p.strokeColor = tint;
            p.fillColor = tint;
            p.lineWidth = Mathf.Max(1f, stroke * k);
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;

            Vector2 V(float x, float y) => new Vector2(ox + x * k, oy + y * k);
            void Line(float x0, float y0, float x1, float y1)
            {
                p.BeginPath();
                p.MoveTo(V(x0, y0));
                p.LineTo(V(x1, y1));
                p.Stroke();
            }
            void Circle(float cx, float cy, float rad, bool fill)
            {
                p.BeginPath();
                p.Arc(V(cx, cy), rad * k, Deg(0), Deg(360), ArcDirection.Clockwise);
                p.ClosePath();
                if (fill) p.Fill();
                else p.Stroke();
            }
            void Dot(float cx, float cy) => Circle(cx, cy, 1.2f, true);
            void Poly(bool close, bool fill, params float[] xy)
            {
                p.BeginPath();
                p.MoveTo(V(xy[0], xy[1]));
                for (int i = 2; i + 1 < xy.Length; i += 2) p.LineTo(V(xy[i], xy[i + 1]));
                if (close) p.ClosePath();
                if (fill) p.Fill();
                else p.Stroke();
            }
            void RoundRect(float x0, float y0, float x1, float y1, float rad)
            {
                p.BeginPath();
                p.MoveTo(V(x0 + rad, y0));
                p.LineTo(V(x1 - rad, y0));
                p.ArcTo(V(x1, y0), V(x1, y0 + rad), rad * k);
                p.LineTo(V(x1, y1 - rad));
                p.ArcTo(V(x1, y1), V(x1 - rad, y1), rad * k);
                p.LineTo(V(x0 + rad, y1));
                p.ArcTo(V(x0, y1), V(x0, y1 - rad), rad * k);
                p.LineTo(V(x0, y0 + rad));
                p.ArcTo(V(x0, y0), V(x0 + rad, y0), rad * k);
                p.ClosePath();
                p.Stroke();
            }

            switch (kind)
            {
                case Kind.user:
                    Circle(12, 8, 5, false);
                    p.BeginPath();
                    p.Arc(V(12, 21), 8 * k, Deg(180), Deg(360), ArcDirection.Clockwise);
                    p.Stroke();
                    break;
                case Kind.idCard:
                    RoundRect(2, 5, 22, 19, 2);
                    Circle(9, 11, 2, false);
                    p.BeginPath();
                    p.Arc(V(9, 16), 3 * k, Deg(200), Deg(340), ArcDirection.Clockwise);
                    p.Stroke();
                    Line(16, 10, 18, 10);
                    Line(16, 14, 18, 14);
                    break;
                case Kind.save:
                    Poly(true, false, 5, 3, 15.2f, 3, 21, 8.8f, 21, 19, 19, 21, 5, 21, 3, 19, 3, 5);
                    Poly(false, false, 17, 21, 17, 13, 7, 13, 7, 21);
                    Poly(false, false, 7, 3, 7, 7, 15, 7);
                    break;
                case Kind.gamepad:
                    RoundRect(2, 6, 22, 18, 4);
                    Line(6, 12, 10, 12);
                    Line(8, 10, 8, 14);
                    Dot(15, 13);
                    Dot(18, 11);
                    break;
                case Kind.logout:
                    Poly(false, false, 9, 21, 5, 21, 3, 19, 3, 5, 5, 3, 9, 3);
                    Poly(false, false, 16, 17, 21, 12, 16, 7);
                    Line(21, 12, 9, 12);
                    break;
                case Kind.target:
                    Circle(12, 12, 10, false);
                    Circle(12, 12, 6, false);
                    Circle(12, 12, 2, false);
                    break;
                case Kind.graduation:
                    Poly(true, false, 2, 10, 12, 5, 22, 10, 12, 15);
                    p.BeginPath();
                    p.MoveTo(V(6, 12));
                    p.LineTo(V(6, 16));
                    p.BezierCurveTo(V(9, 19), V(15, 19), V(18, 16));
                    p.LineTo(V(18, 12));
                    p.Stroke();
                    Line(22, 10, 22, 16);
                    break;
                case Kind.settings:
                    Circle(12, 12, 3, false);
                    Circle(12, 12, 7, false);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = (i * 45 + 22.5f) * Mathf.Deg2Rad;
                        Line(12 + Mathf.Cos(a) * 7, 12 + Mathf.Sin(a) * 7, 12 + Mathf.Cos(a) * 9.5f, 12 + Mathf.Sin(a) * 9.5f);
                    }
                    break;
                case Kind.help:
                    Circle(12, 12, 10, false);
                    p.BeginPath();
                    p.Arc(V(12, 10), 3 * k, Deg(200), Deg(360), ArcDirection.Clockwise);
                    p.BezierCurveTo(V(15, 12), V(12, 12.6f), V(12, 14));
                    p.Stroke();
                    Dot(12, 17.5f);
                    break;
                case Kind.play:
                    Poly(true, true, 7, 4, 20, 12, 7, 20);
                    break;
                case Kind.check:
                    Poly(false, false, 20, 6, 9, 17, 4, 12);
                    break;
                case Kind.alert:
                    Poly(true, false, 12, 3, 22, 20, 2, 20);
                    Line(12, 9, 12, 13);
                    Dot(12, 16.5f);
                    break;
            }
        }
    }
}
