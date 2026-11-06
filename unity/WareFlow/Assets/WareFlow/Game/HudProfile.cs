using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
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
        bool creditsOpen;

        static readonly Color ProfileGreen = Palette.Hex("#5fd38d");
        static readonly Color ProfileRed = Palette.Hex("#ff7a7a");
        static readonly Color ProfileBlueInk = Palette.Hex("#8fb1ff");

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
            practiceChip = Ui.Row(6);
            Ui.Round(practiceChip, 15);
            practiceChip.style.paddingLeft = 10;
            practiceChip.style.paddingRight = 2;
            practiceChip.style.paddingTop = 2;
            practiceChip.style.paddingBottom = 2;
            practiceChip.style.marginRight = 10;
            practiceChip.style.backgroundColor = BarUi.Tint(Ui.Blue, 0.18f);
            BarUi.Border(practiceChip, 1, BarUi.Tint(ProfileBlueInk, 0.35f));
            practiceChip.tooltip = "Practice run: nothing here is saved. Your career stays as you left it.";
            var text = Ui.T("Practice run · not saved", 12, ProfileBlueInk, true, false);
            practiceBack = Ui.Btn("Back to my career", PracticeBackToCareer, false, true, "Back to my career");
            Ui.Round(practiceBack, 12);
            Ui.Kids(practiceChip, new ProfileGlyph(ProfileGlyph.Kind.graduation, 14, ProfileBlueInk), text, practiceBack);
            practiceChip.style.display = DisplayStyle.None;
            bar.Add(practiceChip);
        }

        /// <summary>The badge, name and job title with the account menu, and the gear for Settings (after the bell, as in the original).</summary>
        void BuildProfileButton(VisualElement bar)
        {
            profileButton = Ui.Row(9);
            Ui.Round(profileButton, 8);
            Ui.Pad(profileButton, 3, 8);
            profileButton.style.marginLeft = 4;
            profileAvatar = new ProfileAvatar(30);
            profileText = new VisualElement();
            profileText.style.maxWidth = 168;
            profileText.style.minWidth = 0;
            profileName = Ui.T("", 12, Ui.Ink, true, false);
            profileRole = Ui.T("", 10, Ui.Muted, false, false);
            foreach (var l in new[] { profileName, profileRole })
            {
                l.style.overflow = Overflow.Hidden;
                l.style.textOverflow = TextOverflow.Ellipsis;
            }
            profileText.Add(profileName);
            profileText.Add(profileRole);
            Ui.Kids(profileButton, profileAvatar, profileText, new HudGlyphView(HudGlyph.chevron, 14, Ui.Muted));
            profileButton.RegisterCallback<PointerEnterEvent>(_ => profileHover = true);
            profileButton.RegisterCallback<PointerLeaveEvent>(_ => profileHover = false);
            profileButton.RegisterCallback<ClickEvent>(_ =>
            {
                if (account != AccountView.none) CloseAccount();
                else OpenAccount(AccountView.menu);
            });
            bar.Add(profileButton);

            gearButton = new Button(() =>
            {
                if (settingsOverGame) CloseSettingsOverGame();
                else OpenSettingsOverGame();
            }) { text = "", tooltip = "Settings" };
            gearButton.style.width = 34;
            gearButton.style.height = 30;
            gearButton.style.backgroundColor = Ui.ButtonBg;
            BarUi.Border(gearButton, 0, Color.clear);
            Ui.Round(gearButton, 6);
            Ui.Pad(gearButton, 0, 0);
            gearButton.style.marginLeft = 4;
            gearButton.style.marginRight = 4;
            gearButton.style.alignItems = Align.Center;
            gearButton.style.justifyContent = Justify.Center;
            gearButton.Add(new ProfileGlyph(ProfileGlyph.Kind.settings, 18, Ui.Ink));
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
                practiceBack.style.backgroundColor = over ? Ui.Blue : Ui.ButtonBg;
            }
            var p = ProfileStore.Profile;
            string sig = $"{p?.name}|{p?.title}|{p?.badge}|{practice}";
            if (sig != profileBarSig)
            {
                profileBarSig = sig;
                string name = p?.name ?? "Your profile", role = p?.title ?? "Not set up yet";
                profileName.text = name;
                profileRole.text = role;
                profileButton.tooltip = $"{name} · {role}";
                profileAvatar.Set(p);
                // a practice run's chip takes the room of the name and title (the account menu still shows them)
                BarUi.Show(profileText, !practice);
            }
            profileButton.style.backgroundColor = account != AccountView.none ? BarUi.Tint(Ui.Blue, 0.3f) : profileHover ? Ui.CardHover : new Color(1, 1, 1, 0);
            gearButton.style.backgroundColor = settingsOverGame ? BarUi.Tint(Ui.Blue, 0.3f) : Ui.ButtonBg;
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
                var head = Ui.Row(10);
                Ui.Pad(head, 8, 10);
                head.style.paddingBottom = 10;
                head.style.marginBottom = 4;
                head.style.borderBottomWidth = 1;
                head.style.borderBottomColor = Ui.Line;
                var av = new ProfileAvatar(38);
                av.Set(p);
                var text = new VisualElement();
                Ui.Grow(text);
                var n = Ui.T(p.name, 13, Ui.Ink, true, false);
                var t = Ui.T(p.title, 11, Ui.Muted, false, false);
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
                string to = accountLeaving;
                var box = new VisualElement();
                box.style.marginTop = 4;
                Ui.Pad(box, 10, 10);
                box.style.borderTopWidth = 1;
                box.style.borderTopColor = Ui.Line;
                box.Add(Ui.T($"This game can’t be saved in this window. {(to == "quit" ? "Quit" : "Leave it")} anyway?", 12, ProfileRed));
                var actions = Ui.Row(6);
                actions.style.marginTop = 8;
                var stay = Ui.Btn("Stay", () =>
                {
                    accountLeaving = null;
                    accountDirty = true;
                });
                stay.style.backgroundColor = Color.clear;
                stay.style.color = Ui.Muted;
                var leave = Ui.Btn(to == "quit" ? "Quit" : "Leave", () => AccountLeave(to));
                leave.style.backgroundColor = Palette.Hex("#c0392b");
                Ui.Kids(actions, stay, leave);
                box.Add(actions);
                c.Add(box);
            }
        }

        static VisualElement AccountItem(ProfileGlyph.Kind icon, string label, Action onClick, string note = null)
        {
            var row = Ui.Row(10);
            row.style.height = 34;
            Ui.Pad(row, 0, 10);
            Ui.Round(row, 6);
            var text = Ui.T(label, 13, Ui.Ink, false, false);
            Ui.Grow(text);
            Ui.Kids(row, new ProfileGlyph(icon, 16, Ui.Muted), text);
            if (!string.IsNullOrEmpty(note)) Ui.Kids(row, Ui.T(note, 11, ProfileGreen, false, false));
            return Ui.Clickable(row, onClick);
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
            var form = new VisualElement { name = heading };
            var preview = Ui.Row(12);
            var av = new ProfileAvatar(46);
            var previewText = new VisualElement();
            Ui.Grow(previewText);
            previewText.Add(Ui.T(heading, 15, Ui.Ink, true, false));
            var line = Ui.T("", 12, Ui.Muted, false, false);
            line.style.overflow = Overflow.Hidden;
            line.style.textOverflow = TextOverflow.Ellipsis;
            previewText.Add(line);
            Ui.Kids(preview, av, previewText);
            form.Add(preview);
            if (!string.IsNullOrEmpty(intro))
            {
                var i = Ui.T(intro, 13, Ui.Muted);
                i.style.marginTop = 12;
                form.Add(i);
            }
            form.Add(FieldLabel("Your name"));
            var name = ProfileInput(d.name, Profiles.NAME_MAX, "e.g. Sam Rivera", out var nameBox);
            form.Add(name);
            form.Add(FieldLabel("Job title"));
            var title = ProfileInput(d.title, Profiles.TITLE_MAX, Profiles.DEFAULT_TITLE, out _);
            form.Add(title);
            form.Add(FieldLabel("Badge colour"));
            // why it cannot be saved yet (made here: the swatches redraw the form)
            var error = Ui.Row(6);
            error.style.marginTop = 10;
            var errorText = Ui.T("", 12, ProfileRed, false, false);
            Ui.Kids(error, new ProfileGlyph(ProfileGlyph.Kind.alert, 14, ProfileRed), errorText);
            var swatches = new VisualElement();
            swatches.style.flexDirection = FlexDirection.Row;
            swatches.style.flexWrap = Wrap.Wrap;
            swatches.style.marginTop = 6;
            var swatchViews = new List<(string id, VisualElement el, ProfileGlyph check)>();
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
                var check = new ProfileGlyph(ProfileGlyph.Kind.check, 14, Color.white);
                sw.Add(check);
                sw.RegisterCallback<ClickEvent>(_ =>
                {
                    d.badge = id;
                    Redraw();
                });
                swatchViews.Add((id, sw, check));
                swatches.Add(sw);
            }
            form.Add(swatches);
            form.Add(error);
            var actions = Ui.Row(6);
            actions.style.justifyContent = Justify.FlexEnd;
            actions.style.marginTop = 12;
            var cancel = Ui.Btn(cancelLabel, onCancel);
            cancel.style.backgroundColor = Color.clear;
            cancel.style.color = Ui.Muted;
            Ui.Kids(actions, cancel, Ui.Btn(submitLabel, Submit, true));
            form.Add(actions);

            void Redraw()
            {
                av.Set(d.name, d.badge);
                string n = Profiles.CleanText(d.name, Profiles.NAME_MAX), t = Profiles.CleanText(d.title, Profiles.TITLE_MAX);
                line.text = $"{(n.Length > 0 ? n : "Your name")} · {(t.Length > 0 ? t : Profiles.DEFAULT_TITLE)}";
                foreach (var (id, el, check) in swatchViews)
                {
                    bool on = id == d.badge;
                    BarUi.Border(el, on ? 2 : 0, on ? Ui.Ink : Color.clear);
                    check.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                }
                bool bad = !string.IsNullOrEmpty(d.error);
                errorText.text = d.error ?? "";
                error.style.display = bad ? DisplayStyle.Flex : DisplayStyle.None;
                if (nameBox != null) BarUi.Border(nameBox, 1, bad ? ProfileRed : new Color(1, 1, 1, 0.14f));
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
            var l = Ui.T(text.ToUpperInvariant(), 10, Ui.Muted, true, false);
            l.style.letterSpacing = 0.8f;
            l.style.marginTop = 12;
            return l;
        }

        /// <summary>A one-line text field in the HUD's look, with its placeholder drawn over it while it is empty.</summary>
        static TextField ProfileInput(string value, int max, string placeholder, out VisualElement box)
        {
            var f = new TextField { value = value ?? "", maxLength = max };
            f.style.marginLeft = 0;
            f.style.marginRight = 0;
            f.style.marginTop = 5;
            f.style.marginBottom = 0;
            box = f.Q(TextField.textInputUssName);
            var ghost = Ui.T(placeholder, 13, Ui.Faint, false, false);
            ghost.pickingMode = PickingMode.Ignore;
            ghost.style.position = Position.Absolute;
            ghost.style.left = 10;
            ghost.style.top = 7;
            if (box != null)
            {
                box.style.backgroundColor = new Color(1, 1, 1, 0.06f);
                BarUi.Border(box, 1, new Color(1, 1, 1, 0.14f));
                Ui.Round(box, 8);
                box.style.height = 32;
                box.style.paddingLeft = 10;
                box.style.paddingRight = 10;
                box.style.fontSize = 13;
                box.style.color = Ui.Ink;
                box.Query<TextElement>().ForEach(t => t.style.color = Ui.Ink);
                box.Add(ghost);
            }
            else f.Add(ghost);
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
            var p = ProfileStore.Profile;
            var chip = Ui.Row(8);
            Ui.Round(chip, 10);
            Ui.Pad(chip, 4, 10);
            chip.style.backgroundColor = new Color(1, 1, 1, 0.05f);
            var av = new ProfileAvatar(30);
            av.Set(p);
            var text = new VisualElement();
            text.style.maxWidth = 180;
            var a = Ui.T(p != null ? p.name : "Create profile", 12, Ui.Ink, true, false);
            var b = Ui.T(p != null ? "Edit profile" : "Not set up yet", 10, Ui.Muted, false, false);
            a.style.overflow = Overflow.Hidden;
            a.style.textOverflow = TextOverflow.Ellipsis;
            text.Add(a);
            text.Add(b);
            Ui.Kids(chip, av, text);
            return Ui.Clickable(chip, () =>
            {
                titleError = null;
                titleNotice = null;
                replacing = null;
                confirmDelete = 0;
                titleEditingProfile = true;
                titleDraft = null;
                titleDirty = true;
            }, p != null ? "Edit your profile" : "Create your profile");
        }

        /// <summary>The title screen's profile form, when it is open.</summary>
        void TitleProfileFormCard(VisualElement c)
        {
            var p = ProfileStore.Profile;
            titleDraft ??= ProfileDraft.From(p);
            var card = Ui.CardBox();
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
            var row = Ui.Row(8);
            row.style.marginBottom = 10;
            var text = Ui.T(runner.Slot > 0
                ? "Pick New game to play the guided first shift again as a practice run: it is not saved, and your career stays as you left it."
                : "Pick New game to play the guided first shift again.", 12, Ui.Ink);
            Ui.Grow(text);
            Ui.Kids(row, new ProfileGlyph(ProfileGlyph.Kind.graduation, 16, ProfileBlueInk), text);
            c.Add(row);
        }

        /// <summary>The guided shift's welcome greets the player by their first name.</summary>
        static string WelcomeTitle(int step, string title)
        {
            var p = ProfileStore.Profile;
            return step == TUTORIAL_STEP.welcome && p != null ? $"{title}, {Profiles.FirstName(p)}" : title;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The Settings card: the sound credits and the Advanced section

        static readonly Dictionary<string, string> SOUND_LABEL = new Dictionary<string, string>
        {
            ["click"] = "Click",
            ["chime"] = "Chime",
            ["success"] = "Success",
            ["warning"] = "Warning",
            ["cash"] = "Cash register",
            ["load-clunk"] = "Pallet clunk",
            ["reverse-beep"] = "Reversing beeper",
            ["engine-idle"] = "Truck engines",
            ["forklift-motor"] = "Forklift motors",
            ["yard-ambience"] = "Yard ambience",
        };

        /// <summary>Who recorded each sound, with licences (the files list their edits in Resources/Audio/CREDITS.md, which this reads).</summary>
        void BuildSoundCredits(VisualElement c)
        {
            var credits = SoundCredits.All;
            if (credits.Count == 0) return;
            var head = Ui.Row(6);
            head.style.marginTop = 10;
            Ui.Kids(head, new HudGlyphView(HudGlyph.chevron, 13, Ui.Muted), Ui.T("Sound credits", 13, Ui.Ink, false, false));
            if (!creditsOpen) head[0].style.rotate = new Rotate(-90);
            Ui.Clickable(head, () =>
            {
                creditsOpen = !creditsOpen;
                titleDirty = true;
            });
            c.Add(head);
            if (!creditsOpen) return;
            var list = new VisualElement();
            list.style.paddingLeft = 19;
            foreach (var cr in credits)
            {
                var item = new VisualElement();
                item.style.marginTop = 6;
                item.Add(Ui.T(SOUND_LABEL.TryGetValue(cr.file, out var label) ? label : cr.file, 12, Ui.Ink, true, false));
                foreach (var src in cr.sources)
                {
                    var row = new VisualElement();
                    row.style.flexDirection = FlexDirection.Row;
                    row.style.flexWrap = Wrap.Wrap;
                    row.Add(Ui.T($"{src.title} by ", 11, Ui.Muted, false, false));
                    string link = src.link;
                    var who = Ui.T(src.author, 11, ProfileBlueInk, false, false);
                    who.tooltip = link;
                    who.RegisterCallback<ClickEvent>(_ => Application.OpenURL(link));
                    row.Add(who);
                    row.Add(Ui.T($" ({src.license})", 11, Ui.Muted, false, false));
                    item.Add(row);
                }
                if (cr.license != "CC0 1.0") item.Add(Ui.T($"This sample: {cr.license}", 10, Ui.Faint, false, false));
                list.Add(item);
            }
            c.Add(list);
        }

        /// <summary>The Advanced section: the developer tools (where this copy offers them) and the saved game.</summary>
        void BuildAdvancedSettings(VisualElement c, Action<string> section, Action<string, string, VisualElement> line)
        {
            section("Advanced");
            if (GameSettings.DevToolsOffered)
                line("Developer tools", "Shows the debug panel (the ` backtick key also toggles it). A career changed with the panel is marked “Developer tools used” on its saved game.",
                    Ui.Segmented(GameSettings.DevTools, new[] { (true, "On"), (false, "Off") }, v => GameSettings.Set("devTools", v)));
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
            VisualElement control;
            if (resetting)
            {
                control = Ui.Row(6);
                var keep = Ui.Btn("Keep", () =>
                {
                    settingsConfirmReset = false;
                    titleDirty = true;
                });
                keep.style.backgroundColor = Color.clear;
                keep.style.color = Ui.Muted;
                var del = Ui.Btn("Delete", () =>
                {
                    settingsConfirmReset = false;
                    settingsOpen = false;
                    settingsOverGame = false;
                    runner.DeleteSlot(slot);
                    runner.OpenTitle();
                    Refresh($"Slot {slot} deleted.");
                });
                del.style.backgroundColor = Palette.Hex("#c0392b");
                Ui.Kids(control, keep, del);
            }
            else
                control = Ui.Btn("Reset", () =>
                {
                    settingsConfirmReset = true;
                    titleDirty = true;
                }, false, !practice && slot > 0 && !runner.noSave);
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
            line("Folder", folder, Ui.Btn("Open folder", () =>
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
            }));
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
                Directory.CreateDirectory(GameRunner.SaveDir);
                File.WriteAllText(FilePath, p.ToJson());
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

    /// <summary>The sound credits, read from Resources/Audio/CREDITS.md (the original's audio/credits.ts is generated from the same file).</summary>
    static class SoundCredits
    {
        public sealed class Source
        {
            public string title, author, license, link;
        }

        public sealed class Credit
        {
            public string file, license;
            public readonly List<Source> sources = new List<Source>();
        }

        static List<Credit> all;

        static readonly Regex Heading = new Regex(@"^## (?<file>[\w-]+)\.\w+ \((?<license>[^)]+)\)\s*$");
        static readonly Regex SourceLine = new Regex("^- \"(?<title>[^\"]+)\" by (?<author>.+?), (?<license>CC[^:]*): (?<link>https?://\\S+)");

        public static List<Credit> All
        {
            get
            {
                if (all != null) return all;
                all = new List<Credit>();
                var text = Resources.Load<TextAsset>("Audio/CREDITS")?.text;
                if (string.IsNullOrEmpty(text)) return all;
                Credit at = null;
                foreach (var raw in text.Split('\n'))
                {
                    string l = raw.TrimEnd('\r');
                    var h = Heading.Match(l);
                    if (h.Success)
                    {
                        at = new Credit { file = h.Groups["file"].Value, license = h.Groups["license"].Value };
                        all.Add(at);
                        continue;
                    }
                    var m = SourceLine.Match(l);
                    if (m.Success && at != null)
                        at.sources.Add(new Source { title = m.Groups["title"].Value, author = m.Groups["author"].Value, license = m.Groups["license"].Value, link = m.Groups["link"].Value.TrimEnd('.') });
                }
                return all;
            }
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
            BarUi.Border(this, 1, new Color(1, 1, 1, 0.18f));
            pickingMode = PickingMode.Ignore;
            initials = Ui.T("", Mathf.RoundToInt(size * 0.37f), Color.white, true, false);
            initials.pickingMode = PickingMode.Ignore;
            initials.style.unityTextAlign = TextAnchor.MiddleCenter;
            empty = new ProfileGlyph(ProfileGlyph.Kind.user, Mathf.Round(size * 0.5f), Ui.Faint);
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
            style.backgroundColor = has ? Color.clear : new Color(1, 1, 1, 0.1f);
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
        readonly Color tint;

        public ProfileGlyph(Kind kind, float size, Color tint)
        {
            this.kind = kind;
            this.tint = tint;
            style.width = size;
            style.height = size;
            style.flexShrink = 0;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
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
            p.lineWidth = Mathf.Max(1f, 2f * k);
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
