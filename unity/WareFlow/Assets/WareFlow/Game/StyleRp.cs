using System;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The look of the tab strip, the operations panel and its detail pages, after the original HUD's
    /// ui/NavTabs.module.css, hud/RightPanel.module.css and hud/panels/Panel.module.css (with ui/primitives.module.css):
    /// the strip's tabs and counts, the panel's bar and its ghost buttons, the thin scroll bar, the small order buttons in
    /// their variants, links, notes, key/value rows and the icon tiles of the panel heads. The tokens are Theme's.
    /// </summary>
    internal static class StyleRp
    {
        static Color Rgba(int r, int g, int b, float a) => new Color(r / 255f, g / 255f, b / 255f, a);

        /// <summary>NavTabs .nav: the strip under the top bar, near-white.</summary>
        public static readonly Color StripBg = Rgba(247, 249, 253, 0.97f);
        /// <summary>NavTabs .tab:hover: the interface blue at 5 %.</summary>
        public static readonly Color TabHover = Rgba(37, 84, 232, 0.05f);
        /// <summary>primitives .btn-danger's edge.</summary>
        public static readonly Color DangerEdge = Palette.Hex("#f3c4bf");
        /// <summary>A colour that draws nothing.</summary>
        public static readonly Color None = new Color(0, 0, 0, 0);

        /// <summary>tokens.css --tabbar-h.</summary>
        public const float StripHeight = 42;
        /// <summary>tokens.css --gutter: the panel's distance from the screen's edges.</summary>
        public const float Gutter = 16;
        /// <summary>RightColumn .column: the panel's distance below the tab strip.</summary>
        public const float BelowStrip = 14;

        // ---------------------------------------------------------------------------------------------------------------
        // Boxes

        public static void Margins(VisualElement e, float top, float right, float bottom, float left)
        {
            e.style.marginTop = top;
            e.style.marginRight = right;
            e.style.marginBottom = bottom;
            e.style.marginLeft = left;
        }

        public static void Padding(VisualElement e, float top, float right, float bottom, float left)
        {
            e.style.paddingTop = top;
            e.style.paddingRight = right;
            e.style.paddingBottom = bottom;
            e.style.paddingLeft = left;
        }

        /// <summary>Rounded top corners only (the tab's underline).</summary>
        public static void RoundTop(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r;
            e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = 0;
            e.style.borderBottomRightRadius = 0;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Buttons

        /// <summary>A button with Unity's own look taken off: no face, no line, no margins, its text in a Barlow weight.</summary>
        static Button Bare(Button b, int size, int weight)
        {
            b.style.fontSize = size;
            Theme.Weight(b, weight);
            b.style.backgroundColor = None;
            Theme.Border(b, None, 0);
            Margins(b, 0, 0, 0, 0);
            b.style.flexShrink = 0;
            return b;
        }

        /// <summary>
        /// primitives .iconBtn / .btn-ghost: no face, Ink600; under the pointer an Ink100 face and Ink900. With `active`
        /// (.iconActive) it holds a Blue100 face and Blue700 while that is true.
        /// </summary>
        public static Button Ghost(string text, Action onClick, string tooltip, int size = Theme.FsMeta, Func<bool> active = null)
        {
            var b = Bare(new Button(() => onClick?.Invoke()) { text = text }, size, 600);
            Ui.Round(b, 8);
            b.style.height = 26;
            Padding(b, 0, 8, 0, 8);
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            bool hover = false;
            void Paint()
            {
                bool on = active != null && active();
                b.style.backgroundColor = on ? Theme.Blue100 : hover ? Theme.Ink100 : None;
                b.style.color = on ? Theme.Blue700 : hover ? Theme.Ink900 : Theme.Ink600;
            }
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                hover = b.enabledSelf;
                Paint();
            });
            b.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                hover = false;
                Paint();
            });
            b.userData = (Action)Paint;
            Paint();
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        /// <summary>A ghost button's colours again (its `active` may have changed).</summary>
        public static void Repaint(Button b)
        {
            if (b?.userData is Action paint) paint();
        }

        /// <summary>A ghost button sized as an icon button (sm 26, md 32), its one character larger.</summary>
        public static Button IconGhost(string glyph, Action onClick, string tooltip, float box = 26, Func<bool> active = null)
        {
            var b = Ghost(glyph, onClick, tooltip, Theme.FsH2, active);
            b.style.width = box;
            b.style.height = box;
            Padding(b, 0, 0, 0, 0);
            return b;
        }

        /// <summary>RightPanel .back: the way back to the page, blue text with a pale blue face under the pointer.</summary>
        public static Button Back(string text, Action onClick)
        {
            var b = Bare(new Button(() => onClick?.Invoke()) { text = text }, Theme.FsMeta, 600);
            Ui.Round(b, Theme.RadiusSm);
            b.style.height = 28;
            Padding(b, 0, 8, 0, 4);
            b.style.color = Theme.Blue600;
            b.style.unityTextAlign = TextAnchor.MiddleLeft;
            b.RegisterCallback<PointerEnterEvent>(_ => b.style.backgroundColor = Theme.Blue50);
            b.RegisterCallback<PointerLeaveEvent>(_ => b.style.backgroundColor = None);
            return b;
        }

        public enum Variant { primary, secondary, danger }

        /// <summary>
        /// primitives .btn .btn-sm in a variant (the panels' order buttons): 26 high, 6 round, 13 px semibold; primary
        /// blue with white text, secondary white with an Ink200 line, danger white with a pale red line and red text. Off
        /// at half strength. The pointer brings each variant's hover face. `armed`: a danger order waiting for its second
        /// press (Hud.YardOrderButtons), solid red 700 with white text, the same under the pointer.
        /// </summary>
        public static Button Act(string text, Action onClick, Variant v, bool enabled = true, string tooltip = null, bool armed = false)
        {
            var b = Bare(new Button(() => onClick?.Invoke()) { text = text }, Theme.FsMeta, 600);
            Ui.Round(b, 6);
            b.style.minHeight = 26;
            Padding(b, 4, 9, 4, 9);
            Color face, edge, ink;
            switch (v)
            {
                case Variant.primary:
                    face = Theme.Blue600;
                    edge = Theme.Blue600;
                    ink = Color.white;
                    break;
                case Variant.danger:
                    face = armed ? Theme.Red700 : Theme.Paper;
                    edge = armed ? Theme.Red700 : DangerEdge;
                    ink = armed ? Color.white : Theme.Red700;
                    break;
                default:
                    face = Theme.Paper;
                    edge = Theme.Ink200;
                    ink = Theme.Ink800;
                    break;
            }
            void Rest()
            {
                b.style.backgroundColor = face;
                Theme.Border(b, edge);
                b.style.color = ink;
            }
            Rest();
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (!b.enabledSelf) return;
                switch (v)
                {
                    case Variant.primary:
                        b.style.backgroundColor = Theme.Blue700;
                        Theme.Border(b, Theme.Blue700);
                        break;
                    case Variant.danger:
                        // (one waiting for its second press keeps its solid red)
                        if (!armed) b.style.backgroundColor = Theme.Red100;
                        break;
                    default:
                        b.style.backgroundColor = Theme.Blue50;
                        Theme.Border(b, Theme.Blue300);
                        b.style.color = Theme.Blue700;
                        break;
                }
            });
            b.RegisterCallback<PointerLeaveEvent>(_ => Rest());
            if (!enabled) b.style.opacity = 0.5f;
            b.SetEnabled(enabled);
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Text

        /// <summary>Panel .link: bold blue text that opens what it names, underlined under the pointer.</summary>
        public static Label Link(string text, int size, Action open, string tooltip = null)
        {
            var l = Ui.T(text, size, Theme.Blue600, false, false);
            Theme.Weight(l, 700);
            Underline(l);
            if (open != null) l.RegisterCallback<ClickEvent>(_ => open());
            if (!string.IsNullOrEmpty(tooltip)) l.tooltip = tooltip;
            return l;
        }

        /// <summary>Underline a label's text while the pointer is on it (Panel .link:hover).</summary>
        public static void Underline(Label l)
        {
            string plain = null;
            l.RegisterCallback<PointerEnterEvent>(_ =>
            {
                plain = l.text;
                l.text = $"<u>{plain}</u>";
            });
            l.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (plain != null) l.text = plain;
                plain = null;
            });
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Notes and tiles

        /// <summary>Panel .note's face: Blue50, or the warning and fault tints (.noteWarn, .noteBad).</summary>
        public static Color NoteBg(Tone t) => t == Tone.bad ? Theme.Red100 : t == Tone.warn ? Theme.Amber100 : Theme.Blue50;

        /// <summary>Panel .note's text: Blue800, Amber700 or Red700.</summary>
        public static Color NoteInk(Tone t) => t == Tone.bad ? Theme.Red700 : t == Tone.warn ? Theme.Amber700 : Theme.Blue800;

        /// <summary>A note's box (Panel .note): its tone's face, 10 round, 9 by 11 inside, 10 above.</summary>
        public static VisualElement NoteBox(Tone t)
        {
            var box = new VisualElement();
            box.style.backgroundColor = NoteBg(t);
            Ui.Round(box, Theme.RadiusMd);
            Padding(box, 9, 11, 9, 11);
            box.style.marginTop = 10;
            return box;
        }

        /// <summary>primitives .tile-*: an icon tile's face (the middle of the original's soft gradient).</summary>
        public static Color TileBg(Tone t)
        {
            switch (t)
            {
                case Tone.info: return Palette.Hex("#e6eeff");
                case Tone.good: return Palette.Hex("#dff4e9");
                case Tone.warn: return Palette.Hex("#ffefd2");
                case Tone.bad: return Palette.Hex("#fee6e3");
                case Tone.accent: return Palette.Hex("#eae6ff");
                default: return Theme.Ink100;
            }
        }

        /// <summary>primitives .tile-*: an icon tile's icon colour.</summary>
        public static Color TileInk(Tone t)
        {
            switch (t)
            {
                case Tone.info: return Theme.Blue600;
                case Tone.good: return Theme.Green600;
                case Tone.warn: return Theme.Amber600;
                case Tone.bad: return Theme.Red500;
                case Tone.accent: return Theme.Violet500;
                default: return Theme.Ink600;
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Key/value rows (primitives .kv in Panel .kvs)

        const string KvClass = "rp-kv";

        /// <summary>
        /// A key/value row: 6 above and below, a hairline between it and the row before, its label in Ink500 at 13 px.
        /// The first row of a run sits 8 below what comes before it (Panel .kvs).
        /// </summary>
        public static VisualElement KvRow(VisualElement parent, string label, bool center = false)
        {
            var r = new VisualElement();
            r.AddToClassList(KvClass);
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = center ? Align.Center : Align.FlexStart;
            Padding(r, 6, 0, 6, 0);
            var last = parent.childCount > 0 ? parent[parent.childCount - 1] : null;
            if (last != null && last.ClassListContains(KvClass))
            {
                r.style.borderTopWidth = 1;
                r.style.borderTopColor = Theme.Ink100;
            }
            else r.style.marginTop = 8;
            var l = Ui.T(label, Theme.FsMeta, Theme.Ink500, false, false);
            l.style.flexShrink = 0;
            l.style.marginRight = 12;
            r.Add(l);
            parent.Add(r);
            return r;
        }

        /// <summary>primitives .kvValue: Ink900 semibold, right-aligned; a tone's text colour when it has one.</summary>
        public static Label KvValue(string value, Tone? tone, bool wrap)
        {
            var v = Ui.T(value ?? "", Theme.FsMeta, tone != null ? Theme.ToneInk(tone.Value) : Theme.Ink900, false, wrap);
            Theme.Weight(v, 600);
            v.style.unityTextAlign = TextAnchor.UpperRight;
            if (!wrap)
            {
                v.style.overflow = Overflow.Hidden;
                v.style.textOverflow = TextOverflow.Ellipsis;
            }
            return v;
        }

        /// <summary>Panel .row in a list: at least 34 high, 4 above and below, a hairline between it and the row before.</summary>
        public static VisualElement ListRow(VisualElement parent, float gap = 9)
        {
            var r = Ui.Row(gap);
            r.style.minHeight = 34;
            Padding(r, 4, 0, 4, 0);
            var last = parent.childCount > 0 ? parent[parent.childCount - 1] : null;
            if (last != null && last.ClassListContains("rp-row"))
            {
                r.style.borderTopWidth = 1;
                r.style.borderTopColor = Theme.Ink100;
            }
            r.AddToClassList("rp-row");
            parent.Add(r);
            return r;
        }

        /// <summary>StaffPanel .trait: a violet tag, 11 px bold.</summary>
        public static Label Trait(string text)
        {
            var l = Ui.T(text, Theme.FsXs, Theme.Violet700, false, false);
            Theme.Weight(l, 700);
            l.style.backgroundColor = Theme.Violet100;
            Theme.Pill(l);
            Padding(l, 1, 6, 1, 6);
            l.style.flexShrink = 0;
            return l;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // The panel body's scroll bar

        /// <summary>
        /// RightPanel .body (scrollbar-width: thin; scrollbar-color: Ink200 transparent): a slim Ink200 thumb on no track,
        /// with no arrow buttons.
        /// </summary>
        public static void ThinScroller(ScrollView sv)
        {
            var sc = sv?.verticalScroller;
            if (sc == null) return;
            sc.style.width = 10;
            sc.style.minWidth = 10;
            sc.style.backgroundColor = None;
            Theme.Border(sc, None, 0);
            Margins(sc, 4, 2, 10, 0);
            if (sc.lowButton != null) sc.lowButton.style.display = DisplayStyle.None;
            if (sc.highButton != null) sc.highButton.style.display = DisplayStyle.None;
            var slider = sc.slider;
            if (slider == null) return;
            Margins(slider, 0, 0, 0, 0);
            Padding(slider, 0, 0, 0, 0);
            slider.style.flexGrow = 1;
            slider.style.backgroundColor = None;
            // the slider's parts by name, or by their class where a version names them otherwise
            VisualElement Part(string name, string cls) => slider.Q(name) ?? slider.Q(className: cls);
            var drag = Part("unity-drag-container", BaseSlider<float>.dragContainerUssClassName);
            if (drag != null)
            {
                Margins(drag, 0, 0, 0, 0);
                Padding(drag, 0, 0, 0, 0);
                drag.style.backgroundColor = None;
            }
            var tracker = Part("unity-tracker", BaseSlider<float>.trackerUssClassName);
            if (tracker != null)
            {
                tracker.style.backgroundColor = None;
                Theme.Border(tracker, None, 0);
            }
            var border = Part("unity-dragger-border", BaseSlider<float>.draggerBorderUssClassName);
            if (border != null) border.style.display = DisplayStyle.None;
            var dragger = Part("unity-dragger", BaseSlider<float>.draggerUssClassName);
            if (dragger != null)
            {
                dragger.style.backgroundColor = Theme.Ink200;
                Theme.Border(dragger, None, 0);
                Ui.Round(dragger, 4);
                dragger.style.left = 2;
                dragger.style.width = 6;
                Margins(dragger, 0, 0, 0, 0);
            }
        }
    }
}
