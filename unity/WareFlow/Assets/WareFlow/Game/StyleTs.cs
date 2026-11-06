using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace WareFlow.Game
{
    /// <summary>
    /// The title screen's and the Settings card's own pieces in the original's light look (TitleScreen.module.css,
    /// SettingsMenu.module.css, ui/primitives.module.css, DebugPanel.module.css): buttons in the primitives' variants, the
    /// on/off switch, the key cap, a settings field with its hint, the group headings, range sliders, thin scrollbars,
    /// lucide icons that can change colour, the brand's cube mark, the title screen's wash and a gradient face.
    /// </summary>
    internal static class StyleTs
    {
        /// <summary>A settings line (primitives' .field) and a group heading (SettingsMenu's .group h3), so the last line of a group drops its rule.</summary>
        const string FieldClass = "ts-field", HeadClass = "ts-group-head";

        /// <summary>A token at another strength.</summary>
        public static Color Alpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        static Color A(Color c, float a) => Alpha(c, a);

        /// <summary>The title card's white (TitleScreen .card: white at 97 %).</summary>
        public static readonly Color CardGlass = A(Theme.Paper, 0.97f);
        /// <summary>The dim behind Settings over the game (TopBar.module.css .dialogBackdrop: ink at 28 %).</summary>
        public static readonly Color DialogScrim = A(Theme.Ink900, 0.28f);

        /// <summary>primitives' .btn-danger border (it has no token of its own).</summary>
        static readonly Color DangerLine = Palette.Hex("#f3c4bf");
        /// <summary>The switch knob's edge, standing in for its shadow (0 1px 3px ink at 30 %).</summary>
        static readonly Color KnobLine = A(Theme.Ink900, 0.16f);
        /// <summary>The cube mark's top face (TopBar.tsx Logo; the sides are Blue600 and Blue700).</summary>
        static readonly Color LogoTop = Palette.Hex("#a9c0ff");

        // DebugPanel.module.css: the debug panel is the original's one dark surface, in its own colours
        public static readonly Color DebugBg = A(Theme.Ink900, 0.94f);
        public static readonly Color DebugLine = Palette.Hex("#2e3b5e");
        public static readonly Color DebugText = Palette.Hex("#dfe6f7");
        public static readonly Color DebugHead = Palette.Hex("#ffd27a");
        public static readonly Color DebugQuiet = Palette.Hex("#9fb0d6");
        public static readonly Color DebugRow = Palette.Hex("#b8c4e2");
        public static readonly Color DebugTerm = Palette.Hex("#8b9bc2");
        public static readonly Color DebugOk = Palette.Hex("#7be0a8");
        public static readonly Color DebugFail = Palette.Hex("#ff9c92");
        public static readonly Color DebugCloseHover = A(Theme.Paper, 0.1f);
        static readonly Color DebugBtnBg = Palette.Hex("#1f2c4d"), DebugBtnLine = Palette.Hex("#34426a"), DebugBtnInk = Palette.Hex("#e8edfa");
        static readonly Color DebugBtnHoverBg = Palette.Hex("#2a3a63"), DebugBtnHoverLine = Palette.Hex("#5a73b8");

        // ---------------------------------------------------------------------------------------------------------------
        // Buttons (primitives' .btn and its variants)

        public enum Kind
        {
            /// <summary>.btn-primary: blue, white text.</summary>
            Primary,
            /// <summary>.btn-secondary: white, a light line, dark ink; blue under the pointer.</summary>
            Secondary,
            /// <summary>.btn-ghost: no face, Ink600; a light ink face under the pointer.</summary>
            Ghost,
            /// <summary>.btn-danger: white, a pink line, red text; a red wash under the pointer.</summary>
            Danger,
            /// <summary>TitleScreen's .slotIcon: no face, quiet ink; blue under the pointer.</summary>
            Quiet,
            /// <summary>TitleScreen's .slotDelete: as Quiet, red under the pointer.</summary>
            QuietDanger,
            /// <summary>The debug panel's buttons (DebugPanel.module.css .grid button).</summary>
            Dark,
        }

        static void Colors(Kind k, bool hover, out Color bg, out Color line, out Color ink)
        {
            switch (k)
            {
                case Kind.Primary:
                    bg = hover ? Theme.Blue700 : Theme.Blue600;
                    line = bg;
                    ink = Theme.Paper;
                    return;
                case Kind.Ghost:
                    bg = hover ? Theme.Ink100 : Color.clear;
                    line = Color.clear;
                    ink = hover ? Theme.Ink900 : Theme.Ink600;
                    return;
                case Kind.Danger:
                    bg = hover ? Theme.Red100 : Theme.Paper;
                    line = DangerLine;
                    ink = Theme.Red700;
                    return;
                case Kind.Quiet:
                    bg = hover ? Theme.Blue50 : Color.clear;
                    line = Color.clear;
                    ink = hover ? Theme.Blue600 : Theme.Ink500;
                    return;
                case Kind.QuietDanger:
                    bg = hover ? Theme.Red100 : Color.clear;
                    line = Color.clear;
                    ink = hover ? Theme.Red700 : Theme.Ink500;
                    return;
                case Kind.Dark:
                    bg = hover ? DebugBtnHoverBg : DebugBtnBg;
                    line = hover ? DebugBtnHoverLine : DebugBtnLine;
                    ink = hover ? Theme.Paper : DebugBtnInk;
                    return;
                default:
                    bg = hover ? Theme.Blue50 : Theme.Paper;
                    line = hover ? Theme.Blue300 : Theme.Ink200;
                    ink = hover ? Theme.Blue700 : Theme.Ink800;
                    return;
            }
        }

        /// <summary>
        /// A button in one of the primitives' variants: small (.btn-sm: 26 px tall, 13 px text) or medium (.btn-md: 32 px,
        /// 14 px), with an optional lucide icon before its text, and half strength when off.
        /// </summary>
        public static Button Btn(string text, Action onClick, Kind kind = Kind.Secondary, string icon = null, string tooltip = null, bool enabled = true, bool small = true)
        {
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = icon == null ? text ?? "" : "" };
            int size = small ? Theme.FsMeta : Theme.FsBody;
            b.style.fontSize = size;
            Theme.Weight(b, 600);
            b.style.height = small ? 26 : 32;
            b.style.minHeight = small ? 26 : 32;
            b.style.paddingTop = 0;
            b.style.paddingBottom = 0;
            b.style.paddingLeft = small ? 9 : 12;
            b.style.paddingRight = small ? 9 : 12;
            b.style.marginLeft = 0;
            b.style.marginRight = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            b.style.flexDirection = FlexDirection.Row;
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            b.style.whiteSpace = WhiteSpace.NoWrap;
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            Ui.Round(b, small ? 6 : Theme.RadiusSm);
            Glyph g = null;
            Label label = null;
            if (icon != null)
            {
                g = new Glyph(icon, small ? 14 : 16, Theme.Ink600);
                b.Add(g);
                if (!string.IsNullOrEmpty(text))
                {
                    label = Plain(text, size);
                    Theme.Weight(label, 600);
                    label.style.marginLeft = 6;
                    b.Add(label);
                }
            }
            void Paint(bool hover)
            {
                Colors(kind, hover && b.enabledSelf, out var bg, out var line, out var ink);
                b.style.backgroundColor = bg;
                Theme.Border(b, line);
                b.style.color = ink;
                if (g != null) g.Color = ink;
                if (label != null) label.style.color = ink;
            }
            Paint(false);
            b.RegisterCallback<PointerEnterEvent>(_ => Paint(true));
            b.RegisterCallback<PointerLeaveEvent>(_ => Paint(false));
            b.SetEnabled(enabled);
            if (!enabled) b.style.opacity = 0.5f;
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        /// <summary>A label with none of the theme's padding, for inside a button or a row.</summary>
        static Label Plain(string text, int size)
        {
            var l = new Label(text ?? "") { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.marginLeft = 0;
            l.style.marginRight = 0;
            l.style.marginTop = 0;
            l.style.marginBottom = 0;
            l.style.paddingLeft = 0;
            l.style.paddingRight = 0;
            l.style.paddingTop = 0;
            l.style.paddingBottom = 0;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            return l;
        }

        /// <summary>A key cap (primitives' .kbd): white, a light line thicker at the bottom, 12 px semibold ink.</summary>
        public static Label Kbd(string text)
        {
            var k = Plain(text, Theme.FsCaption);
            Theme.Weight(k, 600);
            k.style.color = Theme.Ink600;
            k.style.minWidth = 20;
            k.style.height = 20;
            k.style.paddingLeft = 5;
            k.style.paddingRight = 5;
            k.style.backgroundColor = Theme.Paper;
            Theme.Border(k, Theme.Ink200);
            k.style.borderBottomWidth = 2;
            Ui.Round(k, Theme.RadiusXs);
            k.style.unityTextAlign = TextAnchor.MiddleCenter;
            k.style.flexShrink = 0;
            return k;
        }

        /// <summary>A box that answers the pointer: `paint` gets whether it is under it, `onClick` runs on a click.</summary>
        public static T Press<T>(T e, Action onClick, Action<bool> paint) where T : VisualElement
        {
            paint(false);
            e.RegisterCallback<PointerEnterEvent>(_ => paint(true));
            e.RegisterCallback<PointerLeaveEvent>(_ => paint(false));
            e.RegisterCallback<ClickEvent>(_ => onClick());
            return e;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // The Settings card (SettingsMenu.module.css, primitives' .field)

        /// <summary>
        /// A settings line: the label (14 px semibold ink) with its control at the right, the hint (12 px, Ink500) across
        /// the whole width under them, 9 px above and below and a rule under it.
        /// </summary>
        public static VisualElement Field(string label, string hint, VisualElement control)
        {
            var f = new VisualElement();
            f.AddToClassList(FieldClass);
            f.style.paddingTop = 9;
            f.style.paddingBottom = 9;
            f.style.borderBottomWidth = 1;
            f.style.borderBottomColor = Theme.Ink100;
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            var l = Ui.T(label, Theme.FsBody, Theme.Ink900);
            Theme.Weight(l, 600);
            Ui.Grow(l);
            row.Add(l);
            if (control != null)
            {
                control.style.flexShrink = 0;
                control.style.marginLeft = 12;
                row.Add(control);
            }
            f.Add(row);
            if (!string.IsNullOrEmpty(hint))
            {
                var h = Ui.T(hint, Theme.FsCaption, Theme.Ink500);
                h.style.marginTop = 3;
                f.Add(h);
            }
            return f;
        }

        /// <summary>A group's heading (SettingsMenu .group h3): 11 px bold capitals, spaced out, in Ink400.</summary>
        public static Label GroupHead(string name, float top = 18)
        {
            var t = Ui.T(name.ToUpperInvariant(), Theme.FsXs, Theme.Ink400, false, false);
            Theme.Weight(t, 700);
            t.style.letterSpacing = 1.1f;
            t.style.marginTop = top;
            t.AddToClassList(HeadClass);
            return t;
        }

        /// <summary>A line of explanation under a group heading (SettingsMenu .groupNote).</summary>
        public static Label Note(string text, float top = 6)
        {
            var n = Ui.T(text, Theme.FsCaption, Theme.Ink500);
            n.style.marginTop = top;
            n.style.marginBottom = 2;
            return n;
        }

        /// <summary>The last line of each group has no rule under it (primitives' .field:last-child).</summary>
        public static void EndGroups(VisualElement c)
        {
            int n = c.childCount;
            for (int i = 0; i < n; i++)
            {
                var e = c[i];
                if (!e.ClassListContains(FieldClass)) continue;
                if (i == n - 1 || c[i + 1].ClassListContains(HeadClass)) e.style.borderBottomWidth = 0;
            }
        }

        /// <summary>
        /// The on/off switch (primitives' .toggle): a 36 × 24 pill, Ink200 with an Ink400 outline when off, Blue600 when
        /// on, its white knob sliding across; half strength and still when off-limits.
        /// </summary>
        public static VisualElement Toggle(bool value, Action<bool> onChange, bool enabled = true, string label = null) => new Switch(value, onChange, enabled, label);

        sealed class Switch : VisualElement
        {
            readonly VisualElement knob;
            bool on;

            public Switch(bool value, Action<bool> onChange, bool enabled, string label)
            {
                on = value;
                style.width = 36;
                style.height = 24;
                style.flexShrink = 0;
                style.flexGrow = 0;
                Ui.Round(this, 12);
                knob = new VisualElement { pickingMode = PickingMode.Ignore };
                knob.style.position = Position.Absolute;
                knob.style.width = 20;
                knob.style.height = 20;
                Ui.Round(knob, 10);
                knob.style.backgroundColor = Theme.Paper;
                Theme.Border(knob, KnobLine);
                Add(knob);
                Paint();
                RegisterCallback<ClickEvent>(e =>
                {
                    if (!enabledSelf) return;
                    e.StopPropagation();
                    on = !on;
                    Paint();
                    onChange?.Invoke(on);
                });
                if (!string.IsNullOrEmpty(label)) tooltip = label;
                SetEnabled(enabled);
                if (!enabled) style.opacity = 0.5f;
            }

            void Paint()
            {
                // the off track's outline is inside its box, as the original's inset shadow; the knob keeps 2 px all round
                style.backgroundColor = on ? Theme.Blue600 : Theme.Ink200;
                Theme.Border(this, on ? Theme.Blue600 : Theme.Ink400, on ? 0 : 1.5f);
                float inset = on ? 2 : 0.5f;
                knob.style.top = inset;
                knob.style.left = on ? 14 : inset;
            }
        }

        /// <summary>A range slider (SettingsMenu .range, accent Blue600): a light Ink200 track, the part up to the value and the thumb in blue.</summary>
        public static Slider Range(Slider s, float width, bool enabled = true)
        {
            s.style.width = width;
            s.style.minHeight = 24;
            s.style.marginLeft = 0;
            s.style.marginRight = 0;
            s.style.marginTop = 0;
            s.style.marginBottom = 0;
            s.fill = true;
            PaintRange(s);
            s.RegisterCallback<AttachToPanelEvent>(_ => PaintRange(s));
            s.SetEnabled(enabled);
            if (!enabled) s.style.opacity = 0.5f;
            return s;
        }

        static void PaintRange(Slider s)
        {
            var tracker = s.Q(className: BaseSlider<float>.trackerUssClassName);
            if (tracker != null)
            {
                tracker.style.position = Position.Absolute;
                tracker.style.left = 0;
                tracker.style.right = 0;
                tracker.style.top = Length.Percent(50);
                tracker.style.height = 4;
                tracker.style.marginTop = -2;
                tracker.style.backgroundColor = Theme.Ink200;
                Theme.Border(tracker, Color.clear, 0);
                Ui.Round(tracker, 2);
            }
            var fill = s.Q(className: BaseSlider<float>.fillUssClassName);
            if (fill != null)
            {
                fill.style.backgroundColor = Theme.Blue600;
                Ui.Round(fill, 2);
            }
            var dragger = s.Q(className: BaseSlider<float>.draggerUssClassName);
            if (dragger != null)
            {
                dragger.style.position = Position.Absolute;
                dragger.style.width = 16;
                dragger.style.height = 16;
                dragger.style.top = Length.Percent(50);
                dragger.style.marginTop = -8;
                dragger.style.backgroundColor = Theme.Blue600;
                Theme.Border(dragger, Color.clear, 0);
                Ui.Round(dragger, 8);
            }
            var ring = s.Q(className: BaseSlider<float>.draggerBorderUssClassName);
            if (ring != null) ring.style.display = DisplayStyle.None;
        }

        /// <summary>A slider's value beside it (SettingsMenu .rangeValue): 13 px bold Ink800, right-aligned in 32 px.</summary>
        public static Label RangeValue(string text)
        {
            var v = Plain(text, Theme.FsMeta);
            Theme.Weight(v, 700);
            v.style.color = Theme.Ink800;
            v.style.minWidth = 32;
            v.style.unityTextAlign = TextAnchor.MiddleRight;
            return v;
        }

        /// <summary>A slider and its value side by side, 8 px apart (SettingsMenu .rangeWrap).</summary>
        public static VisualElement RangeWrap(Slider s, Label value)
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            r.Add(s);
            value.style.marginLeft = 8;
            r.Add(value);
            return r;
        }

        /// <summary>A scroll view's bar as the original's (global.css): 8 px, no arrows, an Ink200 thumb, no track.</summary>
        public static void Scrollbar(ScrollView sv, float inset = 14)
        {
            var sc = sv.verticalScroller;
            if (sc == null) return;
            sc.style.width = 8;
            sc.style.minWidth = 8;
            sc.style.backgroundColor = Color.clear;
            Theme.Border(sc, Color.clear, 0);
            sc.style.marginTop = inset;
            sc.style.marginBottom = inset;
            sc.style.marginRight = 3;
            if (sc.lowButton != null) sc.lowButton.style.display = DisplayStyle.None;
            if (sc.highButton != null) sc.highButton.style.display = DisplayStyle.None;
            var sl = sc.slider;
            if (sl == null) return;
            sl.style.marginTop = 0;
            sl.style.marginBottom = 0;
            sl.style.marginLeft = 0;
            sl.style.marginRight = 0;
            var tracker = sl.Q(className: BaseSlider<float>.trackerUssClassName);
            if (tracker != null)
            {
                tracker.style.backgroundColor = Color.clear;
                Theme.Border(tracker, Color.clear, 0);
            }
            var dragger = sl.Q(className: BaseSlider<float>.draggerUssClassName);
            if (dragger != null)
            {
                dragger.style.position = Position.Absolute;
                dragger.style.left = 2;
                dragger.style.right = 2;
                dragger.style.width = StyleKeyword.Auto;
                dragger.style.marginLeft = 0;
                dragger.style.marginRight = 0;
                dragger.style.backgroundColor = Theme.Ink200;
                Theme.Border(dragger, Color.clear, 0);
                Ui.Round(dragger, 2);
            }
            var ring = sl.Q(className: BaseSlider<float>.draggerBorderUssClassName);
            if (ring != null) ring.style.display = DisplayStyle.None;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Icons (lucide's, on a 24-unit grid), whose colour can change with the pointer

        internal sealed class Glyph : VisualElement
        {
            readonly string icon;
            Color color;

            public Glyph(string icon, float size, Color color)
            {
                this.icon = icon;
                this.color = color;
                pickingMode = PickingMode.Ignore;
                style.width = size;
                style.height = size;
                style.flexShrink = 0;
                generateVisualContent += Draw;
            }

            public Color Color
            {
                get => color;
                set
                {
                    if (color == value) return;
                    color = value;
                    MarkDirtyRepaint();
                }
            }

            void Draw(MeshGenerationContext mgc)
            {
                float k = contentRect.width / 24f;
                if (!(k > 0)) return;
                var p = mgc.painter2D;
                p.strokeColor = color;
                p.lineWidth = 2 * k;
                p.lineCap = LineCap.Round;
                p.lineJoin = LineJoin.Round;
                p.BeginPath();
                Path(icon, p, k);
                p.Stroke();
            }
        }

        static void Path(string name, Painter2D p, float k)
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
            switch (name)
            {
                case "play":
                    Closed(6, 3, 20, 12, 6, 21);
                    break;
                case "fast-forward":
                    Closed(13, 19, 22, 12, 13, 5);
                    Closed(2, 19, 11, 12, 2, 5);
                    break;
                case "graduation-cap":
                    Closed(2.2f, 10, 12, 5, 21.8f, 10, 12, 15);
                    L(22, 10, 22, 16);
                    p.MoveTo(P(6, 12.5f));
                    p.LineTo(P(6, 16));
                    p.BezierCurveTo(P(6, 17.66f), P(8.69f, 19), P(12, 19));
                    p.BezierCurveTo(P(15.31f, 19), P(18, 17.66f), P(18, 16));
                    p.LineTo(P(18, 12.5f));
                    break;
                case "sparkles":
                    p.MoveTo(P(12, 2.5f));
                    p.QuadraticCurveTo(P(13.2f, 10.8f), P(21.5f, 12));
                    p.QuadraticCurveTo(P(13.2f, 13.2f), P(12, 21.5f));
                    p.QuadraticCurveTo(P(10.8f, 13.2f), P(2.5f, 12));
                    p.QuadraticCurveTo(P(10.8f, 10.8f), P(12, 2.5f));
                    p.ClosePath();
                    L(20, 3, 20, 7);
                    L(22, 5, 18, 5);
                    L(4, 17, 4, 19);
                    L(5, 18, 3, 18);
                    break;
                case "circle-check":
                    Circle(12, 12, 10);
                    L(9, 12, 11, 14, 15, 10);
                    break;
                case "triangle-alert":
                    Closed(12, 3.2f, 21.6f, 20.2f, 2.4f, 20.2f);
                    L(12, 9, 12, 13);
                    L(12, 17, 12.01f, 17);
                    break;
                case "arrow-up-from-line":
                    L(18, 9, 12, 3, 6, 9);
                    L(12, 3, 12, 17);
                    L(5, 21, 19, 21);
                    break;
                case "log-out":
                    L(16, 17, 21, 12, 16, 7);
                    L(21, 12, 9, 12);
                    p.MoveTo(P(9, 21));
                    p.LineTo(P(5, 21));
                    p.ArcTo(P(3, 21), P(3, 19), 2 * k);
                    p.LineTo(P(3, 5));
                    p.ArcTo(P(3, 3), P(5, 3), 2 * k);
                    p.LineTo(P(9, 3));
                    break;
                case "rotate-ccw":
                    p.MoveTo(P(3, 12));
                    p.Arc(P(12, 12), 9 * k, Angle.Degrees(180), Angle.Degrees(-137), ArcDirection.CounterClockwise);
                    p.LineTo(P(3, 8));
                    L(3, 3, 3, 8, 8, 8);
                    break;
                case "x":
                    L(18, 6, 6, 18);
                    L(6, 6, 18, 18);
                    break;
            }
        }

        /// <summary>The cube mark (TopBar.tsx Logo, the title screen's at 52 px): three faces and a white chevron.</summary>
        internal sealed class Logo : VisualElement
        {
            public Logo(float size)
            {
                pickingMode = PickingMode.Ignore;
                style.width = size;
                style.height = size;
                style.flexShrink = 0;
                generateVisualContent += Draw;
            }

            void Draw(MeshGenerationContext mgc)
            {
                float k = contentRect.width / 32f;
                if (!(k > 0)) return;
                var p = mgc.painter2D;
                Vector2 P(float x, float y) => new Vector2(x * k, y * k);
                void Face(Color c, params float[] xy)
                {
                    p.fillColor = c;
                    p.BeginPath();
                    p.MoveTo(P(xy[0], xy[1]));
                    for (int i = 2; i + 1 < xy.Length; i += 2) p.LineTo(P(xy[i], xy[i + 1]));
                    p.ClosePath();
                    p.Fill();
                }
                Face(LogoTop, 16, 2.5f, 28.5f, 9.5f, 16, 16.5f, 3.5f, 9.5f);
                Face(Theme.Blue600, 3.5f, 9.5f, 16, 16.5f, 16, 29.5f, 3.5f, 22.5f);
                Face(Theme.Blue700, 28.5f, 9.5f, 16, 16.5f, 16, 29.5f, 28.5f, 22.5f);
                p.strokeColor = Theme.Paper;
                p.lineWidth = 2.2f * k;
                p.lineCap = LineCap.Round;
                p.lineJoin = LineJoin.Round;
                p.BeginPath();
                p.MoveTo(P(9, 10.2f));
                p.LineTo(P(16, 6.4f));
                p.LineTo(P(23, 10.2f));
                p.Stroke();
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // The title screen's backdrop and the Continue button's face

        /// <summary>
        /// The title screen's wash over the world (TitleScreen .backdrop): a pale blue-grey radial gradient (1200 × 600
        /// px at 50 % 40 %, 20 % strong in the middle, 78 % at the edge) over a white-to-blue linear one, as a mesh of
        /// vertex colours. (The original also blurs the world behind it by 3 px, which UI Toolkit cannot.)
        /// </summary>
        internal sealed class Wash : VisualElement
        {
            const int NX = 32, NY = 20;
            static readonly Color Mist = Theme.Ink100;
            static readonly Color LinearTop = A(Theme.Paper, 0.35f);
            static readonly Color LinearBottom = A(Palette.Hex("#dce5f8"), 0.6f);

            public Wash()
            {
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                style.left = 0;
                style.top = 0;
                style.right = 0;
                style.bottom = 0;
                generateVisualContent += Draw;
            }

            static Vector4 Pre(Color c) => new Vector4(c.r * c.a, c.g * c.a, c.b * c.a, c.a);

            void Draw(MeshGenerationContext mgc)
            {
                float w = layout.width, h = layout.height;
                if (!(w > 1) || !(h > 1)) return;
                var verts = new Vertex[(NX + 1) * (NY + 1)];
                var idx = new ushort[NX * NY * 6];
                float cx = w * 0.5f, cy = h * 0.4f;
                Vector4 top = Pre(LinearTop), bottom = Pre(LinearBottom);
                for (int j = 0; j <= NY; j++)
                {
                    float y = h * j / NY;
                    var lin = Vector4.Lerp(top, bottom, (float)j / NY);
                    for (int i = 0; i <= NX; i++)
                    {
                        float x = w * i / NX;
                        float dx = (x - cx) / 1200f, dy = (y - cy) / 600f;
                        float t = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                        float ra = Mathf.Lerp(0.2f, 0.78f, t);
                        // the radial layer is on top of the linear one (CSS paints the first background last)
                        var rad = new Vector4(Mist.r * ra, Mist.g * ra, Mist.b * ra, ra);
                        var o = rad + lin * (1 - ra);
                        var c = o.w > 0.0001f ? new Color(o.x / o.w, o.y / o.w, o.z / o.w, o.w) : Color.clear;
                        verts[j * (NX + 1) + i] = new Vertex { position = new Vector3(x, y, Vertex.nearZ), tint = c };
                    }
                }
                int n = 0;
                for (int j = 0; j < NY; j++)
                    for (int i = 0; i < NX; i++)
                    {
                        ushort a = (ushort)(j * (NX + 1) + i), b = (ushort)(a + 1), c = (ushort)(a + NX + 1), d = (ushort)(c + 1);
                        idx[n++] = a;
                        idx[n++] = b;
                        idx[n++] = c;
                        idx[n++] = b;
                        idx[n++] = d;
                        idx[n++] = c;
                    }
                var md = mgc.Allocate(verts.Length, idx.Length);
                if (md.vertexCount == 0) return;
                md.SetAllVertices(verts);
                md.SetAllIndices(idx);
            }
        }

        /// <summary>
        /// A diagonal gradient face on a rounded box (TitleScreen .continue: 135°, Blue600 to Blue700), drawn over its
        /// own flat background so a missing gradient still leaves the first colour.
        /// </summary>
        public static void Gradient(VisualElement e, Color from, Color to, float radius)
        {
            e.style.backgroundColor = from;
            Ui.Round(e, radius);
            e.generateVisualContent += mgc =>
            {
                float w = e.layout.width, h = e.layout.height;
                if (!(w > 1) || !(h > 1)) return;
                var p = mgc.painter2D;
                // CSS's 135° line: through the centre towards the bottom right, long enough to reach both corners
                var dir = new Vector2(0.70710677f, 0.70710677f);
                float len = (w + h) * 0.70710677f;
                var mid = new Vector2(w / 2, h / 2);
                p.fillGradient = FillGradient.MakeLinearGradient(from, to, mid - dir * len / 2, mid + dir * len / 2, AddressMode.Clamp);
                float r = Mathf.Min(radius, Mathf.Min(w, h) / 2);
                p.BeginPath();
                p.MoveTo(new Vector2(r, 0));
                p.LineTo(new Vector2(w - r, 0));
                p.ArcTo(new Vector2(w, 0), new Vector2(w, r), r);
                p.LineTo(new Vector2(w, h - r));
                p.ArcTo(new Vector2(w, h), new Vector2(w - r, h), r);
                p.LineTo(new Vector2(r, h));
                p.ArcTo(new Vector2(0, h), new Vector2(0, h - r), r);
                p.LineTo(new Vector2(0, r));
                p.ArcTo(new Vector2(0, 0), new Vector2(r, 0), r);
                p.ClosePath();
                p.Fill();
            };
        }
    }
}
