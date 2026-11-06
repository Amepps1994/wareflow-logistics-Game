using System;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// What the Performance and Stock pages' sections, and the small pieces the pages share, need beyond the kit (Ui and
    /// Theme) to look like the original's CSS: the icon tiles' and sparklines' shades by tone, a note in a tone, hover
    /// states, a text link, a strong figure inside a line of text, rules between rows, and stripes. UI Toolkit draws
    /// neither gradients nor box shadows: a gradient takes its middle shade, a shadow ring a hairline or a halo.
    /// </summary>
    internal static class StylePb
    {
        static Color H(string hex) => Palette.Hex(hex);

        /// <summary>A two-stop gradient's middle shade (the original's 160° tints).</summary>
        public static Color Mid(string a, string b) => Color.Lerp(H(a), H(b), 0.5f);

        /// <summary>A colour at another opacity.</summary>
        public static Color A(Color c, float a) => new Color(c.r, c.g, c.b, a);

        /// <summary>Nothing: a transparent face or line.</summary>
        public static readonly Color None = new Color(0, 0, 0, 0);

        /// <summary>The comfortable mark on a capacity bar (ContractsPanel .mark: ink at 35 %).</summary>
        public static readonly Color Mark = A(Theme.Ink900, 0.35f);

        /// <summary>The tracking card's truck thumbnails (TrackingSection .thumbIn, .thumbOut).</summary>
        public static readonly Color ThumbIn = Mid("#eef3ff", "#d8e3ff");
        public static readonly Color ThumbOut = Mid("#f1efff", "#e1dbff");

        /// <summary>The Finances cash block (Panel.module.css .money: #f3f6ff to #e9efff).</summary>
        public static readonly Color Money = Mid("#f3f6ff", "#e9efff");

        // ---- by tone -------------------------------------------------------------------------------------------------

        /// <summary>An icon tile's face (primitives' .tile-*: the tone's pale gradient, its middle shade).</summary>
        public static Color TileBg(Tone t)
        {
            switch (t)
            {
                case Tone.info: return Mid("#eef3ff", "#dfe8ff");
                case Tone.good: return Mid("#e9f8f0", "#d6f0e2");
                case Tone.warn: return Mid("#fff6e2", "#ffe9c2");
                case Tone.bad: return Mid("#fff0ee", "#fddcd8");
                case Tone.accent: return Mid("#f1efff", "#e3deff");
                default: return Theme.Ink100;
            }
        }

        /// <summary>An icon tile's icon (primitives' .tile-*).</summary>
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

        /// <summary>A sparkline's line, area and dot (primitives' .spark-*: as the fills, neutral in ink-400).</summary>
        public static Color Spark(Tone t) => t == Tone.neutral ? Theme.Ink400 : Theme.ToneFill(t);

        /// <summary>A note's face (Panel.module.css .note, .noteWarn, .noteBad: blue unless it is a warning or a problem).</summary>
        public static Color NoteBg(Tone? t) => t == Tone.warn ? Theme.Amber100 : t == Tone.bad ? Theme.Red100 : Theme.Blue50;

        /// <summary>A note's text.</summary>
        public static Color NoteInk(Tone? t) => t == Tone.warn ? Theme.Amber700 : t == Tone.bad ? Theme.Red700 : Theme.Blue800;

        /// <summary>Text in a tone (the panels' text-good, text-warn, text-bad; the rest in blue-700).</summary>
        public static Color TextTone(Tone t) => t == Tone.good || t == Tone.warn || t == Tone.bad ? Theme.ToneInk(t) : Theme.Blue700;

        /// <summary>A pill's ink (primitives' chips; a trait in violet-700 as the staff rows' .trait).</summary>
        public static Color PillInk(Tone t) => t == Tone.accent ? Theme.Violet700 : Theme.ToneInk(t);

        // ---- text --------------------------------------------------------------------------------------------------------

        /// <summary>A line of text at a Barlow weight (400, 500, 600, 700, 800).</summary>
        public static Label Text(string text, int size, Color color, int weight = 400, bool wrap = true)
        {
            var l = Ui.T(text, size, color, false, wrap);
            if (weight != 400) Theme.Weight(l, weight);
            return l;
        }

        static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

        /// <summary>A figure in bold dark ink inside a lighter line (the original's `.row b`).</summary>
        public static string Strong(string text) => $"<b><color=#{Hex(Theme.Ink900)}>{text}</color></b>";

        /// <summary>Text in a colour inside a rich-text line.</summary>
        public static string Ink(string text, Color c) => $"<color=#{Hex(c)}>{text}</color>";

        // ---- boxes --------------------------------------------------------------------------------------------------------

        public static void Pad(VisualElement e, float top, float right, float bottom, float left)
        {
            e.style.paddingTop = top;
            e.style.paddingRight = right;
            e.style.paddingBottom = bottom;
            e.style.paddingLeft = left;
        }

        /// <summary>A face, a line and a radius.</summary>
        public static T Box<T>(T e, Color face, Color line, float radius, float width = 1) where T : VisualElement
        {
            e.style.backgroundColor = face;
            Theme.Border(e, line, width);
            Ui.Round(e, radius);
            return e;
        }

        /// <summary>The class a row carries so the next one draws the rule between them (the original's `.row + .row`).</summary>
        public const string RowClass = "pb-rule-row";

        /// <summary>A 1 px ink-100 rule above a row when the row before it is one of the same list.</summary>
        public static void RuleAbove(VisualElement row, VisualElement parent)
        {
            row.AddToClassList(RowClass);
            if (parent.childCount == 0 || !parent[parent.childCount - 1].ClassListContains(RowClass)) return;
            row.style.borderTopWidth = 1;
            row.style.borderTopColor = Theme.Ink100;
        }

        // ---- hover -------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A box's face and line now and under the pointer. Registered after any other handler (a kit button's own), so
        /// its colours are the ones that stay.
        /// </summary>
        public static T Hover<T>(T e, Color face, Color line, Color hoverFace, Color hoverLine, Action<bool> also = null, float width = 1) where T : VisualElement
        {
            e.style.backgroundColor = face;
            Theme.Border(e, line, width);
            e.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (!e.enabledSelf) return;
                e.style.backgroundColor = hoverFace;
                Theme.Border(e, hoverLine, width);
                also?.Invoke(true);
            });
            e.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                e.style.backgroundColor = face;
                Theme.Border(e, line, width);
                also?.Invoke(false);
            });
            return e;
        }

        /// <summary>A kit button in another look: its face, line and ink now and under the pointer.</summary>
        public static Button Restyle(Button b, Color face, Color line, Color ink, Color hoverFace, Color hoverLine, Color hoverInk, float width = 1, Action<bool> also = null)
        {
            b.style.color = ink;
            Hover(b, face, line, hoverFace, hoverLine, on =>
            {
                b.style.color = on ? hoverInk : ink;
                also?.Invoke(on);
            }, width);
            return b;
        }

        /// <summary>Underline a label's text under the pointer and give it another colour (the original's link:hover).</summary>
        public static T Underline<T>(T e, Color ink, Color hoverInk) where T : TextElement
        {
            e.style.color = ink;
            string plain = null;
            e.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (!e.enabledSelf) return;
                plain = e.text;
                e.text = $"<u>{plain}</u>";
                e.style.color = hoverInk;
            });
            e.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (plain != null) e.text = plain;
                plain = null;
                e.style.color = ink;
            });
            return e;
        }

        /// <summary>A text link as a button (Panel.module.css .link): bold blue, no face, underlined under the pointer.</summary>
        public static Button Link(string text, Action run, string tip, int size)
        {
            var b = new Button(() =>
            {
                if (run != null) run();
            }) { text = text };
            b.style.fontSize = size;
            Theme.Weight(b, 700);
            b.style.backgroundColor = None;
            Theme.Border(b, None, 0);
            Ui.Round(b, 0);
            Ui.Pad(b, 1, 0);
            b.style.marginLeft = b.style.marginRight = b.style.marginTop = b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            if (!string.IsNullOrEmpty(tip)) b.tooltip = tip;
            Underline(b, Theme.Blue600, Theme.Blue600);
            return b;
        }

        // ---- painted -----------------------------------------------------------------------------------------------------

        /// <summary>
        /// Diagonal stripes painted over a box, cut to it: `rising` draws them as "/" (a 135° CSS stripe), otherwise "\"
        /// (45°); `period` is the distance from one stripe to the next across the box, `width` a stripe's thickness.
        /// </summary>
        public static void Stripes(VisualElement e, Color c, float width, float period, bool rising)
        {
            e.generateVisualContent += mgc =>
            {
                var r = e.contentRect;
                if (!(r.width > 0 && r.height > 0)) return;
                var p = mgc.painter2D;
                p.strokeColor = c;
                p.lineWidth = width;
                p.lineCap = LineCap.Butt;
                p.BeginPath();
                float h = r.height;
                for (float x = -h; x < r.width; x += period)
                {
                    float t0 = Mathf.Max(0, -x / h), t1 = Mathf.Min(1, (r.width - x) / h);
                    if (t1 <= t0) continue;
                    // a "/" stripe runs from (x, h) up to (x + h, 0); a "\" stripe from (x, 0) down to (x + h, h)
                    if (rising)
                    {
                        p.MoveTo(new Vector2(x + t0 * h, h * (1 - t0)));
                        p.LineTo(new Vector2(x + t1 * h, h * (1 - t1)));
                    }
                    else
                    {
                        p.MoveTo(new Vector2(x + t0 * h, h * t0));
                        p.LineTo(new Vector2(x + t1 * h, h * t1));
                    }
                }
                p.Stroke();
            };
        }
    }
}
