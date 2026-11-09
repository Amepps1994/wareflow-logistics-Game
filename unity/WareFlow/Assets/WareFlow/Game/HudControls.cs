using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The lettered keyboard shortcuts and how they are rebound (the original `config/keys.ts`, Settings → Controls).
    /// Pan and rotate go by where the keys sit, the digits set the speed and Space pauses, so those stay fixed; the rest
    /// go by the character typed and can be moved to another key. A binding is kept in the settings (`keybinds`, as the
    /// original saves it: the actions moved off their default key, each by the lower-case character that now types it).
    /// The shortcut handler (HudKeys) turns the character typed back into the default one its switch knows
    /// (<see cref="Resolve"/>), and a default letter whose action has moved is inert, so nothing fires twice. A key that
    /// goes by where it sits does only that on any layout: no shortcut can be moved to the character the layout prints
    /// on it (Z on the W key of an AZERTY keyboard), and the character it types fires no shortcut (<see cref="OnPositionalKey"/>).
    /// </summary>
    public static class Keybinds
    {
        public sealed class Def
        {
            public readonly string id, label;
            /// <summary>The default character.</summary>
            public readonly string key;

            public Def(string id, string label, string key)
            {
                this.id = id;
                this.label = label;
                this.key = key;
            }
        }

        public static readonly Def[] SHORTCUTS =
        {
            new Def("focus", "Focus the selected unit (twice to follow)", "f"),
            new Def("nextIssue", "Next thing that needs attention", "n"),
            new Def("goals", "Goals and achievements", "g"),
            new Def("page", "Close the open page, or open it again", "v"),
            new Def("schedule", "Dock schedule: booked arrivals you can move (again to close)", "b"),
            new Def("reset", "Reset the camera", "r"),
            new Def("overview", "Whole-site view", "o"),
            new Def("operations", "Operations view: docks, racks and sorting, roof lifted (again to go back)", "i"),
            new Def("roof", "Roof: auto, open, closed", "c"),
            new Def("labels", "Labels: smart, all, off", "l"),
            new Def("search", "Search", "/"),
            new Def("help", "Controls help", "h"),
            // the other six tabs, each on a key of its own (again to close, as G and B). Last in the list: a key a player
            // had already moved one of the shortcuts above onto stays with that shortcut (Resolve takes the first), and
            // Settings → Controls says which tab lost it
            new Def("tabOverview", "Overview tab (again to close)", "m"),
            new Def("tabContracts", "Contracts tab (again to close)", "j"),
            new Def("tabStock", "Stock tab (again to close)", "k"),
            new Def("tabStaff", "Staff tab (again to close)", "t"),
            new Def("tabUpgrades", "Upgrades tab (again to close)", "u"),
            new Def("tabPerformance", "Performance tab (again to close)", "p"),
            // the newest day report again once its card is closed (HudOverlays.ToggleLastReport), Y for yesterday's. Last
            // for the same reason as the tab keys
            new Def("lastReport", "Last day report (again to close)", "y"),
            // the whole HUD hidden for a screenshot while the world goes on (HudKeys, HudHide), X for "no HUD": again or
            // Escape shows it. Last for the same reason as the tab keys
            new Def("hideHud", "Hide the HUD for a screenshot (again or Esc to show it)", "x"),
        };

        /// <summary>The tab each tab shortcut opens (G and B open Goals and the Dock schedule).</summary>
        public static readonly (string id, HudTab tab)[] TAB_KEYS =
        {
            ("tabOverview", HudTab.overview), ("tabContracts", HudTab.contracts), ("tabStock", HudTab.stock), ("tabStaff", HudTab.staff),
            ("tabUpgrades", HudTab.upgrades), ("tabPerformance", HudTab.performance), ("goals", HudTab.goals), ("schedule", HudTab.schedule),
        };

        /// <summary>The shortcut that opens a tab.</summary>
        public static string TabKeyId(HudTab t) => Array.Find(TAB_KEYS, x => x.tab == t).id;

        /// <summary>
        /// Up to `n` letters no shortcut is on now and a shortcut may be moved to (for the note that refuses a key), from
        /// the far end of the alphabet first, where the free ones are.
        /// </summary>
        public static string FreeLetters(int n)
        {
            var kb = Current;
            var free = new List<string>();
            for (char ch = 'z'; ch >= 'a' && free.Count < n; ch--)
            {
                string k = ch.ToString();
                if (KeyAllowed(k) && UsedBy(k, kb) == null) free.Add(KeyCap(k));
            }
            free.Reverse();
            return free.Count == 0 ? "" : free.Count == 1 ? free[0] : string.Join(", ", free.GetRange(0, free.Count - 1)) + " or " + free[free.Count - 1];
        }

        static readonly Dictionary<string, Def> BY_ID = new Dictionary<string, Def>();

        /// <summary>
        /// The keys that stay fixed: Space, the speed digits, pan and rotate by position, zoom, the sites, the debug panel.
        /// The speed digits are every digit a speed key types: the top row's 1 to 4 and the number pad's 1, 2, 4 and 8
        /// (GameRunner), so a shortcut on 8 would fire with the number pad's 8× as well. What another layout prints on
        /// the keys that go by position is refused as well (<see cref="KeyAllowed"/>).
        /// </summary>
        static readonly HashSet<string> RESERVED = new HashSet<string> { " ", "1", "2", "3", "4", "8", "w", "a", "s", "d", "q", "e", "+", "=", "-", "_", "[", "]", "`", "?", "Escape", "Tab" };

        /// <summary>
        /// The pause key and the speed keys as the HUD's text names them (the guided shift's card): fixed, as RESERVED keeps
        /// them (GameRunner reads Space, and the top row's 1 to 4 by where they sit).
        /// </summary>
        public const string PAUSE_CAP = "Space", SPEED_CAPS = "1 to 4";

        static readonly Dictionary<string, string> NONE = new Dictionary<string, string>();
        static Dictionary<string, string> current;

        static Keybinds()
        {
            foreach (var s in SHORTCUTS) BY_ID[s.id] = s;
            // any change to the settings (a binding, a save's settings adopted) reads them again
            GameSettings.Changed += _ => current = null;
        }

        public static Def DefOf(string id) => id != null && BY_ID.TryGetValue(id, out var d) ? d : null;

        /// <summary>The player's bindings now (from the settings, made safe).</summary>
        public static Dictionary<string, string> Current
        {
            get
            {
                if (current != null) return current;
                try
                {
                    current = Sanitize(GameSettings.All.TryGetValue("keybinds", out var raw) ? raw : null);
                }
                catch (Exception)
                {
                    current = new Dictionary<string, string>();
                }
                return current;
            }
        }

        /// <summary>
        /// A key a shortcut may be moved to: one printed character that is not one of the fixed keys, nor what the
        /// player's layout prints on a key that goes by where it sits (AZERTY's Z on the W key would pan and fire it).
        /// </summary>
        public static bool KeyAllowed(string key) => key != null && key.Length == 1 && !char.IsWhiteSpace(key[0]) && !char.IsControl(key[0]) && !RESERVED.Contains(key.ToLowerInvariant()) && !OnPositionalKey(key);

        /// <summary>How many keys go by where they sit (<see cref="PositionalKey"/>).</summary>
        const int POSITIONAL = 10;

        /// <summary>The keys that go by where they sit: pan (W A S D) and rotate (Q E) in CameraRig, the top row's speed keys 1 to 4 in GameRunner.</summary>
        static UnityEngine.InputSystem.Controls.KeyControl PositionalKey(Keyboard kb, int i) => i switch
        {
            0 => kb.wKey,
            1 => kb.aKey,
            2 => kb.sKey,
            3 => kb.dKey,
            4 => kb.qKey,
            5 => kb.eKey,
            6 => kb.digit1Key,
            7 => kb.digit2Key,
            8 => kb.digit3Key,
            _ => kb.digit4Key,
        };

        /// <summary>
        /// Whether the player's layout prints `key` (one character, either case) on a key that goes by where it sits, or
        /// with `held` on one held down now or pressed this frame: Z for the W key on AZERTY, O for the S key on Dvorak, R
        /// and F for the S and E keys on Colemak. False with no keyboard.
        /// </summary>
        public static bool OnPositionalKey(string key, bool held = false)
        {
            var kb = Keyboard.current;
            if (kb == null || key == null || key.Length != 1) return false;
            for (int i = 0; i < POSITIONAL; i++)
            {
                var k = PositionalKey(kb, i);
                if (k == null || (held && !k.isPressed && !k.wasPressedThisFrame)) continue;
                string printed = k.displayName;
                if (printed != null && printed.Length == 1 && string.Equals(printed, key, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>The character bound to an action now.</summary>
        public static string BoundKey(string id, Dictionary<string, string> kb) => kb != null && kb.TryGetValue(id, out var k) ? k : BY_ID[id].key;

        /// <summary>The action a character is bound to, if any.</summary>
        public static string UsedBy(string key, Dictionary<string, string> kb)
        {
            string k = key.ToLowerInvariant();
            foreach (var s in SHORTCUTS)
                if (BoundKey(s.id, kb) == k) return s.id;
            return null;
        }

        /// <summary>Bindings read from storage, made safe: known actions, allowed characters, no two on one key.</summary>
        public static Dictionary<string, string> Sanitize(JToken raw)
        {
            var o = new Dictionary<string, string>();
            if (!(raw is JObject obj)) return o;
            var taken = new HashSet<string>();
            foreach (var s in SHORTCUTS)
            {
                var v = obj[s.id];
                if (v == null || v.Type != JTokenType.String) continue;
                string k = ((string)v).ToLowerInvariant();
                if (k == s.key || !KeyAllowed(k) || taken.Contains(k)) continue;
                o[s.id] = k;
                taken.Add(k);
            }
            // a default key another action moved onto wins over the action that still sits on it (the original's two
            // closing passes, kept as they are: together they leave such an action on its default)
            foreach (var s in SHORTCUTS)
                if (!o.ContainsKey(s.id) && taken.Contains(s.key)) o[s.id] = s.key;
            foreach (var s in SHORTCUTS)
                if (o.TryGetValue(s.id, out var k) && k == s.key) o.Remove(s.id);
            return o;
        }

        /// <summary>
        /// The character the shortcut switch knows for the character typed: the default of the action bound to it, the
        /// character itself when nothing is bound there, or nothing for a default letter whose action has moved away.
        /// </summary>
        public static string Resolve(string lower, Dictionary<string, string> kb)
        {
            if (kb == null || kb.Count == 0) return lower;
            foreach (var s in SHORTCUTS)
                if (BoundKey(s.id, kb) == lower) return s.key;
            foreach (var s in SHORTCUTS)
                if (s.key == lower) return "";
            return lower;
        }

        /// <summary>"F", "/": how a bound key is printed.</summary>
        public static string KeyCap(string key) => key.Length == 1 ? key.ToUpperInvariant() : key;

        /// <summary>The key an action is on now, as printed ("F").</summary>
        public static string Cap(string id) => KeyCap(BoundKey(id, Current));

        /// <summary>
        /// The action's key fires it: no shortcut earlier in the list is on the same key. A key a player moved a shortcut
        /// onto before a later one came with it as its default stays with the earlier one (Resolve takes the first), and
        /// the later one has no working key until it is given one (Settings → Controls says so).
        /// </summary>
        public static bool Fires(string id)
        {
            var kb = Current;
            return UsedBy(BoundKey(id, kb), kb) == id;
        }

        /// <summary>The key an action is on now, as printed, when it fires it; null when another shortcut has it first.</summary>
        public static string CapIfFires(string id) => Fires(id) ? Cap(id) : null;

        /// <summary>Keep new bindings in the settings (an empty set: the default keys).</summary>
        public static void Save(Dictionary<string, string> kb)
        {
            var o = new JObject();
            foreach (var s in SHORTCUTS)
                if (kb.TryGetValue(s.id, out var k)) o[s.id] = k;
            GameSettings.Set("keybinds", o);
        }

        public static Dictionary<string, string> Copy(Dictionary<string, string> kb) => new Dictionary<string, string>(kb ?? NONE);
    }

    /// <summary>
    /// The player's controls beyond the keys themselves: Settings → Controls (the original SettingsMenu's KeyBinder), the
    /// floating camera toolbar (the original CameraToolbar: zoom, rotate, reset, whole site, Operations view, roof,
    /// labels, heat map, follow), and touch on the world (the original worldInput.ts and touchGestures.ts: tap selects,
    /// double tap focuses, a long press opens the orders menu, one finger pans, two pan, pinch to zoom and twist to turn).
    /// </summary>
    public sealed partial class Hud
    {
        // -------------------------------------------------------------------------------------------------------------
        // Settings → Controls

        /// <summary>The action waiting for its new key, and what the last key pressed for it was refused for.</summary>
        string bindListening, bindNote;

        /// <summary>
        /// The lettered shortcuts and the key each is on: click a key, press the new one. Space, the speed digits, pan and
        /// rotate (which go by where the keys sit), zoom and the site keys stay as they are.
        /// </summary>
        void BuildControlsSettings(VisualElement c)
        {
            // SettingsMenu's Controls group: its heading, how it works, then each shortcut with its key cap (primitives' .kbd)
            // on a small secondary button, blue while it waits for the new key
            c.Add(StyleTs.GroupHead("Controls"));
            c.Add(StyleTs.Note("Click a key and press the one you want (Esc gives up). Space, the speed keys (1 to 4, and the number pad's 1, 2, 4 and 8), pan and rotate, zoom and the site keys stay where they are."));
            var kb = Keybinds.Current;
            foreach (var def in Keybinds.SHORTCUTS)
            {
                string id = def.id;
                bool listening = bindListening == id;
                void Pick()
                {
                    bindNote = null;
                    bindListening = bindListening == id ? null : id;
                    titleDirty = true;
                }
                Button b;
                if (listening) b = StyleTs.Btn("Press a key…", Pick, StyleTs.Kind.Primary);
                else
                {
                    b = StyleTs.Btn("", Pick);
                    b.Add(StyleTs.Kbd(Keybinds.KeyCap(Keybinds.BoundKey(id, kb))));
                }
                b.style.minWidth = 44;
                ControlsLine(c, def.label, b);
                // a key moved onto before this shortcut came with its own default there stays with the one it was moved
                // for (Keybinds.Resolve takes the first), so this one does not fire until it is given a key of its own
                string bound = Keybinds.BoundKey(id, kb);
                string first = Keybinds.UsedBy(bound, kb);
                if (!listening && first != null && first != id)
                    c.Add(StyleTs.Note($"{Keybinds.KeyCap(bound)} also does “{Short(Keybinds.DefOf(first).label)}”, which comes first: click the key above to give this one a key of its own."));
            }
            if (bindNote != null) c.Add(StyleTs.Note(bindNote));
            if (kb.Count > 0)
            {
                var reset = StyleTs.Btn("Reset", () =>
                {
                    bindNote = null;
                    bindListening = null;
                    Keybinds.Save(new Dictionary<string, string>());
                    // the panel's hints name the keys: drawn again with the default ones
                    panelDirty = true;
                }, StyleTs.Kind.Ghost, "rotate-ccw");
                ControlsLine(c, "Default keys", reset);
            }
        }

        /// <summary>A shortcut's label without its closing note in brackets ("Staff tab (again to close)" → "Staff tab").</summary>
        static string Short(string label)
        {
            int cut = label.IndexOf(" (", StringComparison.Ordinal);
            return cut > 0 ? label.Substring(0, cut) : label;
        }

        /// <summary>A label as it reads inside a sentence: its first letter in lower case, the rest as written ("Hide the HUD" → "hide the HUD").</summary>
        static string LowerFirst(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);

        /// <summary>A label and its control on one line, as the other settings are laid out (HudTitle's Line: primitives' .field).</summary>
        static void ControlsLine(VisualElement c, string label, VisualElement control) => c.Add(StyleTs.Field(label, null, control));

        /// <summary>
        /// While an action waits for its new key, the next key pressed is that key (Escape gives up and leaves Settings
        /// open): every key is taken, nothing else hears it. True while waiting. Settings is on screen on the title
        /// screen or over the game (the top bar's gear, HudProfile); once it closes, nothing waits.
        /// </summary>
        bool BindKeys(Keyboard kb)
        {
            if (bindListening == null) return false;
            if (!settingsOpen || !(runner.InTitle || settingsOverGame))
            {
                bindListening = null;
                bindNote = null;
                return false;
            }
            if (kb == null) return true;
            if (kb.escapeKey.wasPressedThisFrame)
            {
                bindListening = null;
                bindNote = null;
                titleDirty = true;
                return true;
            }
            string key = null;
            foreach (var ch in typedChars)
                if (!char.IsControl(ch))
                {
                    key = ch.ToString();
                    break;
                }
            // the keys that type nothing, by the names the original's browser gives them
            if (key == null)
            {
                if (kb.tabKey.wasPressedThisFrame) key = "Tab";
                else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) key = "Enter";
                else if (kb.backspaceKey.wasPressedThisFrame) key = "Backspace";
                else if (kb.upArrowKey.wasPressedThisFrame) key = "ArrowUp";
                else if (kb.downArrowKey.wasPressedThisFrame) key = "ArrowDown";
                else if (kb.leftArrowKey.wasPressedThisFrame) key = "ArrowLeft";
                else if (kb.rightArrowKey.wasPressedThisFrame) key = "ArrowRight";
            }
            if (key != null) BindPress(key);
            return true;
        }

        void BindPress(string pressed)
        {
            var kb = Keybinds.Current;
            string key = pressed.ToLowerInvariant();
            titleDirty = true;
            if (!Keybinds.KeyAllowed(key))
            {
                string free = Keybinds.FreeLetters(3);
                bindNote = key == " " ? "Space pauses; it cannot be moved." : $"{Keybinds.KeyCap(pressed)} is spoken for (pause, speed, pan, rotate, zoom, the sites).{(free != "" ? $" Try a letter such as {free}." : " Move another shortcut off its key first.")}";
                return;
            }
            string other = Keybinds.UsedBy(key, kb);
            if (other != null && other != bindListening)
            {
                bool opens = other == "help" || other == "lastReport" || other.StartsWith("tab", StringComparison.Ordinal);
                // (the label's first letter only: "hide the HUD", not "hide the hud")
                bindNote = $"{Keybinds.KeyCap(key)} already {(opens ? "opens the" : "does")} {LowerFirst(Short(Keybinds.DefOf(other).label))}.";
                return;
            }
            var def = Keybinds.DefOf(bindListening);
            var next = Keybinds.Copy(kb);
            if (key == def.key) next.Remove(bindListening);
            else next[bindListening] = key;
            bindNote = null;
            bindListening = null;
            Keybinds.Save(next);
            // the panel's hints name the keys: drawn again with the new one
            panelDirty = true;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The camera toolbar (CameraToolbar.tsx), a column of buttons left of the panel

        static readonly Dictionary<string, string> ROOF_LABEL = new Dictionary<string, string> { ["auto"] = "Roof: automatic", ["on"] = "Roof: open (cutaway)", ["off"] = "Roof: closed" };
        static readonly Dictionary<string, string> LABEL_LABEL = new Dictionary<string, string> { ["smart"] = "Labels: smart", ["all"] = "Labels: all", ["off"] = "Labels: off" };

        sealed class ToolButton
        {
            public VisualElement el;
            public Func<string> tip;
            public Func<bool> active, enabled;
            public bool shownActive, shownEnabled = true;
            public bool hover;
            /// <summary>The icon's name, the icon drawn now and its colour (drawn again when the state changes it).</summary>
            public string icon;
            public VisualElement glyph;
            public Color ink;
        }

        VisualElement camBar;
        readonly List<ToolButton> camButtons = new List<ToolButton>();
        float camBarRefreshAt;

        void BuildCameraBar(VisualElement root)
        {
            camBar = new VisualElement { name = "Camera controls" };
            camBar.style.position = Position.Absolute;
            camBar.style.right = 12;
            camBar.style.top = 104;
            camBar.style.alignItems = Align.Center;
            // CameraToolbar.module.css .bar: the panels' glass, a hairline (its shadow too), a 12 px radius, 4 px inside
            camBar.style.backgroundColor = Theme.PaperGlass;
            Ui.Round(camBar, 12);
            Ui.Pad(camBar, 4, 4);
            Theme.Border(camBar, Theme.Hairline);
            string Q() => Keyboard.current != null ? Keyboard.current.qKey.displayName : "Q";
            string E() => Keyboard.current != null ? Keyboard.current.eKey.displayName : "E";
            bool CanFollow() => selected != null && (selected.kind == EntityKind.truck || selected.kind == EntityKind.forklift);
            ToolBtn("plus", () => "Zoom in (+)", () => CamRig?.ZoomBy(1.35f));
            ToolBtn("minus", () => "Zoom out (−)", () => CamRig?.ZoomBy(1 / 1.35f));
            ToolSep();
            ToolBtn("rotate-ccw", () => $"Rotate left ({Q()})", () => CamRig?.RotateStep(-1));
            ToolBtn("rotate-cw", () => $"Rotate right ({E()})", () => CamRig?.RotateStep(1));
            ToolBtn("house", () => $"Reset view ({Keybinds.Cap("reset")})", () =>
            {
                CamStopFollowing();
                CamEndOps();
                CamRig?.ResetView();
            });
            ToolBtn("scan", () => $"Whole site ({Keybinds.Cap("overview")})", () =>
            {
                CamStopFollowing();
                CamEndOps();
                CamRig?.Overview();
            });
            ToolBtn("warehouse", () => camOps != null ? $"Back to your previous view ({Keybinds.Cap("operations")})" : $"Operations view: docks, racks and sorting with the roof lifted ({Keybinds.Cap("operations")})", () =>
            {
                CamStopFollowing();
                ToggleOperations();
            }, () => camOps != null);
            ToolSep();
            ToolBtn("layers", () => $"{(ROOF_LABEL.TryGetValue(GameSettings.Cutaway, out var l) ? l : ROOF_LABEL["auto"])} ({Keybinds.Cap("roof")})",
                () => GameSettings.Set("cutaway", ROOF_NEXT.TryGetValue(GameSettings.Cutaway, out var roof) ? roof : "auto"), () => GameSettings.Cutaway != "auto");
            ToolBtn("tag", () => $"{(LABEL_LABEL.TryGetValue(GameSettings.Labels, out var l) ? l : LABEL_LABEL["smart"])} ({Keybinds.Cap("labels")})",
                () => GameSettings.Set("labels", LABEL_NEXT.TryGetValue(GameSettings.Labels, out var labels) ? labels : "smart"), () => GameSettings.Labels != "smart");
            ToolBtn("flame", () => heatmap ? "Hide the traffic heat map" : "Traffic heat map: where forklifts and jobs wait (on the warehouse floor)", () =>
            {
                bool on = !heatmap;
                heatmap = on;
                panelDirty = true;
                if (!on) return;
                // it is drawn on the floor: open the roof with the Operations view unless it is open already
                if (camOps == null && GameSettings.Cutaway != "on")
                {
                    CamStopFollowing();
                    ToggleOperations();
                }
                // nothing to colour yet: say so, rather than leave an empty floor
                if (runner?.Net != null) HudPingTop(TrafficViews.HeatSummary(runner.Net.Active.state));
            }, () => heatmap);
            ToolBtn("locate-fixed", () => CanFollow() ? (camFollow != null ? $"Stop following ({Keybinds.Cap("focus")})" : $"Follow selected ({Keybinds.Cap("focus")} twice)") : "Select a truck or forklift to follow", () =>
            {
                var sel = selected;
                if (sel == null) return;
                if (camFollow != null) CamStopFollowing();
                else CamRequestFocus(sel, true);
            }, () => camFollow != null, CanFollow);
            root.Add(camBar);
        }

        void ToolBtn(string icon, Func<string> tip, Action run, Func<bool> active = null, Func<bool> enabled = null)
        {
            // primitives' .iconBtn at its md size: 32 px square, an 8 px radius, a 17 px icon
            var tb = new ToolButton { tip = tip, active = active, enabled = enabled, icon = icon };
            var b = new VisualElement();
            b.style.width = 32;
            b.style.height = 32;
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            b.style.marginTop = 1;
            b.style.marginBottom = 1;
            Ui.Round(b, 8);
            b.tooltip = tip();
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                tb.hover = true;
                ToolPaint(tb);
            });
            b.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                tb.hover = false;
                ToolPaint(tb);
            });
            b.RegisterCallback<ClickEvent>(ev =>
            {
                ev.StopPropagation();
                if (tb.enabled != null && !tb.enabled()) return;
                run();
                camBarRefreshAt = 0;
            });
            tb.el = b;
            camButtons.Add(tb);
            camBar.Add(b);
            ToolPaint(tb);
        }

        void ToolSep()
        {
            var s = new VisualElement { pickingMode = PickingMode.Ignore };
            s.style.width = 18;
            s.style.height = 1;
            s.style.marginTop = 3;
            s.style.marginBottom = 3;
            // CameraToolbar .sep
            s.style.backgroundColor = Theme.Ink150;
            camBar.Add(s);
        }

        /// <summary>
        /// primitives' .iconBtn: an Ink600 icon; a light ink face and a dark icon under the pointer; .iconActive: Blue100 and
        /// Blue700; off at 35 % with no hover (CameraToolbar's button:disabled).
        /// </summary>
        static void ToolPaint(ToolButton tb)
        {
            bool on = tb.shownEnabled;
            bool hover = on && tb.hover;
            tb.el.style.backgroundColor = tb.shownActive ? Theme.Blue100 : hover ? Theme.Ink100 : Color.clear;
            var ink = tb.shownActive ? Theme.Blue700 : hover ? Theme.Ink900 : Theme.Ink600;
            if (tb.glyph == null || tb.ink != ink)
            {
                tb.glyph?.RemoveFromHierarchy();
                tb.glyph = ToolIcon(tb.icon, 17, ink);
                tb.ink = ink;
                tb.el.Add(tb.glyph);
            }
            tb.el.style.opacity = on ? 1 : 0.35f;
        }

        /// <summary>Every frame: beside the panel (or its collapsed strip) under the tabs; a few times a second, the hints and states.</summary>
        void UpdateCameraBar()
        {
            if (camBar == null) return;
            var root = doc.rootVisualElement;
            float W = root.layout.width;
            bool Shown(VisualElement e) => e != null && e.style.display != DisplayStyle.None && e.worldBound.width > 0;
            float right = 12;
            if (W > 1)
            {
                if (Shown(panel)) right = W - panel.worldBound.xMin + 12;
                else if (Shown(panelStrip)) right = W - panelStrip.worldBound.xMin + 12;
                // a sheet across most of the screen: the bar stays at the edge, over it
                if (right > W * 0.6f) right = 12;
            }
            float top = 104;
            foreach (var kv in tabButtons)
            {
                var tabBar = kv.Value.button.parent?.parent;
                if (Shown(tabBar)) top = tabBar.worldBound.yMax + 14;
                break;
            }
            if (Mathf.Abs(camBar.resolvedStyle.right - right) > 0.5f) camBar.style.right = right;
            if (Mathf.Abs(camBar.resolvedStyle.top - top) > 0.5f) camBar.style.top = top;
            if (Time.unscaledTime < camBarRefreshAt) return;
            camBarRefreshAt = Time.unscaledTime + 0.25f;
            foreach (var tb in camButtons)
            {
                string tip = tb.tip();
                if (tb.el.tooltip != tip) tb.el.tooltip = tip;
                bool act = tb.active != null && tb.active();
                bool en = tb.enabled == null || tb.enabled();
                if (act == tb.shownActive && en == tb.shownEnabled) continue;
                tb.shownActive = act;
                tb.shownEnabled = en;
                ToolPaint(tb);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Touch on the world (worldInput.ts onGestures, with the recogniser below)

        readonly TouchGestures touch = new TouchGestures();
        /// <summary>Touch ids down now, by the finger's last screen position (y down, as the recogniser counts).</summary>
        readonly Dictionary<int, Vector2> touchDown = new Dictionary<int, Vector2>();
        /// <summary>Touch ids that landed on the HUD: theirs until they lift, wherever they slide.</summary>
        readonly HashSet<int> touchHud = new HashSet<int>();
        /// <summary>
        /// Touches whose end has been dealt with, by id and the time they began: the touchscreen keeps an ended touch's
        /// phase in its slot until the slot is used again, so the same end must not be read twice.
        /// </summary>
        readonly Dictionary<int, double> touchEnded = new Dictionary<int, double>();
        readonly List<int> touchGone = new List<int>();
        readonly HashSet<int> touchLive = new HashSet<int>();
        /// <summary>The ends already in the slots when touch was first read (or behind the title screen) are not new.</summary>
        bool touchPrimed;
        /// <summary>The system turned this touch into a mouse press too (Windows does for the first finger): one-finger work is the mouse's.</summary>
        bool touchMouse;
        bool touchSnapPending;

        /// <summary>The plan bounds the rig keeps its look-at point in (CameraRig's BX0..BZ1, Unity's z flipped).</summary>
        const float TOUCH_BX0 = -110, TOUCH_BX1 = 90, TOUCH_UZ0 = -100, TOUCH_UZ1 = 90;

        static bool TouchOver(UnityEngine.InputSystem.TouchPhase ph) => ph == UnityEngine.InputSystem.TouchPhase.Ended || ph == UnityEngine.InputSystem.TouchPhase.Canceled;

        /// <summary>Every frame: feed the touchscreen's fingers to the recogniser and act on what it finds.</summary>
        void UpdateTouch(CameraRig rig, bool title)
        {
            var ts = Touchscreen.current;
            if (ts == null || rig == null || title)
            {
                if (touchDown.Count > 0) TouchAct(touch.Reset(), rig);
                touchDown.Clear();
                touchHud.Clear();
                touchPrimed = false;
                return;
            }
            if (!touchPrimed)
            {
                // what the slots hold already happened: only what changes from now on is a gesture
                touchPrimed = true;
                foreach (var tc in ts.touches)
                {
                    int id = tc.touchId.ReadValue();
                    var ph = tc.phase.ReadValue();
                    if (id == 0) continue;
                    if (TouchOver(ph)) touchEnded[id] = tc.startTime.ReadValue();
                    else if (ph != UnityEngine.InputSystem.TouchPhase.None) touchHud.Add(id);
                }
            }
            // the snap of a twist waits a frame, so the rig has taken up the turn first
            if (touchSnapPending)
            {
                touchSnapPending = false;
                float snapped = Mathf.Round((rig.DesiredYaw + 45) / 90) * 90 - 45;
                rig.GoTo(rig.Desired, rig.DesiredZoom, snapped);
            }
            double now = Time.unscaledTimeAsDouble * 1000;
            float H = Screen.height;
            var mouse = Mouse.current;
            if (touchDown.Count > 0 && mouse != null && mouse.leftButton.isPressed) touchMouse = true;
            touchGone.Clear();
            touchGone.AddRange(touchDown.Keys);
            touchLive.Clear();
            foreach (var tc in ts.touches)
            {
                int id = tc.touchId.ReadValue();
                var phase = tc.phase.ReadValue();
                if (id == 0 || phase == UnityEngine.InputSystem.TouchPhase.None) continue;
                double began = tc.startTime.ReadValue();
                bool over = TouchOver(phase);
                // an end already dealt with (the same touch: the same id and start)
                if (over && touchEnded.TryGetValue(id, out var endedStart) && endedStart == began) continue;
                touchGone.Remove(id);
                var p = tc.position.ReadValue();
                var at = new Vector2(p.x, H - p.y);
                bool known = touchDown.ContainsKey(id);
                if (over) touchEnded[id] = began;
                else touchLive.Add(id);
                // a finger that landed on the HUD is the HUD's until it lifts
                if (touchHud.Contains(id))
                {
                    if (over) touchHud.Remove(id);
                    continue;
                }
                if (!over)
                {
                    if (!known)
                    {
                        if (OverHud(p))
                        {
                            touchHud.Add(id);
                            continue;
                        }
                        if (touchDown.Count == 0) touchMouse = mouse != null && mouse.leftButton.isPressed;
                        touchDown[id] = at;
                        TouchAct(touch.Down(id, at.x, at.y, now), rig);
                    }
                    else if (touchDown[id] != at)
                    {
                        touchDown[id] = at;
                        TouchAct(touch.Move(id, at.x, at.y, now), rig);
                    }
                }
                else if (phase == UnityEngine.InputSystem.TouchPhase.Ended)
                {
                    if (!known)
                    {
                        // down and up between two frames: a quick tap
                        if (OverHud(p)) continue;
                        if (touchDown.Count == 0) touchMouse = mouse != null && mouse.leftButton.isPressed;
                        TouchAct(touch.Down(id, at.x, at.y, now), rig);
                    }
                    touchDown.Remove(id);
                    TouchAct(touch.Up(id, at.x, at.y, now), rig);
                }
                else if (known)
                {
                    touchDown.Remove(id);
                    TouchAct(touch.Cancel(id), rig);
                }
            }
            // a finger whose end was never seen (the device went, its slot taken by another touch)
            foreach (var id in touchGone)
            {
                touchDown.Remove(id);
                TouchAct(touch.Cancel(id), rig);
            }
            if (touchHud.Count > 0) touchHud.RemoveWhere(id => !touchLive.Contains(id));
            TouchAct(touch.Tick(now), rig);
        }

        /// <summary>A recogniser point (y down) as a screen position (y up, as the mouse and the rig count).</summary>
        static Vector2 TouchScreen(double x, double y) => new Vector2((float)x, Screen.height - (float)y);

        void TouchAct(List<TouchGestures.Gesture> events, CameraRig rig)
        {
            if (events == null || events.Count == 0 || rig == null) return;
            // a press the system also made a mouse press of: the mouse path selects, opens the menu and pans with it
            bool mouseHas = touchMouse || (Mouse.current != null && Mouse.current.leftButton.isPressed);
            foreach (var g in events)
            {
                switch (g.type)
                {
                    case TouchGestures.Kind.tap:
                    {
                        if (mouseHas) break;
                        CloseWorldMenu();
                        var hit = PickWorldAt(TouchScreen(g.x, g.y))?.entity;
                        if (hit != null) Sound(SoundId.click);
                        Select(hit, false);
                        break;
                    }
                    case TouchGestures.Kind.doubleTap:
                    {
                        if (mouseHas) break;
                        var hit = PickWorldAt(TouchScreen(g.x, g.y))?.entity;
                        if (hit != null)
                        {
                            Select(hit, false);
                            CamFocusEntity(hit, false, 1.9f);
                        }
                        break;
                    }
                    case TouchGestures.Kind.longPress:
                        if (mouseHas) break;
                        OpenWorldMenu(TouchScreen(g.x, g.y));
                        break;
                    case TouchGestures.Kind.panStart:
                        CamStopFollowing();
                        break;
                    case TouchGestures.Kind.pan:
                        // the mouse made of the first finger pans the view itself
                        if (mouseHas) break;
                        TouchPan(rig, TouchScreen(g.px, g.py), TouchScreen(g.x, g.y));
                        break;
                    case TouchGestures.Kind.pinch:
                        TouchPinch(rig, (float)g.scale, TouchScreen(g.x, g.y));
                        break;
                    case TouchGestures.Kind.rotate:
                        TouchTwist(rig, (float)g.dAngle, TouchScreen(g.x, g.y));
                        break;
                    case TouchGestures.Kind.gestureEnd:
                        if (g.rotated) touchSnapPending = true;
                        break;
                }
            }
        }

        /// <summary>Shift the look-at point by a ground offset, kept inside the site's bounds, and place the camera there now.</summary>
        static void TouchShift(CameraRig rig, float dx, float dz)
        {
            var t = rig.target;
            t.x = Mathf.Clamp(t.x + dx, TOUCH_BX0, TOUCH_BX1);
            t.z = Mathf.Clamp(t.z + dz, TOUCH_UZ0, TOUCH_UZ1);
            rig.target = t;
            rig.Apply();
        }

        /// <summary>Direct-manipulation pan: the ground under the finger's last point goes under its new one.</summary>
        static void TouchPan(CameraRig rig, Vector2 from, Vector2 to)
        {
            if (!rig.ScreenToGround(from, out var a) || !rig.ScreenToGround(to, out var b)) return;
            TouchShift(rig, a.x - b.x, a.z - b.z);
        }

        /// <summary>Zoom by a factor at once (> 1 in), keeping the ground under the fingers' midpoint where it is.</summary>
        static void TouchPinch(CameraRig rig, float scale, Vector2 at)
        {
            bool had = rig.ScreenToGround(at, out var before);
            float z = Mathf.Clamp(rig.Zoom * scale, CameraRig.ZOOM_MIN, CameraRig.ZOOM_MAX);
            rig.distance = rig.DistanceFor(z);
            rig.Apply();
            if (had && rig.ScreenToGround(at, out var after)) TouchShift(rig, before.x - after.x, before.z - after.z);
        }

        /// <summary>Turn the view with the fingers (radians on the screen, clockwise positive), about the ground under their midpoint.</summary>
        static void TouchTwist(CameraRig rig, float dAngle, Vector2 at)
        {
            bool had = rig.ScreenToGround(at, out var before);
            // the world turns with the fingers, so the camera turns the other way
            rig.yaw -= dAngle * Mathf.Rad2Deg;
            rig.Apply();
            if (had && rig.ScreenToGround(at, out var after)) TouchShift(rig, before.x - after.x, before.z - after.z);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Icons for the toolbar, the search box and the debug panel (lucide's, on a 24-unit grid); others from Icon()

        static readonly HashSet<string> TOOL_GLYPHS = new HashSet<string> { "search", "building-2", "hard-hat", "route", "rotate-ccw", "rotate-cw", "house", "scan", "layers", "tag", "locate-fixed", "bug", "x" };

        static VisualElement ToolIcon(string name, float size, Color color)
        {
            if (!TOOL_GLYPHS.Contains(name)) return Icon(name, size, color);
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.width = size;
            e.style.height = size;
            e.style.flexShrink = 0;
            e.generateVisualContent += mgc =>
            {
                float k = e.contentRect.width / 24f;
                if (!(k > 0)) return;
                var p = mgc.painter2D;
                p.strokeColor = color;
                p.lineWidth = 2 * k;
                p.lineCap = LineCap.Round;
                p.lineJoin = LineJoin.Round;
                p.BeginPath();
                ToolGlyph(name, p, k);
                p.Stroke();
            };
            return e;
        }

        static void ToolGlyph(string name, Painter2D p, float k)
        {
            Vector2 P(float x, float y) => new Vector2(x * k, y * k);
            void L(params float[] xy)
            {
                p.MoveTo(P(xy[0], xy[1]));
                for (int i = 2; i + 1 < xy.Length; i += 2) p.LineTo(P(xy[i], xy[i + 1]));
            }
            void Closed(params float[] xy)
            {
                L(xy);
                p.ClosePath();
            }
            void Circle(float cx, float cy, float r)
            {
                p.MoveTo(P(cx + r, cy));
                p.Arc(P(cx, cy), r * k, Angle.Degrees(0), Angle.Degrees(360));
            }
            // an arc from one angle to another (degrees, 0 along +x, 90 down the screen)
            void ArcFrom(float cx, float cy, float r, float a0, float a1, bool clockwise)
            {
                float rad = a0 * Mathf.Deg2Rad;
                p.MoveTo(P(cx + Mathf.Cos(rad) * r, cy + Mathf.Sin(rad) * r));
                p.Arc(P(cx, cy), r * k, Angle.Degrees(a0), Angle.Degrees(a1), clockwise ? ArcDirection.Clockwise : ArcDirection.CounterClockwise);
            }
            switch (name)
            {
                case "search":
                    Circle(11, 11, 8);
                    L(21, 21, 16.7f, 16.7f);
                    break;
                case "building-2":
                    L(6, 22, 6, 4, 8, 2, 16, 2, 18, 4, 18, 22, 6, 22);
                    L(6, 12, 4, 12, 2, 14, 2, 20, 4, 22, 6, 22);
                    L(18, 9, 20, 9, 22, 11, 22, 20, 20, 22, 18, 22);
                    L(10, 6, 14, 6);
                    L(10, 10, 14, 10);
                    L(10, 14, 14, 14);
                    L(10, 18, 14, 18);
                    break;
                case "hard-hat":
                    Closed(3, 15, 21, 15, 22, 16, 22, 18, 21, 19, 3, 19, 2, 18, 2, 16);
                    L(10, 10, 10, 5, 11, 4, 13, 4, 14, 5, 14, 10);
                    L(4, 15, 4, 12);
                    p.Arc(P(10, 12), 6 * k, Angle.Degrees(180), Angle.Degrees(270));
                    ArcFrom(14, 12, 6, 270, 360, true);
                    p.LineTo(P(20, 15));
                    break;
                case "route":
                    Circle(6, 19, 3);
                    Circle(18, 5, 3);
                    L(9, 19, 17.5f, 19);
                    p.Arc(P(17.5f, 15.5f), 3.5f * k, Angle.Degrees(90), Angle.Degrees(-90), ArcDirection.CounterClockwise);
                    p.LineTo(P(6.5f, 12));
                    p.Arc(P(6.5f, 8.5f), 3.5f * k, Angle.Degrees(90), Angle.Degrees(270));
                    p.LineTo(P(15, 5));
                    break;
                case "rotate-ccw":
                    ArcFrom(12, 12, 9, 180, -137, false);
                    p.LineTo(P(3, 8));
                    L(3, 3, 3, 8, 8, 8);
                    break;
                case "rotate-cw":
                    ArcFrom(12, 12, 9, 0, 317, true);
                    p.LineTo(P(21, 8));
                    L(21, 3, 21, 8, 16, 8);
                    break;
                case "house":
                    L(15, 21, 15, 13, 14, 12, 10, 12, 9, 13, 9, 21);
                    Closed(3, 10, 4, 8.5f, 11, 2.5f, 13, 2.5f, 20, 8.5f, 21, 10, 21, 19, 19, 21, 5, 21, 3, 19);
                    break;
                case "scan":
                    L(3, 7, 3, 5, 5, 3, 7, 3);
                    L(17, 3, 19, 3, 21, 5, 21, 7);
                    L(21, 17, 21, 19, 19, 21, 17, 21);
                    L(7, 21, 5, 21, 3, 19, 3, 17);
                    break;
                case "layers":
                    Closed(12, 2, 22, 7, 12, 12, 2, 7);
                    L(2, 12, 12, 17, 22, 12);
                    L(2, 17, 12, 22, 22, 17);
                    break;
                case "tag":
                    Closed(2, 2, 11.2f, 2, 21.3f, 12.1f, 12.4f, 21, 2, 10.8f);
                    Circle(7.5f, 7.5f, 0.6f);
                    break;
                case "locate-fixed":
                    L(2, 12, 5, 12);
                    L(19, 12, 22, 12);
                    L(12, 2, 12, 5);
                    L(12, 19, 12, 22);
                    Circle(12, 12, 7);
                    Circle(12, 12, 3);
                    break;
                case "bug":
                    Closed(8, 9, 16, 9, 17, 11, 17, 15, 15, 19, 12, 20, 9, 19, 7, 15, 7, 11);
                    L(12, 20, 12, 11);
                    ArcFrom(12, 8, 3, 180, 360, true);
                    L(8, 2, 9.9f, 3.9f);
                    L(14.1f, 3.9f, 16, 2);
                    L(7, 13, 2, 13);
                    L(22, 13, 17, 13);
                    L(3, 21, 3.5f, 18.8f, 6.8f, 17);
                    L(21, 21, 20.5f, 18.8f, 17.2f, 17);
                    L(3, 5, 3.5f, 7.2f, 6.5f, 9);
                    L(21, 5, 20.5f, 7.2f, 17.5f, 9);
                    break;
                case "x":
                    L(18, 6, 6, 18);
                    L(6, 6, 18, 18);
                    break;
            }
        }
    }

    /// <summary>
    /// Touch gesture recognition (the original `render/touchGestures.ts`), free of the engine. Fed touch pointers
    /// (down, move, up, cancel, each with an id, a screen position with y down and a time in ms), and ticked once a
    /// frame so a long press can fire while the finger is still; every call returns the gestures it found:
    ///
    /// one finger: a tap (10 px of movement at most, lifted before the long press fired however long it was held), a
    /// double tap (a second tap within 300 ms and 30 px of the first), a long press after 500 ms without moving (with
    /// its progress while it fills and a cancel if it is abandoned; the finger is then ignored until it lifts), or a pan
    /// once it moves past the slop; two fingers: one gesture that pans by the midpoint, pinches by the distance ratio
    /// around it and twists by the angle change, the twist starting only once the fingers have turned past a small
    /// threshold, so an ordinary pinch never turns the view. A second finger cancels a pending tap or long press;
    /// fingers beyond the first two are ignored.
    /// </summary>
    public sealed class TouchGestures
    {
        public sealed class Config
        {
            /// <summary>Movement (px) that turns a press into a drag.</summary>
            public double slop = 10;
            /// <summary>Gap (ms) and distance (px) between two taps for a double tap.</summary>
            public double doubleTapTime = 300, doubleTapDist = 30;
            /// <summary>Hold time (ms) for a long press.</summary>
            public double longPressTime = 500;
            /// <summary>Delay (ms) before long-press progress is reported (so taps do not flash a ring).</summary>
            public double longPressShowAfter = 120;
            /// <summary>Twist (radians) before rotation starts.</summary>
            public double twistThreshold = 0.14;
        }

        public enum Kind { tap, doubleTap, longPressProgress, longPressCancel, longPress, panStart, pan, panEnd, pinch, rotate, gestureEnd }

        /// <summary>A gesture: where (x, y), from where for a pan (px, py) and its dt (s), a pinch's scale, a twist's angle (radians), whether a two-finger gesture turned the view.</summary>
        public sealed class Gesture
        {
            public Kind type;
            public double x, y, px, py, dt, progress, scale, dAngle;
            public bool rotated;
        }

        sealed class Finger
        {
            public int id;
            public double x, y;
        }

        sealed class Press
        {
            public int id;
            public double x0, y0, t0, seenAt;
            public bool dragging, fired, showing, spoiled;
        }

        sealed class Pair
        {
            public double dist, angle, mx, my, twist;
            public bool rotating, rotated;
        }

        /// <summary>Floor for the time between two pan steps (s): two fingers' events can arrive a fraction of a millisecond apart.</summary>
        const double MIN_PAN_DT = 1.0 / 120;

        static double WrapAngle(double a)
        {
            while (a > Math.PI) a -= Math.PI * 2;
            while (a < -Math.PI) a += Math.PI * 2;
            return a;
        }

        readonly Config cfg;
        readonly List<Finger> fingers = new List<Finger>();
        Press press;
        Pair pair;
        /// <summary>A pan session is open (panStart sent, panEnd not yet).</summary>
        bool panning;
        double lastPanAt;
        (double x, double y, double t)? lastTap;

        public TouchGestures(Config cfg = null) => this.cfg = cfg ?? new Config();

        /// <summary>Touch pointers down now.</summary>
        public int Active => fingers.Count;

        Finger FingerOf(int id) => fingers.Find(f => f.id == id);

        static Gesture G(Kind k, double x = 0, double y = 0) => new Gesture { type = k, x = x, y = y };

        /// <summary>`t` is when the event happened, `seenAt` when it is handled (defaults to `t`): the long press counts from the later.</summary>
        public List<Gesture> Down(int id, double x, double y, double t, double? seenAt = null)
        {
            var o = new List<Gesture>();
            if (FingerOf(id) != null) return o;
            if (fingers.Count >= 2) return o; // a third finger is ignored
            fingers.Add(new Finger { id = id, x = x, y = y });
            if (fingers.Count == 1)
            {
                press = new Press { id = id, x0 = x, y0 = y, t0 = t, seenAt = Math.Max(t, seenAt ?? t) };
                return o;
            }
            // second finger: no tap or long press any more; start the two-finger gesture
            if (press != null)
            {
                if (press.showing) o.Add(G(Kind.longPressCancel));
                press.showing = false;
                press.spoiled = true;
            }
            StartPair();
            if (!panning)
            {
                var (mx, my) = Midpoint();
                o.Add(G(Kind.panStart, mx, my));
                panning = true;
            }
            lastPanAt = t;
            return o;
        }

        public List<Gesture> Move(int id, double x, double y, double t)
        {
            var o = new List<Gesture>();
            var f = FingerOf(id);
            if (f == null) return o;
            if (fingers.Count == 2 && pair != null)
            {
                f.x = x;
                f.y = y;
                PairMove(t, o);
                return o;
            }
            var p = press;
            // the long press has opened the menu: the same finger sliding towards it must not pan the world under it
            if (p != null && p.fired && !panning)
            {
                f.x = x;
                f.y = y;
                return o;
            }
            if (p != null && !p.dragging && !p.spoiled)
            {
                if (JsMath.Hypot(x - p.x0, y - p.y0) <= cfg.slop)
                {
                    f.x = x;
                    f.y = y;
                    return o;
                }
                // past the slop: this press becomes a pan (from where the finger went down)
                p.dragging = true;
                if (p.showing) o.Add(G(Kind.longPressCancel));
                p.showing = false;
                if (!panning)
                {
                    o.Add(G(Kind.panStart, p.x0, p.y0));
                    panning = true;
                    lastPanAt = p.t0;
                    f.x = p.x0;
                    f.y = p.y0;
                }
            }
            if (panning)
            {
                o.Add(new Gesture { type = Kind.pan, px = f.x, py = f.y, x = x, y = y, dt = Math.Max(MIN_PAN_DT, (t - lastPanAt) / 1000) });
                lastPanAt = t;
            }
            f.x = x;
            f.y = y;
            return o;
        }

        public List<Gesture> Up(int id, double x, double y, double t)
        {
            var o = new List<Gesture>();
            int idx = fingers.FindIndex(k => k.id == id);
            if (idx < 0) return o;
            if (fingers.Count == 2)
            {
                // two → one finger: finish the twist and pinch; the other finger keeps panning
                fingers[idx].x = x;
                fingers[idx].y = y;
                if (pair != null) o.Add(new Gesture { type = Kind.gestureEnd, rotated = pair.rotated });
                pair = null;
                fingers.RemoveAt(idx);
                lastPanAt = t;
                return o;
            }
            fingers.RemoveAt(idx);
            var p = press;
            press = null;
            if (panning)
            {
                o.Add(G(Kind.panEnd));
                panning = false;
                return o;
            }
            if (p == null || p.spoiled || p.dragging) return o;
            // a press the long press has not claimed is a tap, however long it was held
            if (p.fired) return o;
            if (p.showing) o.Add(G(Kind.longPressCancel));
            var lt = lastTap;
            if (lt != null && t - lt.Value.t <= cfg.doubleTapTime && JsMath.Hypot(p.x0 - lt.Value.x, p.y0 - lt.Value.y) <= cfg.doubleTapDist)
            {
                lastTap = null;
                o.Add(G(Kind.doubleTap, p.x0, p.y0));
            }
            else
            {
                lastTap = (p.x0, p.y0, t);
                o.Add(G(Kind.tap, p.x0, p.y0));
            }
            return o;
        }

        /// <summary>The system took the pointer away: end whatever was going on.</summary>
        public List<Gesture> Cancel(int id)
        {
            if (FingerOf(id) == null) return new List<Gesture>();
            return Reset();
        }

        /// <summary>Drop all fingers and close any open gesture.</summary>
        public List<Gesture> Reset()
        {
            var o = new List<Gesture>();
            if (press != null && press.showing) o.Add(G(Kind.longPressCancel));
            if (pair != null) o.Add(new Gesture { type = Kind.gestureEnd, rotated = pair.rotated });
            if (panning) o.Add(G(Kind.panEnd));
            fingers.Clear();
            press = null;
            pair = null;
            panning = false;
            return o;
        }

        /// <summary>Every frame: reports the long press's progress and fires it.</summary>
        public List<Gesture> Tick(double t)
        {
            var p = press;
            if (p == null || p.dragging || p.spoiled || p.fired || fingers.Count != 1) return null;
            double held = t - p.seenAt;
            if (held >= cfg.longPressTime)
            {
                p.fired = true;
                p.showing = false;
                return new List<Gesture> { G(Kind.longPress, p.x0, p.y0) };
            }
            if (held < cfg.longPressShowAfter) return null;
            p.showing = true;
            return new List<Gesture> { new Gesture { type = Kind.longPressProgress, x = p.x0, y = p.y0, progress = held / cfg.longPressTime } };
        }

        (double x, double y) Midpoint() => ((fingers[0].x + fingers[1].x) / 2, (fingers[0].y + fingers[1].y) / 2);

        void StartPair()
        {
            Finger a = fingers[0], b = fingers[1];
            pair = new Pair
            {
                dist = Math.Max(1, JsMath.Hypot(b.x - a.x, b.y - a.y)),
                angle = JsMath.Atan2(b.y - a.y, b.x - a.x),
                mx = (a.x + b.x) / 2,
                my = (a.y + b.y) / 2,
            };
        }

        void PairMove(double t, List<Gesture> o)
        {
            var pr = pair;
            Finger a = fingers[0], b = fingers[1];
            double mx = (a.x + b.x) / 2, my = (a.y + b.y) / 2;
            double dist = Math.Max(1, JsMath.Hypot(b.x - a.x, b.y - a.y));
            double angle = JsMath.Atan2(b.y - a.y, b.x - a.x);
            if (mx != pr.mx || my != pr.my)
            {
                o.Add(new Gesture { type = Kind.pan, px = pr.mx, py = pr.my, x = mx, y = my, dt = Math.Max(MIN_PAN_DT, (t - lastPanAt) / 1000) });
                lastPanAt = t;
            }
            double scale = dist / pr.dist;
            if (Math.Abs(scale - 1) > 1e-4) o.Add(new Gesture { type = Kind.pinch, scale = scale, x = mx, y = my });
            double d = WrapAngle(angle - pr.angle);
            if (pr.rotating)
            {
                if (d != 0) o.Add(new Gesture { type = Kind.rotate, dAngle = d, x = mx, y = my });
            }
            else
            {
                pr.twist += d;
                if (Math.Abs(pr.twist) > cfg.twistThreshold)
                {
                    // unlock: apply only the twist beyond the threshold, so the view does not jump
                    pr.rotating = true;
                    pr.rotated = true;
                    o.Add(new Gesture { type = Kind.rotate, dAngle = pr.twist - Math.Sign(pr.twist) * cfg.twistThreshold, x = mx, y = my });
                }
            }
            pr.mx = mx;
            pr.my = my;
            pr.dist = dist;
            pr.angle = angle;
        }
    }
}
