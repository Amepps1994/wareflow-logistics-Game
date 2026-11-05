using System;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD's building blocks in UI Toolkit, made in code: text, rows, cards, sections, chips in a tone, progress bars,
    /// buttons and small tables, in the original HUD's dark panel look (ui/primitives).
    /// </summary>
    public static class Ui
    {
        public static readonly Color Panel = new Color(0.075f, 0.09f, 0.115f, 0.94f);
        public static readonly Color Card = new Color(1, 1, 1, 0.045f);
        public static readonly Color CardHover = new Color(1, 1, 1, 0.08f);
        public static readonly Color Line = new Color(1, 1, 1, 0.08f);
        public static readonly Color Ink = new Color(0.93f, 0.95f, 0.97f);
        public static readonly Color Muted = new Color(0.66f, 0.70f, 0.76f);
        public static readonly Color Faint = new Color(0.50f, 0.54f, 0.60f);
        public static readonly Color Blue = Palette.Hex("#2f5fd0");
        public static readonly Color ButtonBg = new Color(1, 1, 1, 0.09f);

        public static Color ToneColor(Tone t)
        {
            switch (t)
            {
                case Tone.good: return Palette.Hex("#34c37f");
                case Tone.info: return Palette.Hex("#5b9cf0");
                case Tone.warn: return Palette.Hex("#f0b429");
                case Tone.bad: return Palette.Hex("#f0646a");
                case Tone.accent: return Palette.Hex("#a78bfa");
                default: return Palette.Hex("#9aa4b2");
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
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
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
            c.style.backgroundColor = Card;
            Round(c, 6);
            Pad(c, 8, 10);
            c.style.marginTop = 6;
            if (edge != null)
            {
                c.style.borderLeftWidth = 3;
                c.style.borderLeftColor = ToneColor(edge.Value);
            }
            return c;
        }

        /// <summary>A section: a small caps heading with an optional note on the right, and its body below.</summary>
        public static VisualElement Section(VisualElement parent, string title, string aside = null)
        {
            var wrap = new VisualElement();
            wrap.style.marginTop = 14;
            var head = Row();
            var t = T(title.ToUpperInvariant(), 11, Muted, true, false);
            t.style.letterSpacing = 0.6f;
            Kids(head, t, Spacer(), aside != null ? T(aside, 11, Faint, false, false) : null);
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
            var c = ToneColor(tone);
            var l = T(text, 11, c, true, false);
            l.style.backgroundColor = new Color(c.r, c.g, c.b, 0.16f);
            Round(l, 9);
            Pad(l, 2, 7);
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
            track.style.backgroundColor = new Color(1, 1, 1, 0.08f);
            Round(track, height / 2);
            var fill = new VisualElement();
            fill.style.height = height;
            fill.style.width = new Length(Mathf.Clamp01((float)value) * 100, LengthUnit.Percent);
            fill.style.backgroundColor = ToneColor(tone);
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
            b.style.color = enabled ? Ink : Faint;
            b.style.backgroundColor = primary && enabled ? Blue : ButtonBg;
            b.style.borderTopWidth = 0;
            b.style.borderBottomWidth = 0;
            b.style.borderLeftWidth = 0;
            b.style.borderRightWidth = 0;
            Round(b, 4);
            Pad(b, 3, 9);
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
            var a = T(label, 12, Muted);
            Grow(a);
            var b = T(value, 12, valueColor ?? Ink, true, false);
            Kids(r, a, b);
            parent.Add(r);
            return r;
        }

        /// <summary>A number tile: label, big value with its unit, a line under it.</summary>
        public static VisualElement Tile(string label, string value, string unit, string sub, Tone? tone = null, Action onClick = null, string tooltip = null, double? bar = null, Tone barTone = Tone.info)
        {
            var t = new VisualElement();
            t.style.backgroundColor = Card;
            Round(t, 6);
            Pad(t, 8, 10);
            t.style.width = new Length(48.5f, LengthUnit.Percent);
            t.style.marginTop = 6;
            if (tone != null)
            {
                t.style.borderLeftWidth = 3;
                t.style.borderLeftColor = ToneColor(tone.Value);
            }
            t.Add(T(label, 11, Muted, false, false));
            var v = Row(4, false);
            v.style.alignItems = Align.FlexEnd;
            Kids(v, T(value, 20, Ink, true, false), unit != null ? T(unit, 11, Muted, false, false) : null);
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
                var s = T(sub, 11, Faint);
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
            var r = Row(2);
            r.style.backgroundColor = new Color(1, 1, 1, 0.05f);
            Round(r, 6);
            Pad(r, 2, 2);
            foreach (var (id, label) in options)
            {
                var o = id;
                var b = Btn(label, () => pick(o), Equals(o, value));
                Grow(b);
                Kids(r, b);
            }
            return r;
        }

        public static string Pct(double share) => $"{Mathf.RoundToInt((float)(share * 100))}%";
    }
}
