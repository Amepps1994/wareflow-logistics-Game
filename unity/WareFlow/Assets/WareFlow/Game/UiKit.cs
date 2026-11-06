using System;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD's building blocks in UI Toolkit, made in code: text, rows, cards, sections, chips in a tone, progress bars,
    /// buttons and small tables, in the original HUD's light glass look (ui/primitives; the tokens are in Theme).
    /// </summary>
    public static class Ui
    {
        /// <summary>A panel's glass.</summary>
        public static readonly Color Panel = Theme.PaperGlass;
        /// <summary>A card or tile inside a panel (Panel.module.css .tile).</summary>
        public static readonly Color Card = Theme.Ink50;
        public static readonly Color CardHover = Theme.Blue50;
        /// <summary>The rule between rows (primitives' .kv).</summary>
        public static readonly Color Line = Theme.Ink100;
        public static readonly Color Ink = Theme.Ink900;
        /// <summary>Labels and hints (primitives' .kvLabel, .fieldHint).</summary>
        public static readonly Color Muted = Theme.Ink500;
        /// <summary>The quietest text that still reads (4.5:1 on white).</summary>
        public static readonly Color Faint = Theme.Ink400;
        public static readonly Color Blue = Theme.Blue600;
        /// <summary>A secondary button's face.</summary>
        public static readonly Color ButtonBg = Theme.Paper;

        /// <summary>A tone's colour where one colour serves text and marks alike: shades readable on white (chips, bars
        /// and dots take Theme.ToneInk, ToneFill and ToneSoft).</summary>
        public static Color ToneColor(Tone t)
        {
            switch (t)
            {
                case Tone.good: return Theme.Green600;
                case Tone.info: return Theme.Blue600;
                case Tone.warn: return Theme.Amber600;
                case Tone.bad: return Theme.Red700;
                case Tone.accent: return Theme.Violet500;
                default: return Theme.Ink400;
            }
        }

        public static void Pad(VisualElement e, float v, float h)
        {
            e.style.paddingTop = v;
            e.style.paddingBottom = v;
            e.style.paddingLeft = h;
            e.style.paddingRight = h;
        }

        public static void Round(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r;
            e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r;
            e.style.borderBottomRightRadius = r;
        }

        public static void Margin(VisualElement e, float top, float bottom = 0)
        {
            e.style.marginTop = top;
            e.style.marginBottom = bottom;
        }

        /// <summary>A line of text (wrapping by default).</summary>
        public static Label T(string text, int size = 13, Color? color = null, bool bold = false, bool wrap = true)
        {
            var l = new Label(text ?? "");
            l.style.fontSize = size;
            l.style.color = color ?? Ink;
            if (bold) Theme.Weight(l, 700);
            l.style.whiteSpace = wrap ? WhiteSpace.Normal : WhiteSpace.NoWrap;
            l.style.marginLeft = 0;
            l.style.marginRight = 0;
            l.style.paddingLeft = 0;
            l.style.paddingRight = 0;
            l.style.paddingTop = 0;
            l.style.paddingBottom = 0;
            return l;
        }

        public static Label Add(VisualElement parent, string text, int size = 13, Color? color = null, bool bold = false)
        {
            var l = T(text, size, color, bold);
            parent.Add(l);
            return l;
        }

        /// <summary>A horizontal row; children keep their size unless they are told to grow.</summary>
        public static VisualElement Row(float gap = 6, bool center = true)
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            if (center) r.style.alignItems = Align.Center;
            r.userData = gap;
            return r;
        }

        /// <summary>Add children to a row with a gap between them.</summary>
        public static VisualElement Kids(VisualElement row, params VisualElement[] kids)
        {
            float gap = row.userData is float g ? g : 6;
            foreach (var k in kids)
            {
                if (k == null) continue;
                if (row.childCount > 0) k.style.marginLeft = gap;
                row.Add(k);
            }
            return row;
        }

        public static VisualElement Grow(VisualElement e)
        {
            e.style.flexGrow = 1;
            e.style.flexShrink = 1;
            e.style.minWidth = 0;
            return e;
        }

        public static VisualElement Spacer()
        {
            var s = new VisualElement();
            s.style.flexGrow = 1;
            return s;
        }

        /// <summary>A card: a slightly lighter box with rounded corners.</summary>
        public static VisualElement CardBox(Tone? edge = null)
        {
            var c = new VisualElement();
            bool look = edge != null && (edge.Value == Tone.warn || edge.Value == Tone.bad);
            c.style.backgroundColor = look ? Theme.ToneWash(edge.Value) : Card;
            Theme.Border(c, look ? Theme.ToneSoft(edge.Value) : Theme.Ink100);
            Round(c, Theme.RadiusMd);
            Pad(c, 9, 11);
            c.style.marginTop = 6;
            if (edge != null)
            {
                c.style.borderLeftWidth = 3;
                c.style.borderLeftColor = Theme.ToneFill(edge.Value);
            }
            return c;
        }

        /// <summary>A section: a small caps heading with an optional note on the right, and its body below.</summary>
        public static VisualElement Section(VisualElement parent, string title, string aside = null)
        {
            var wrap = new VisualElement();
            wrap.style.marginTop = 14;
            var head = Row();
            // primitives' .sectionHead: the heading in dark ink, a note on the right
            var t = T(title, Theme.FsMeta, Theme.Ink900, true, false);
            Kids(head, t, Spacer(), aside != null ? T(aside, Theme.FsCaption, Muted, false, false) : null);
            head.style.marginBottom = 4;
            wrap.Add(head);
            var body = new VisualElement();
            body.style.marginTop = 2;
            wrap.Add(body);
            parent.Add(wrap);
            return body;
        }

        /// <summary>A pill of text in a tone.</summary>
        public static Label Chip(string text, Tone tone)
        {
            // primitives' .chip: the tone's ink on its soft tint, a full pill
            var l = T(text, Theme.FsCaption, Theme.ToneInk(tone), false, false);
            Theme.Weight(l, 600);
            l.style.backgroundColor = Theme.ToneSoft(tone);
            Theme.Pill(l);
            Pad(l, 2, 8);
            l.style.flexShrink = 0;
            return l;
        }

        /// <summary>A thin progress bar (value 0..1).</summary>
        public static VisualElement Bar(double value, Tone tone, float width = -1, float height = 5)
        {
            var track = new VisualElement();
            track.style.height = height;
            if (width > 0) track.style.width = width;
            else track.style.flexGrow = 1;
            track.style.backgroundColor = Theme.Ink100;
            Round(track, height / 2);
            var fill = new VisualElement();
            fill.style.height = height;
            fill.style.width = new Length(Mathf.Clamp01((float)value) * 100, LengthUnit.Percent);
            fill.style.backgroundColor = Theme.ToneFill(tone);
            Round(fill, height / 2);
            track.Add(fill);
            return track;
        }

        public static Button Btn(string text, Action onClick, bool primary = false, bool enabled = true, string tooltip = null, int size = 12)
        {
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = text };
            b.style.fontSize = size;
            Theme.Weight(b, 600);
            // primitives' .btn-primary (blue, white text) and .btn-secondary (white, a light line, dark ink); off at half strength
            Color face = primary ? Blue : ButtonBg, edge = primary ? Blue : Theme.Ink200, ink = primary ? Color.white : Theme.Ink800;
            b.style.color = ink;
            b.style.backgroundColor = face;
            Theme.Border(b, edge);
            if (!enabled) b.style.opacity = 0.5f;
            Round(b, Theme.RadiusSm);
            Pad(b, 4, 10);
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (!b.enabledSelf) return;
                b.style.backgroundColor = primary ? Theme.Blue700 : Theme.Blue50;
                if (!primary)
                {
                    Theme.Border(b, Theme.Blue300);
                    b.style.color = Theme.Blue700;
                }
            });
            b.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                b.style.backgroundColor = face;
                Theme.Border(b, edge);
                b.style.color = ink;
            });
            b.style.marginLeft = 0;
            b.style.marginRight = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            b.SetEnabled(enabled);
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        /// <summary>A clickable box (a row in a list, a tile): highlighted under the pointer.</summary>
        public static VisualElement Clickable(VisualElement e, Action onClick, string tooltip = null)
        {
            if (onClick == null) return e;
            var bg = e.style.backgroundColor;
            e.RegisterCallback<PointerEnterEvent>(_ => e.style.backgroundColor = CardHover);
            e.RegisterCallback<PointerLeaveEvent>(_ => e.style.backgroundColor = bg);
            e.RegisterCallback<ClickEvent>(_ => onClick());
            if (!string.IsNullOrEmpty(tooltip)) e.tooltip = tooltip;
            return e;
        }

        /// <summary>A label and a value on one line.</summary>
        public static VisualElement Pair(VisualElement parent, string label, string value, Color? valueColor = null)
        {
            var r = Row();
            r.style.marginTop = 3;
            var a = T(label, Theme.FsMeta, Muted);
            Grow(a);
            var b = T(value, Theme.FsMeta, valueColor ?? Ink, false, false);
            Theme.Weight(b, 600);
            Kids(r, a, b);
            parent.Add(r);
            return r;
        }

        /// <summary>A number tile: label, big value with its unit, a line under it.</summary>
        public static VisualElement Tile(string label, string value, string unit, string sub, Tone? tone = null, Action onClick = null, string tooltip = null, double? bar = null, Tone barTone = Tone.info)
        {
            // Panel.module.css .tile: a pale card with a light line; a number that needs a look gets its tone's wash
            var t = new VisualElement();
            bool look = tone != null && (tone.Value == Tone.warn || tone.Value == Tone.bad);
            t.style.backgroundColor = look ? Theme.ToneWash(tone.Value) : Card;
            Theme.Border(t, look ? Theme.ToneSoft(tone.Value) : Theme.Ink100);
            Round(t, Theme.RadiusMd);
            Pad(t, 9, 11);
            t.style.width = new Length(48.5f, LengthUnit.Percent);
            t.style.marginTop = 6;
            t.Add(T(label, Theme.FsCaption, Muted, false, false));
            var v = Row(4, false);
            v.style.alignItems = Align.FlexEnd;
            var big = T(value, Theme.FsKpi, look ? Theme.ToneInk(tone.Value) : Ink, true, false);
            Kids(v, big, unit != null ? T(unit, Theme.FsCaption, Muted, false, false) : null);
            v.style.marginTop = 2;
            t.Add(v);
            if (bar != null)
            {
                var b = Bar(bar.Value, barTone, -1, 4);
                b.style.marginTop = 4;
                t.Add(b);
            }
            if (!string.IsNullOrEmpty(sub))
            {
                var s = T(sub, Theme.FsCaption, Faint);
                s.style.marginTop = 3;
                t.Add(s);
            }
            return Clickable(t, onClick, tooltip);
        }

        /// <summary>A wrapping grid of tiles.</summary>
        public static VisualElement Tiles()
        {
            var g = new VisualElement();
            g.style.flexDirection = FlexDirection.Row;
            g.style.flexWrap = Wrap.Wrap;
            g.style.justifyContent = Justify.SpaceBetween;
            return g;
        }

        /// <summary>A row of segment buttons (one chosen).</summary>
        public static VisualElement Segmented<T>(T value, (T id, string label)[] options, Action<T> pick)
        {
            // primitives' .segmented: a light track, the chosen segment raised in white
            var r = Row(2);
            r.style.backgroundColor = Theme.Ink100;
            Round(r, 9);
            Pad(r, 2, 2);
            foreach (var (id, label) in options)
            {
                var o = id;
                bool on = Equals(o, value);
                var b = new Button(() => pick(o)) { text = label };
                b.style.fontSize = Theme.FsMeta;
                Theme.Weight(b, 600);
                b.style.color = on ? Theme.Ink900 : Theme.Ink600;
                b.style.backgroundColor = on ? Theme.Paper : new Color(0, 0, 0, 0);
                Theme.Border(b, on ? Theme.Ink150 : new Color(0, 0, 0, 0));
                Round(b, Theme.RadiusSm);
                Pad(b, 3, 9);
                b.style.marginLeft = 0;
                b.style.marginRight = 0;
                b.style.marginTop = 0;
                b.style.marginBottom = 0;
                b.style.minHeight = 24;
                if (!on)
                {
                    b.RegisterCallback<PointerEnterEvent>(_ => b.style.color = Theme.Ink900);
                    b.RegisterCallback<PointerLeaveEvent>(_ => b.style.color = Theme.Ink600);
                }
                Grow(b);
                Kids(r, b);
            }
            return r;
        }

        public static string Pct(double share) => $"{Mathf.RoundToInt((float)(share * 100))}%";
    }
}
