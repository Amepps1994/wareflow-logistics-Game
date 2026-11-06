using System;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// The overlays' pieces in the original's light look: the buttons of primitives.module.css (primary, secondary,
    /// ghost, danger, the segmented control's segments) with their hover states, the small icon buttons the cards and
    /// dialogs close with, text links, keyboard keys, the left column's cards (LeftStack.module.css), their eyebrows,
    /// severity badges and countdown, a thin scrollbar, and the line icons those use (lucide's, on its 24-unit grid).
    /// </summary>
    internal static class StyleOv
    {
        static readonly Color Clear = new Color(0, 0, 0, 0);

        /// <summary>primitives' .btn-danger line.</summary>
        public static readonly Color DangerLine = Palette.Hex("#f3c4bf");

        /// <summary>The world labels' warn and bad washes (global.css .wf-wl--warn, .wf-wl--bad).</summary>
        public static readonly Color LabelWarnBg = Palette.Hex("#fff8e8");
        public static readonly Color LabelBadBg = Palette.Hex("#fff0ee");
        /// <summary>A selected label's second line and bar track: white at 84 % and 28 % on the blue.</summary>
        public static readonly Color LabelSelSub = new Color(1, 1, 1, 0.84f);
        public static readonly Color LabelSelTrack = new Color(1, 1, 1, 0.28f);
        /// <summary>A label's progress track: ink at 10 %.</summary>
        public static readonly Color LabelTrack = new Color(20 / 255f, 32 / 255f, 59 / 255f, 0.1f);
        /// <summary>The hover hint's box: ink at 96 %.</summary>
        public static readonly Color TooltipBg = new Color(Theme.Ink900.r, Theme.Ink900.g, Theme.Ink900.b, 0.96f);

        /// <summary>A colour as rich text wants it (#rrggbb).</summary>
        public static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

        /// <summary>A line of text at a Barlow weight.</summary>
        public static Label T(string text, int size, Color color, int weight = 400, bool wrap = true)
        {
            var l = Ui.T(text, size, color, false, wrap);
            if (weight != 400) Theme.Weight(l, weight);
            return l;
        }

        // ------------------------------------------------------------------------------------------------- buttons

        public enum Kind { primary, secondary, ghost, danger, segment, segmentOn }

        sealed class Look
        {
            public Kind kind;
            public bool small, hover;
        }

        /// <summary>A button in one of primitives' variants, small (26 px, .btn-sm) or medium (32 px, .btn-md).</summary>
        public static Button Btn(string text, Action onClick, Kind kind = Kind.secondary, bool small = true, bool enabled = true, string tooltip = null)
        {
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = text };
            Dress(b, kind, small);
            if (!enabled) b.style.opacity = 0.5f;
            b.SetEnabled(enabled);
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        /// <summary>Give a button a variant (again, as often as needed: a segment chosen or not); the hover follows it.</summary>
        public static Button Dress(Button b, Kind kind, bool small = true)
        {
            if (!(b.userData is Look look))
            {
                look = new Look();
                b.userData = look;
                var l = look;
                b.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    l.hover = b.enabledInHierarchy;
                    Apply(b, l);
                });
                b.RegisterCallback<PointerLeaveEvent>(_ =>
                {
                    l.hover = false;
                    Apply(b, l);
                });
                b.style.marginLeft = 0;
                b.style.marginRight = 0;
                b.style.marginTop = 0;
                b.style.marginBottom = 0;
                b.style.paddingTop = 0;
                b.style.paddingBottom = 0;
                b.style.flexShrink = 0;
                b.style.whiteSpace = WhiteSpace.NoWrap;
                b.style.unityTextAlign = TextAnchor.MiddleCenter;
                Theme.Weight(b, 600);
            }
            look.kind = kind;
            look.small = small;
            Apply(b, look);
            return b;
        }

        static void Apply(Button b, Look l)
        {
            bool h = l.hover;
            Color face, edge, ink;
            switch (l.kind)
            {
                case Kind.primary:
                    face = edge = h ? Theme.Blue700 : Theme.Blue600;
                    ink = Theme.Paper;
                    break;
                case Kind.ghost:
                    face = edge = h ? Theme.Ink100 : Clear;
                    ink = h ? Theme.Ink900 : Theme.Ink600;
                    break;
                case Kind.danger:
                    face = h ? Theme.Red100 : Theme.Paper;
                    edge = DangerLine;
                    ink = Theme.Red700;
                    break;
                case Kind.segment:
                    face = edge = Clear;
                    ink = h ? Theme.Ink900 : Theme.Ink600;
                    break;
                case Kind.segmentOn:
                    // .segmentOn's lift is a shadow; the hairline stands in for it
                    face = Theme.Paper;
                    edge = Theme.Ink150;
                    ink = Theme.Ink900;
                    break;
                default:
                    face = h ? Theme.Blue50 : Theme.Paper;
                    edge = h ? Theme.Blue300 : Theme.Ink200;
                    ink = h ? Theme.Blue700 : Theme.Ink800;
                    break;
            }
            bool seg = l.kind == Kind.segment || l.kind == Kind.segmentOn;
            b.style.backgroundColor = face;
            Theme.Border(b, edge);
            b.style.color = ink;
            // .btn-sm 26 px, 0 9, the meta size, radius 6; .btn-md 32 px, 0 12, the body size; .seg-md 26 px, 0 10, the body size
            b.style.minHeight = seg || l.small ? 26 : 32;
            float pad = seg ? 10 : l.small ? 9 : 12;
            b.style.paddingLeft = pad;
            b.style.paddingRight = pad;
            b.style.fontSize = !seg && l.small ? Theme.FsMeta : Theme.FsBody;
            Ui.Round(b, seg ? Theme.RadiusSm : l.small ? 6 : Theme.RadiusSm);
            // an icon in the button takes its ink
            foreach (var c in b.Children())
            {
                if (c is GlyphView g) g.Tint = ink;
                else if (c is HudGlyphView hg) hg.Tint = ink;
            }
        }

        /// <summary>
        /// A square icon button (LeftStack's .close, Toasts' .close, Overlays' .close): no fill, a quiet icon that darkens on
        /// a light grey under the pointer. A dialog's close has a pale face of its own.
        /// </summary>
        public static Button IconBtn(Glyph glyph, Action onClick, string tooltip, float box = 24, float icon = 14, float radius = 6, bool dialog = false)
        {
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = "" };
            b.style.width = box;
            b.style.height = box;
            b.style.minWidth = box;
            b.style.minHeight = box;
            b.style.flexShrink = 0;
            b.style.marginLeft = 0;
            b.style.marginRight = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            Ui.Pad(b, 0, 0);
            Theme.Border(b, Clear, 0);
            Ui.Round(b, radius);
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            Color idleBg = dialog ? Theme.Ink50 : Clear, idleInk = dialog ? Theme.Ink600 : Theme.Ink400;
            Color hoverInk = dialog ? Theme.Ink900 : Theme.Ink800;
            var g = new GlyphView(glyph, icon, idleInk);
            b.Add(g);
            b.style.backgroundColor = idleBg;
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                b.style.backgroundColor = Theme.Ink100;
                g.Tint = hoverInk;
            });
            b.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                b.style.backgroundColor = idleBg;
                g.Tint = idleInk;
            });
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        /// <summary>A text button that reads as a link (LeftStack's .link, Toasts' .view, Panel's .link): bold blue, underlined under the pointer, a 24 px target.</summary>
        public static Button Link(string text, Action onClick, string tooltip = null, Color? color = null, int size = Theme.FsMeta, int weight = 700, Color? hoverColor = null)
        {
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = text };
            var ink = color ?? Theme.Blue600;
            b.style.backgroundColor = Clear;
            Theme.Border(b, Clear, 0);
            Ui.Pad(b, 0, 0);
            b.style.marginLeft = 0;
            b.style.marginRight = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            b.style.minHeight = 24;
            b.style.fontSize = size;
            b.style.color = ink;
            Theme.Weight(b, weight);
            b.style.unityTextAlign = TextAnchor.MiddleLeft;
            b.style.whiteSpace = WhiteSpace.NoWrap;
            b.style.alignSelf = Align.FlexStart;
            b.style.flexShrink = 0;
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                b.text = $"<u>{text}</u>";
                if (hoverColor != null) b.style.color = hoverColor.Value;
            });
            b.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                b.text = text;
                b.style.color = ink;
            });
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        // ------------------------------------------------------------------------------------------------- pieces

        /// <summary>A keyboard key (primitives' .kbd): white, a light line with a thicker bottom, the caption size in mid ink.</summary>
        public static Label Kbd(string key)
        {
            var k = T(key, Theme.FsCaption, Theme.Ink600, 600, false);
            k.style.backgroundColor = Theme.Paper;
            Theme.Border(k, Theme.Ink200);
            k.style.borderBottomWidth = 2;
            Ui.Round(k, Theme.RadiusXs);
            k.style.minWidth = 20;
            k.style.height = 20;
            k.style.paddingLeft = 5;
            k.style.paddingRight = 5;
            k.style.unityTextAlign = TextAnchor.MiddleCenter;
            k.style.flexShrink = 0;
            k.style.marginRight = 3;
            k.style.marginBottom = 3;
            return k;
        }

        /// <summary>A card in the left column (LeftStack's .card): white, the hairline, the large radius; a whole card, never squeezed.</summary>
        public static VisualElement Card(Color? edge = null)
        {
            var c = new VisualElement();
            c.style.backgroundColor = Theme.Paper;
            Theme.Border(c, Theme.Hairline);
            Ui.Round(c, Theme.RadiusLg);
            c.style.paddingTop = 12;
            c.style.paddingBottom = 13;
            c.style.paddingLeft = 14;
            c.style.paddingRight = 14;
            c.style.marginBottom = 10;
            c.style.flexShrink = 0;
            c.style.overflow = Overflow.Hidden;
            if (edge != null)
            {
                c.style.borderLeftWidth = 4;
                c.style.borderLeftColor = edge.Value;
            }
            return c;
        }

        /// <summary>A card's eyebrow (LeftStack's .eyebrow, Milestones' .eyebrow): bold capitals, spaced out, taking the room left.</summary>
        public static Label Eyebrow(string text, int size, Color color)
        {
            var e = T(text.ToUpperInvariant(), size, color, 700, false);
            e.style.letterSpacing = size * 0.08f;
            e.style.flexGrow = 1;
            e.style.flexShrink = 1;
            e.style.minWidth = 0;
            e.style.overflow = Overflow.Hidden;
            e.style.textOverflow = TextOverflow.Ellipsis;
            return e;
        }

        /// <summary>A rounded square with an icon on a pale wash (LeftStack's .badge, Toasts' .icon).</summary>
        public static VisualElement Badge(Glyph glyph, Color wash, Color ink, float box, float icon, float radius)
        {
            var b = new VisualElement { pickingMode = PickingMode.Ignore };
            b.style.width = box;
            b.style.height = box;
            b.style.flexShrink = 0;
            b.style.backgroundColor = wash;
            Ui.Round(b, radius);
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            b.Add(new GlyphView(glyph, icon, ink));
            return b;
        }

        public static Glyph SevGlyph(NotificationSeverity sev) =>
            sev == NotificationSeverity.success ? Glyph.circleCheck : sev == NotificationSeverity.warning ? Glyph.triangleAlert : sev == NotificationSeverity.critical ? Glyph.circleAlert : Glyph.info;

        /// <summary>A notice's icon (Toasts' .icon): 28 px, its tone's tint, the icon in the tone.</summary>
        public static VisualElement ToastIcon(NotificationSeverity sev)
        {
            Color wash, ink;
            switch (sev)
            {
                case NotificationSeverity.success: wash = Theme.Green100; ink = Theme.Green600; break;
                case NotificationSeverity.warning: wash = Theme.Amber100; ink = Theme.Amber600; break;
                case NotificationSeverity.critical: wash = Theme.Red100; ink = Theme.Red500; break;
                default: wash = Theme.Blue100; ink = Theme.Blue600; break;
            }
            return Badge(SevGlyph(sev), wash, ink, 28, 17, 8);
        }

        /// <summary>A decision's badge (LeftStack's .badge, .ev-warning, .ev-critical): 24 px, the darker inks.</summary>
        public static VisualElement CardBadge(NotificationSeverity sev)
        {
            Color wash, ink;
            switch (sev)
            {
                case NotificationSeverity.success: wash = Theme.Green100; ink = Theme.Green700; break;
                case NotificationSeverity.warning: wash = Theme.Amber100; ink = Theme.Amber700; break;
                case NotificationSeverity.critical: wash = Theme.Red100; ink = Theme.Red700; break;
                default: wash = Theme.Blue100; ink = Theme.Blue600; break;
            }
            return Badge(SevGlyph(sev), wash, ink, 24, 15, 7);
        }

        /// <summary>The time left along a card's foot (LeftStack's .countdown): a 3 px track the width of the card; the fill is the first child.</summary>
        public static VisualElement Countdown(Color fill)
        {
            var track = new VisualElement();
            track.style.position = Position.Absolute;
            track.style.left = 0;
            track.style.right = 0;
            track.style.bottom = 0;
            track.style.height = 3;
            track.style.backgroundColor = Theme.Ink100;
            var f = new VisualElement { pickingMode = PickingMode.Ignore };
            f.style.height = Length.Percent(100);
            f.style.width = Length.Percent(100);
            f.style.backgroundColor = fill;
            track.Add(f);
            return track;
        }

        /// <summary>A thin, quiet scrollbar (LeftStack's scrollbar-color: ink 200 on nothing): no arrow buttons, a rounded thumb,
        /// kept <paramref name="inset"/> px from the ends (clear of a rounded box's corners).</summary>
        public static void ThinScroller(ScrollView sv, float inset = 4)
        {
            var s = sv?.verticalScroller;
            if (s == null) return;
            s.style.width = 8;
            s.style.minWidth = 8;
            s.style.backgroundColor = Clear;
            Theme.Border(s, Clear, 0);
            if (s.lowButton != null) s.lowButton.style.display = DisplayStyle.None;
            if (s.highButton != null) s.highButton.style.display = DisplayStyle.None;
            var slider = s.slider;
            if (slider == null) return;
            slider.style.marginTop = inset;
            slider.style.marginBottom = inset;
            var tracker = slider.Q("unity-tracker");
            if (tracker != null)
            {
                tracker.style.backgroundColor = Clear;
                Theme.Border(tracker, Clear, 0);
            }
            var border = slider.Q("unity-dragger-border");
            if (border != null) border.style.display = DisplayStyle.None;
            var dragger = slider.Q("unity-dragger");
            if (dragger != null)
            {
                dragger.style.backgroundColor = Theme.Ink200;
                Theme.Border(dragger, Clear, 0);
                Ui.Round(dragger, 4);
                dragger.style.left = 1;
                dragger.style.right = 1;
            }
        }

        // ------------------------------------------------------------------------------------------------- icons

        public enum Glyph { x, info, circleCheck, triangleAlert, circleAlert, minus, chevronDown, trendingUp, graduationCap, calendarClock, mouse, keyboard, target, award, lockIcon, hand }

        public static GlyphView Icon(Glyph g, float size, Color tint) => new GlyphView(g, size, tint);

        /// <summary>A line icon (lucide's, on its 24-unit grid, 2 units wide, round ends) drawn with the UI painter in one colour.</summary>
        public sealed class GlyphView : VisualElement
        {
            readonly Glyph kind;
            Color tint;

            public GlyphView(Glyph kind, float size, Color tint)
            {
                this.kind = kind;
                this.tint = tint;
                style.width = size;
                style.height = size;
                style.flexShrink = 0;
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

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
                void Dot(float cx, float cy) => Circle(cx, cy, 1.15f, true);
                void Poly(bool close, params float[] xy)
                {
                    p.BeginPath();
                    p.MoveTo(V(xy[0], xy[1]));
                    for (int i = 2; i + 1 < xy.Length; i += 2) p.LineTo(V(xy[i], xy[i + 1]));
                    if (close) p.ClosePath();
                    p.Stroke();
                }
                // a rounded rectangle, clockwise from the top left
                void RoundRect(float x, float y, float w, float h, float rad)
                {
                    p.BeginPath();
                    p.MoveTo(V(x + rad, y));
                    p.LineTo(V(x + w - rad, y));
                    p.Arc(V(x + w - rad, y + rad), rad * k, Deg(270), Deg(360), ArcDirection.Clockwise);
                    p.LineTo(V(x + w, y + h - rad));
                    p.Arc(V(x + w - rad, y + h - rad), rad * k, Deg(0), Deg(90), ArcDirection.Clockwise);
                    p.LineTo(V(x + rad, y + h));
                    p.Arc(V(x + rad, y + h - rad), rad * k, Deg(90), Deg(180), ArcDirection.Clockwise);
                    p.LineTo(V(x, y + rad));
                    p.Arc(V(x + rad, y + rad), rad * k, Deg(180), Deg(270), ArcDirection.Clockwise);
                    p.ClosePath();
                    p.Stroke();
                }

                switch (kind)
                {
                    case Glyph.x:
                        Line(18, 6, 6, 18);
                        Line(6, 6, 18, 18);
                        break;
                    case Glyph.info:
                        Circle(12, 12, 10, false);
                        Line(12, 16, 12, 12);
                        Dot(12, 8);
                        break;
                    case Glyph.circleCheck:
                        Circle(12, 12, 10, false);
                        Poly(false, 9, 12, 11, 14, 15, 10);
                        break;
                    case Glyph.triangleAlert:
                        Poly(true, 12, 3.5f, 21.5f, 20.5f, 2.5f, 20.5f);
                        Line(12, 9, 12, 13);
                        Dot(12, 17);
                        break;
                    case Glyph.circleAlert:
                        Circle(12, 12, 10, false);
                        Line(12, 8, 12, 12);
                        Dot(12, 16);
                        break;
                    case Glyph.minus:
                        Line(5, 12, 19, 12);
                        break;
                    case Glyph.chevronDown:
                        Poly(false, 6, 9, 12, 15, 18, 9);
                        break;
                    case Glyph.trendingUp:
                        Poly(false, 22, 7, 13.5f, 15.5f, 8.5f, 10.5f, 2, 17);
                        Poly(false, 16, 7, 22, 7, 22, 13);
                        break;
                    case Glyph.graduationCap:
                        Poly(true, 2, 10, 12, 5, 22, 10, 12, 15);
                        Line(22, 10, 22, 16);
                        p.BeginPath();
                        p.MoveTo(V(6, 12.5f));
                        p.LineTo(V(6, 16));
                        p.BezierCurveTo(V(6, 20), V(18, 20), V(18, 16));
                        p.LineTo(V(18, 12.5f));
                        p.Stroke();
                        break;
                    case Glyph.calendarClock:
                        p.BeginPath();
                        p.MoveTo(V(8.5f, 22));
                        p.LineTo(V(5, 22));
                        p.Arc(V(5, 20), 2 * k, Deg(90), Deg(180), ArcDirection.Clockwise);
                        p.LineTo(V(3, 6));
                        p.Arc(V(5, 6), 2 * k, Deg(180), Deg(270), ArcDirection.Clockwise);
                        p.LineTo(V(19, 4));
                        p.Arc(V(19, 6), 2 * k, Deg(270), Deg(360), ArcDirection.Clockwise);
                        p.LineTo(V(21, 7.5f));
                        p.Stroke();
                        Line(16, 2, 16, 6);
                        Line(8, 2, 8, 6);
                        Line(3, 10, 8, 10);
                        Circle(16, 16, 6, false);
                        Poly(false, 16, 14, 16, 16.3f, 17.5f, 17.5f);
                        break;
                    case Glyph.mouse:
                        RoundRect(5, 2, 14, 20, 7);
                        Line(12, 6, 12, 10);
                        break;
                    case Glyph.keyboard:
                        RoundRect(2, 4, 20, 16, 2);
                        Dot(6, 8);
                        Dot(10, 8);
                        Dot(14, 8);
                        Dot(18, 8);
                        Dot(8, 12);
                        Dot(12, 12);
                        Dot(16, 12);
                        Line(7, 16, 17, 16);
                        break;
                    case Glyph.target:
                        Circle(12, 12, 10, false);
                        Circle(12, 12, 6, false);
                        Circle(12, 12, 2, false);
                        break;
                    case Glyph.award:
                        Circle(12, 8, 6, false);
                        Poly(false, 15.5f, 12.9f, 17, 21.4f, 12, 18.6f, 7, 21.4f, 8.5f, 12.9f);
                        break;
                    case Glyph.lockIcon:
                        RoundRect(3, 11, 18, 11, 2);
                        p.BeginPath();
                        p.MoveTo(V(7, 11));
                        p.LineTo(V(7, 7));
                        p.Arc(V(12, 7), 5 * k, Deg(180), Deg(360), ArcDirection.Clockwise);
                        p.LineTo(V(17, 11));
                        p.Stroke();
                        break;
                    case Glyph.hand:
                    {
                        // three fingers, each up one side, round its tip and down the other
                        void Finger(float x0, float y0, float tipY, float y1)
                        {
                            p.BeginPath();
                            p.MoveTo(V(x0, y0));
                            p.LineTo(V(x0, tipY));
                            p.Arc(V(x0 + 2, tipY), 2 * k, Deg(180), Deg(360), ArcDirection.Clockwise);
                            p.LineTo(V(x0 + 4, y1));
                            p.Stroke();
                        }
                        Finger(14, 6, 6, 11);
                        Finger(10, 6, 4, 10);
                        Finger(6, 14, 6, 10.5f);
                        // the little finger, the side of the palm and the thumb curled in
                        p.BeginPath();
                        p.MoveTo(V(18, 8));
                        p.Arc(V(20, 8), 2 * k, Deg(180), Deg(360), ArcDirection.Clockwise);
                        p.LineTo(V(22, 14));
                        p.Arc(V(14, 14), 8 * k, Deg(0), Deg(90), ArcDirection.Clockwise);
                        p.LineTo(V(12, 22));
                        p.BezierCurveTo(V(9.2f, 22), V(7.5f, 21.14f), V(6.01f, 19.66f));
                        p.LineTo(V(2.41f, 16.06f));
                        p.Arc(V(3.825f, 14.65f), 2 * k, Deg(135), Deg(315), ArcDirection.Clockwise);
                        p.LineTo(V(7, 15));
                        p.Stroke();
                        break;
                    }
                }
            }
        }
    }
}
