using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace WareFlow.Game
{
    /// <summary>
    /// The top chrome's look in the original's light style (ui/TopBar.module.css, ui/Profile.module.css, NavTabs' career
    /// tracker and primitives' small buttons and keys): the brand's logo, buttons in a variant, hover washes, the key cap,
    /// the text fields' frame with its focus and error states, rings outside a round badge (CSS box-shadow rings), a thin
    /// scrollbar and the gradient textures. Colours and sizes come from Theme.
    /// </summary>
    internal static class StyleTb
    {
        public static readonly Color Clear = new Color(0, 0, 0, 0);

        public static Color Alpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        /// <summary>The logo's lit top face (TopBar.tsx Logo).</summary>
        static readonly Color LogoTop = Palette.Hex("#a9c0ff");

        /// <summary>The danger button's line (primitives' .btn-danger).</summary>
        static readonly Color DangerLine = Palette.Hex("#f3c4bf");

        /// <summary>The overdrawn cash chip's line (TopBar.module.css .cashNeg).</summary>
        public static readonly Color CashNegLine = Palette.Hex("#f6c9c3");

        // -------------------------------------------------------------------------------------------------------------
        // Buttons

        /// <summary>primitives' button variants, and the network menu's Open button (.openSiteBtn).</summary>
        public enum Variant { primary, secondary, ghost, danger, open }

        sealed class BtnState
        {
            public Variant variant;
            public bool hover;
        }

        /// <summary>A small button (primitives' .btn-sm: 26 px, 13 px type, a 6 px radius) in a variant, with its hover.</summary>
        public static Button Btn(string text, Action onClick, Variant variant, bool enabled = true, string tooltip = null)
        {
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = text };
            var st = new BtnState { variant = variant };
            b.userData = st;
            b.style.fontSize = Theme.FsMeta;
            Theme.Weight(b, variant == Variant.open ? 700 : 600);
            b.style.height = variant == Variant.open ? 28 : 26;
            b.style.paddingTop = 0;
            b.style.paddingBottom = 0;
            b.style.paddingLeft = b.style.paddingRight = variant == Variant.open ? 10 : 9;
            Ui.Round(b, variant == Variant.open ? 8 : 6);
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.SetEnabled(enabled);
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                st.hover = true;
                Paint(b);
            });
            b.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                st.hover = false;
                Paint(b);
            });
            Paint(b);
            return b;
        }

        /// <summary>Change a button made by Btn to another variant (the practice chip's way back stands out once the shift is over).</summary>
        public static void SetVariant(Button b, Variant variant)
        {
            if (!(b.userData is BtnState st) || st.variant == variant) return;
            st.variant = variant;
            Paint(b);
        }

        static void Paint(Button b)
        {
            if (!(b.userData is BtnState st)) return;
            bool on = b.enabledSelf;
            bool hover = st.hover && on;
            Color face, edge, ink;
            switch (st.variant)
            {
                case Variant.primary:
                    face = edge = hover ? Theme.Blue700 : Theme.Blue600;
                    ink = Color.white;
                    break;
                case Variant.ghost:
                    face = hover ? Theme.Ink100 : Clear;
                    edge = Clear;
                    ink = hover ? Theme.Ink900 : Theme.Ink600;
                    break;
                case Variant.danger:
                    face = hover ? Theme.Red100 : Theme.Paper;
                    edge = DangerLine;
                    ink = Theme.Red700;
                    break;
                case Variant.open:
                    // .openSiteBtn: blue; off, a grey face with readable ink rather than half strength
                    if (!on)
                    {
                        face = Theme.Ink100;
                        edge = Theme.Ink200;
                        ink = Theme.Ink500;
                    }
                    else
                    {
                        face = hover ? Theme.Blue700 : Theme.Blue600;
                        edge = Theme.Blue600;
                        ink = Color.white;
                    }
                    break;
                default:
                    face = hover ? Theme.Blue50 : Theme.Paper;
                    edge = hover ? Theme.Blue300 : Theme.Ink200;
                    ink = hover ? Theme.Blue700 : Theme.Ink800;
                    break;
            }
            b.style.backgroundColor = face;
            Theme.Border(b, edge);
            b.style.color = ink;
            b.style.opacity = on || st.variant == Variant.open ? 1f : 0.5f;
        }

        /// <summary>A text button (TopBar.module.css .linkBtn): blue, no face; a little darker under the pointer.</summary>
        public static Button LinkBtn(string text, Action onClick)
        {
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = text };
            b.style.fontSize = Theme.FsMeta;
            Theme.Weight(b, 600);
            b.style.color = Theme.Blue600;
            b.style.backgroundColor = Clear;
            Theme.Border(b, Clear, 0);
            b.style.paddingLeft = b.style.paddingRight = 0;
            b.style.paddingTop = b.style.paddingBottom = 0;
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            b.RegisterCallback<PointerEnterEvent>(_ => b.style.color = Theme.Blue700);
            b.RegisterCallback<PointerLeaveEvent>(_ => b.style.color = Theme.Blue600);
            return b;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Hover washes

        /// <summary>A box with a wash under the pointer (the menus' rows), and what a click on it does.</summary>
        public static VisualElement Clickable(VisualElement e, Color normal, Color hover, Action onClick, string tooltip = null)
        {
            e.style.backgroundColor = normal;
            if (onClick == null) return e;
            e.RegisterCallback<PointerEnterEvent>(_ => e.style.backgroundColor = hover);
            e.RegisterCallback<PointerLeaveEvent>(_ => e.style.backgroundColor = normal);
            e.RegisterCallback<ClickEvent>(_ => onClick());
            if (!string.IsNullOrEmpty(tooltip)) e.tooltip = tooltip;
            return e;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The key cap and text fields

        /// <summary>primitives' .kbd: a white key with a light line, deeper at the bottom.</summary>
        public static Label Kbd(Label l)
        {
            l.style.fontSize = Theme.FsCaption;
            Theme.Weight(l, 600);
            l.style.color = Theme.Ink600;
            l.style.backgroundColor = Theme.Paper;
            Theme.Border(l, Theme.Ink200);
            l.style.borderBottomWidth = 2;
            Ui.Round(l, Theme.RadiusXs);
            l.style.minWidth = 20;
            l.style.height = 20;
            l.style.paddingLeft = l.style.paddingRight = 5;
            l.style.paddingTop = l.style.paddingBottom = 0;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.flexShrink = 0;
            return l;
        }

        /// <summary>The ink, caret and selection of a text field on a light face.</summary>
        public static void FieldInk(TextField f, VisualElement input)
        {
            // (UI Toolkit now wants these as USS custom properties, which an inline style cannot set and this HUD has no
            // style sheets for; the field's own colours are still taken where the theme does not override them)
#pragma warning disable CS0618
            f.textSelection.cursorColor = Theme.Ink900;
            f.textSelection.selectionColor = Theme.Blue200;
#pragma warning restore CS0618
            if (input == null) return;
            input.style.color = Theme.Ink900;
            input.Query<TextElement>().ForEach(t => t.style.color = Theme.Ink900);
        }

        /// <summary>
        /// A field's frame (Profile.module.css .input, TopBar.module.css .search): a pale face with a light line, white with
        /// a blue line while it has the keys, a red line when what is in it is wrong.
        /// </summary>
        public sealed class FieldFrame
        {
            readonly VisualElement box;
            readonly Color face, line, faceFocus, lineFocus, lineBad;
            bool focused, bad;

            public FieldFrame(VisualElement box, VisualElement focusSource, Color face, Color line, Color faceFocus, Color lineFocus, Color lineBad)
            {
                this.box = box;
                this.face = face;
                this.line = line;
                this.faceFocus = faceFocus;
                this.lineFocus = lineFocus;
                this.lineBad = lineBad;
                focusSource.RegisterCallback<FocusInEvent>(_ =>
                {
                    focused = true;
                    Apply();
                });
                focusSource.RegisterCallback<FocusOutEvent>(_ =>
                {
                    focused = false;
                    Apply();
                });
                Apply();
            }

            public bool Bad
            {
                get => bad;
                set
                {
                    if (bad == value) return;
                    bad = value;
                    Apply();
                }
            }

            void Apply()
            {
                if (box == null) return;
                box.style.backgroundColor = focused ? faceFocus : face;
                Theme.Border(box, bad ? lineBad : focused ? lineFocus : line);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Rings, scrollbars, gradients

        /// <summary>
        /// Rings outside a round element, where the original draws box-shadow rings (Profile.module.css .avatar and
        /// .swatchOn): a gap in the page's white, then a line. UI Toolkit draws outside an element's box, so the layout keeps
        /// the element's own size as the original's does.
        /// </summary>
        public sealed class Rings
        {
            readonly VisualElement e;
            Color line;
            float gap, width;
            bool on = true;

            public Rings(VisualElement e, float gap, Color line, float width)
            {
                this.e = e;
                this.gap = gap;
                this.line = line;
                this.width = width;
                e.generateVisualContent += Draw;
            }

            public bool On
            {
                get => on;
                set
                {
                    if (on == value) return;
                    on = value;
                    e.MarkDirtyRepaint();
                }
            }

            public void Set(float gap, Color line, float width)
            {
                this.gap = gap;
                this.line = line;
                this.width = width;
                e.MarkDirtyRepaint();
            }

            void Draw(MeshGenerationContext mgc)
            {
                if (!on) return;
                float w = e.layout.width, h = e.layout.height;
                if (!(w > 0) || !(h > 0)) return;
                var p = mgc.painter2D;
                var c = new Vector2(w / 2, h / 2);
                float r = Mathf.Min(w, h) / 2;
                if (gap > 0)
                {
                    p.strokeColor = Theme.Paper;
                    p.lineWidth = gap;
                    p.BeginPath();
                    p.Arc(c, r + gap / 2, Angle.Degrees(0), Angle.Degrees(360));
                    p.ClosePath();
                    p.Stroke();
                }
                if (width > 0)
                {
                    p.strokeColor = line;
                    p.lineWidth = width;
                    p.BeginPath();
                    p.Arc(c, r + gap + width / 2, Angle.Degrees(0), Angle.Degrees(360));
                    p.ClosePath();
                    p.Stroke();
                }
            }
        }

        /// <summary>A thin scrollbar on a light list (TopBar.module.css .notifList's scrollbar-width: thin): no arrows, a pale thumb.</summary>
        public static void ThinScroller(ScrollView sv)
        {
            var sc = sv?.verticalScroller;
            if (sc == null) return;
            sc.style.width = 8;
            sc.style.minWidth = 8;
            sc.style.backgroundColor = Clear;
            Theme.Border(sc, Clear, 0);
            if (sc.lowButton != null) sc.lowButton.style.display = DisplayStyle.None;
            if (sc.highButton != null) sc.highButton.style.display = DisplayStyle.None;
            var sl = sc.slider;
            if (sl == null) return;
            sl.style.marginTop = sl.style.marginBottom = sl.style.marginLeft = sl.style.marginRight = 0;
            sl.style.backgroundColor = Clear;
            var tracker = sl.Q("unity-tracker");
            if (tracker != null)
            {
                tracker.style.backgroundColor = Clear;
                Theme.Border(tracker, Clear, 0);
            }
            var edge = sl.Q("unity-dragger-border");
            if (edge != null)
            {
                edge.style.backgroundColor = Clear;
                Theme.Border(edge, Clear, 0);
            }
            var thumb = sl.Q("unity-dragger");
            if (thumb != null)
            {
                thumb.style.backgroundColor = Theme.Ink200;
                Theme.Border(thumb, Clear, 0);
                Ui.Round(thumb, 3);
                thumb.style.left = 1;
                thumb.style.width = 6;
                thumb.style.marginLeft = thumb.style.marginRight = 0;
                thumb.RegisterCallback<PointerEnterEvent>(_ => thumb.style.backgroundColor = Theme.Ink300);
                thumb.RegisterCallback<PointerLeaveEvent>(_ => thumb.style.backgroundColor = Theme.Ink200);
            }
        }

        static readonly Dictionary<string, Texture2D> gradients = new Dictionary<string, Texture2D>();

        /// <summary>CSS's linear-gradient(angle, from, to) as a small texture, made once (the site code's blue, the XP bar's).</summary>
        public static Texture2D Gradient(Color from, Color to, float angle)
        {
            string key = $"{ColorUtility.ToHtmlStringRGBA(from)}{ColorUtility.ToHtmlStringRGBA(to)}{angle}";
            if (gradients.TryGetValue(key, out var t) && t != null) return t;
            const int N = 32;
            t = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = $"top bar gradient {key}", hideFlags = HideFlags.DontSave };
            // the angle points from the start colour to the end one (0° up, 90° right); the line spans the square's corners along it
            float a = angle * Mathf.Deg2Rad;
            float dx = Mathf.Sin(a), dy = -Mathf.Cos(a);
            float len = Mathf.Abs(dx) + Mathf.Abs(dy);
            var px = new Color32[N * N];
            for (int row = 0; row < N; row++)
                for (int x = 0; x < N; x++)
                {
                    // the texture's first row is the bottom of the picture
                    float u = (x + 0.5f) / N - 0.5f, v = 1 - (row + 0.5f) / N - 0.5f;
                    px[row * N + x] = Color.Lerp(from, to, Mathf.Clamp01(0.5f + (u * dx + v * dy) / len));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            gradients[key] = t;
            return t;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The brand

        /// <summary>The logo (TopBar.tsx Logo): a box in the cladding's blues, lit from above, with the white fold line.</summary>
        public sealed class Logo : VisualElement
        {
            public Logo(float size = 30)
            {
                style.width = size;
                style.height = size;
                style.flexShrink = 0;
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
            }

            void Draw(MeshGenerationContext mgc)
            {
                var r = contentRect;
                if (!(r.width > 0) || !(r.height > 0)) return;
                // the original's 32-unit view box
                float k = Mathf.Min(r.width, r.height) / 32f;
                float ox = r.x + (r.width - 32 * k) / 2, oy = r.y + (r.height - 32 * k) / 2;
                Vector2 V(float x, float y) => new Vector2(ox + x * k, oy + y * k);
                var p = mgc.painter2D;
                void Face(Color c, params float[] xy)
                {
                    p.fillColor = c;
                    p.BeginPath();
                    p.MoveTo(V(xy[0], xy[1]));
                    for (int i = 2; i + 1 < xy.Length; i += 2) p.LineTo(V(xy[i], xy[i + 1]));
                    p.ClosePath();
                    p.Fill();
                }
                Face(LogoTop, 16, 2.5f, 28.5f, 9.5f, 16, 16.5f, 3.5f, 9.5f);
                Face(Theme.Blue600, 3.5f, 9.5f, 16, 16.5f, 16, 29.5f, 3.5f, 22.5f);
                Face(Theme.Blue700, 28.5f, 9.5f, 16, 16.5f, 16, 29.5f, 28.5f, 22.5f);
                p.strokeColor = Color.white;
                p.lineWidth = 2.2f * k;
                p.lineCap = LineCap.Round;
                p.lineJoin = LineJoin.Round;
                p.BeginPath();
                p.MoveTo(V(9, 10.2f));
                p.LineTo(V(16, 6.4f));
                p.LineTo(V(23, 10.2f));
                p.Stroke();
            }
        }
    }
}
