using System;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The pieces the Overview, Stock, Contracts, Staff, Upgrades and Dock schedule pages (HudPages, HudPages2) draw in
    /// the original HUD's light look: the small buttons in their four variants (primitives' .btn-sm with .btn-primary,
    /// .btn-secondary, .btn-ghost and .btn-danger), links, the toggle, list rows with a hairline between them, tags, pips,
    /// steppers, the schedule's move buttons and coloured runs of rich text. Colours, sizes and weights come from Theme.
    /// </summary>
    internal static class StylePa
    {
        public enum Kind
        {
            Primary,
            Secondary,
            Ghost,
            Danger,
        }

        static readonly Color Clear = new Color(0, 0, 0, 0);

        /// <summary>.btn-danger's line (primitives.module.css: #f3c4bf).</summary>
        static readonly Color DangerLine = Palette.Hex("#f3c4bf");

        /// <summary>The cash card's gradient (Panel.module.css .money: #f3f6ff to #e9efff) as one colour, its middle.</summary>
        public static readonly Color MoneyWash = Palette.Hex("#eef2ff");

        /// <summary>The vest swatch's reflective band (StaffPanel.module.css .vestDot: white at 55 % over the vest's colour).</summary>
        public static readonly Color VestBand = new Color(1, 1, 1, 0.55f);

        /// <summary>The vest swatch's outline (StaffPanel.module.css .vestDot: ink at 18 %).</summary>
        public static readonly Color VestRing = new Color(20 / 255f, 32 / 255f, 59 / 255f, 0.18f);

        /// <summary>The attention cards' Fix button face (Panel.module.css .alertFix: white at 85 % over the card's tint).</summary>
        public static readonly Color FixFace = new Color(1, 1, 1, 0.85f);

        /// <summary>A list row's mark, so the next row knows to draw the hairline above itself.</summary>
        const string RowClass = "pa-row";

        // ---- text ---------------------------------------------------------------------------------------------------

        /// <summary>A tone's text colour where neutral and accent read as blue (ContractsPanel.module.css .text-*).</summary>
        public static Color TextInk(Tone t) => t == Tone.neutral || t == Tone.accent ? Theme.Blue700 : Theme.ToneInk(t);

        public static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

        /// <summary>A run of rich text in a colour.</summary>
        public static string Col(string text, Color c) => $"<color={Hex(c)}>{text}</color>";

        /// <summary>A run of rich text in a tone's text colour.</summary>
        public static string Toned(string text, Tone t) => Col(text, TextInk(t));

        /// <summary>A bold run in a colour (the original's &lt;b&gt; inside a line of quieter text).</summary>
        public static string Strong(string text, Color c) => $"<color={Hex(c)}><b>{text}</b></color>";

        /// <summary>A label at a size, colour and Barlow weight.</summary>
        public static Label Text(string text, int size, Color color, int weight = 400, bool wrap = true)
        {
            var l = Ui.T(text, size, color, false, wrap);
            Theme.Weight(l, weight);
            return l;
        }

        /// <summary>A line that ends in an ellipsis rather than wrapping.</summary>
        public static T Ellipsis<T>(T e) where T : VisualElement
        {
            e.style.whiteSpace = WhiteSpace.NoWrap;
            e.style.overflow = Overflow.Hidden;
            e.style.textOverflow = TextOverflow.Ellipsis;
            return e;
        }

        /// <summary>Each word's first letter in upper case (CSS text-transform: capitalize).</summary>
        public static string Capitalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var a = s.ToCharArray();
            for (int i = 0; i < a.Length; i++)
                if (char.IsLetter(a[i]) && (i == 0 || a[i - 1] == ' ' || a[i - 1] == '-')) a[i] = char.ToUpperInvariant(a[i]);
            return new string(a);
        }

        // ---- buttons ------------------------------------------------------------------------------------------------

        /// <summary>
        /// A small button (primitives' .btn-sm: 26 px tall, 9 px each side, 13 px semibold, a 6 px radius) in a variant:
        /// primary blue with white text, secondary white with a light line, ghost with no face until the pointer is on it,
        /// danger white with a red line. Off at half strength.
        /// </summary>
        public static Button Btn(string text, Action onClick, Kind kind = Kind.Secondary, bool enabled = true, string tooltip = null)
        {
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = text };
            b.style.fontSize = Theme.FsMeta;
            Theme.Weight(b, 600);
            b.style.height = 26;
            b.style.minHeight = 26;
            b.style.paddingTop = 0;
            b.style.paddingBottom = 0;
            b.style.paddingLeft = 9;
            b.style.paddingRight = 9;
            b.style.marginLeft = 0;
            b.style.marginRight = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            b.style.whiteSpace = WhiteSpace.NoWrap;
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            Ui.Round(b, 6);
            Look(b, kind, false);
            if (!enabled) b.style.opacity = 0.5f;
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (b.enabledSelf) Look(b, kind, true);
            });
            b.RegisterCallback<PointerLeaveEvent>(_ => Look(b, kind, false));
            b.SetEnabled(enabled);
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        static void Look(Button b, Kind kind, bool hover)
        {
            Color face, edge, ink;
            switch (kind)
            {
                case Kind.Primary:
                    face = hover ? Theme.Blue700 : Theme.Blue600;
                    edge = face;
                    ink = Theme.Paper;
                    break;
                case Kind.Ghost:
                    face = hover ? Theme.Ink100 : Clear;
                    edge = Clear;
                    ink = hover ? Theme.Ink900 : Theme.Ink600;
                    break;
                case Kind.Danger:
                    face = hover ? Theme.Red100 : Theme.Paper;
                    edge = DangerLine;
                    ink = Theme.Red700;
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
        }

        /// <summary>A row of buttons that wraps, `gap` apart (ContractsPanel's .loadActions, the card feet's .buttons).</summary>
        public static VisualElement Buttons(VisualElement parent, float top = 0)
        {
            var a = new VisualElement();
            a.style.flexDirection = FlexDirection.Row;
            a.style.flexWrap = Wrap.Wrap;
            a.style.alignItems = Align.Center;
            a.style.marginTop = top;
            parent?.Add(a);
            return a;
        }

        /// <summary>Add a button to a row of buttons, 6 px from the one before and from the line above.</summary>
        public static Button AddTo(VisualElement row, Button b, float gap = 6)
        {
            if (row.childCount > 0) b.style.marginLeft = gap;
            row.Add(b);
            return b;
        }

        /// <summary>
        /// A link (Panel.module.css .link: bold blue, no face, underlined under the pointer), or one always underlined
        /// (ContractsPanel's .moreLimits).
        /// </summary>
        public static Button Link(string text, Action onClick, string tooltip = null, int size = Theme.FsMeta, int weight = 700, Color? color = null, bool underline = false)
        {
            string plain = text ?? "";
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = underline ? $"<u>{plain}</u>" : plain };
            b.style.fontSize = size;
            Theme.Weight(b, weight);
            b.style.color = color ?? Theme.Blue600;
            b.style.backgroundColor = Clear;
            Theme.Border(b, Clear, 0);
            b.style.paddingTop = 2;
            b.style.paddingBottom = 2;
            b.style.paddingLeft = 0;
            b.style.paddingRight = 0;
            b.style.marginLeft = 0;
            b.style.marginRight = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            b.style.alignSelf = Align.FlexStart;
            b.style.whiteSpace = WhiteSpace.NoWrap;
            b.RegisterCallback<PointerEnterEvent>(_ => b.text = $"<u>{plain}</u>");
            b.RegisterCallback<PointerLeaveEvent>(_ => b.text = underline ? $"<u>{plain}</u>" : plain);
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        /// <summary>
        /// The toggle (primitives' .toggle: a 36 × 24 pill, light with a darker outline when off, blue when on, a white knob
        /// that moves to the side that is on).
        /// </summary>
        public static Button Switch(bool on, Action toggle, string tooltip = null)
        {
            var b = new Button(() =>
            {
                if (toggle != null) toggle();
            }) { text = "" };
            b.style.width = 36;
            b.style.height = 24;
            b.style.minHeight = 24;
            b.style.paddingTop = 0;
            b.style.paddingBottom = 0;
            b.style.paddingLeft = 0;
            b.style.paddingRight = 0;
            b.style.marginLeft = 0;
            b.style.marginRight = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            b.style.backgroundColor = on ? Theme.Blue600 : Theme.Ink200;
            // the outline gives the off track its 3:1 edge; on, it is the track's own blue
            Theme.Border(b, on ? Theme.Blue600 : Theme.Ink400, 1.5f);
            Ui.Round(b, 12);
            var knob = new VisualElement { pickingMode = PickingMode.Ignore };
            knob.style.position = Position.Absolute;
            knob.style.top = 0.5f;
            knob.style.left = on ? 12.5f : 0.5f;
            knob.style.width = 20;
            knob.style.height = 20;
            knob.style.backgroundColor = Theme.Paper;
            Ui.Round(knob, 10);
            b.Add(knob);
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        /// <summary>
        /// A stepper's − or + (StaffPanel.module.css .stepper button: 24 px square, white, a light line, dark ink; blue under
        /// the pointer; faint when it cannot go further).
        /// </summary>
        public static Button StepBtn(string glyph, Action onClick, bool enabled)
        {
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = glyph };
            b.style.width = 24;
            b.style.height = 24;
            b.style.minHeight = 24;
            b.style.paddingTop = 0;
            b.style.paddingBottom = 0;
            b.style.paddingLeft = 0;
            b.style.paddingRight = 0;
            b.style.marginLeft = 0;
            b.style.marginRight = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            b.style.fontSize = Theme.FsBody;
            Theme.Weight(b, 600);
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.style.backgroundColor = Theme.Paper;
            b.style.color = Theme.Ink700;
            Theme.Border(b, Theme.Ink200);
            Ui.Round(b, 6);
            if (!enabled) b.style.opacity = 0.35f;
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (!b.enabledSelf) return;
                // .stepper button:hover names --blue-400, which the tokens lack: the line takes the text's blue
                Theme.Border(b, Theme.Blue700);
                b.style.color = Theme.Blue700;
            });
            b.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                Theme.Border(b, Theme.Ink200);
                b.style.color = Theme.Ink700;
            });
            b.SetEnabled(enabled);
            return b;
        }

        /// <summary>
        /// A rebooking button on the Dock schedule (SchedulePanel.module.css .move: white, a pale blue line, bold blue
        /// figures; a move the game would refuse greyed, dashed in the original and struck through; Undo in ink).
        /// </summary>
        public static Button MoveBtn(string label, Action onClick, bool ok, string tooltip, bool undo = false)
        {
            string plain = label ?? "";
            var b = new Button(() =>
            {
                if (onClick != null) onClick();
            }) { text = ok ? plain : $"<s>{plain}</s>" };
            b.style.minWidth = 44;
            b.style.minHeight = 28;
            b.style.paddingTop = 3;
            b.style.paddingBottom = 3;
            b.style.paddingLeft = 8;
            b.style.paddingRight = 8;
            b.style.marginLeft = 0;
            b.style.marginRight = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            b.style.flexShrink = 0;
            b.style.fontSize = Theme.FsCaption;
            Theme.Weight(b, 700);
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.style.whiteSpace = WhiteSpace.NoWrap;
            Ui.Round(b, Theme.RadiusSm);
            // a refused move is told by its look, not by fading (dashed lines do not exist here: the grey face and the strike do it)
            Color face = ok ? Theme.Paper : Theme.Ink50;
            Color edge = !ok || undo ? Theme.Ink200 : Theme.Blue200;
            b.style.backgroundColor = face;
            Theme.Border(b, edge);
            b.style.color = !ok ? Theme.Ink400 : undo ? Theme.Ink700 : Theme.Blue700;
            b.style.opacity = 1;
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (b.enabledSelf && ok) b.style.backgroundColor = Theme.Blue50;
            });
            b.RegisterCallback<PointerLeaveEvent>(_ => b.style.backgroundColor = face);
            b.SetEnabled(ok);
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        // ---- boxes --------------------------------------------------------------------------------------------------

        /// <summary>A box's padding, separately on each side.</summary>
        public static void Pad(VisualElement e, float top, float right, float bottom, float left)
        {
            e.style.paddingTop = top;
            e.style.paddingRight = right;
            e.style.paddingBottom = bottom;
            e.style.paddingLeft = left;
        }

        /// <summary>A card: a face, a 1 px line, a radius and its padding.</summary>
        public static VisualElement Box(Color face, Color edge, float radius = Theme.RadiusMd)
        {
            var b = new VisualElement();
            b.style.backgroundColor = face;
            Theme.Border(b, edge);
            Ui.Round(b, radius);
            return b;
        }

        /// <summary>
        /// A row of a list (Panel.module.css .row, FleetSection .row): 6 px in from the panel's edge and as far out, a
        /// hairline above every row but the first, the chosen one in pale blue with a blue line round it.
        /// `square`: the rows after the first lose their radius (Panel's .row + .row).
        /// </summary>
        public static void ListRow(VisualElement r, VisualElement parent, float minHeight, bool on = false, bool square = true)
        {
            bool first = FirstRow(parent);
            r.AddToClassList(RowClass);
            r.style.minHeight = minHeight;
            Ui.Pad(r, 4, 6);
            r.style.marginLeft = -6;
            r.style.marginRight = -6;
            Ui.Round(r, square && !first ? 0 : 8);
            Theme.Border(r, Clear);
            if (!first) r.style.borderTopColor = Theme.Ink100;
            if (on)
            {
                r.style.backgroundColor = Theme.Blue50;
                Theme.Border(r, Theme.Blue200);
                Ui.Round(r, 8);
            }
        }

        /// <summary>Would a row added to `parent` now be the first of its list (nothing, or something other than a row, before it)?</summary>
        public static bool FirstRow(VisualElement parent) => !(parent != null && parent.childCount > 0 && parent[parent.childCount - 1].ClassListContains(RowClass));

        /// <summary>A box that does something when clicked, its face (and line) changing under the pointer.</summary>
        public static T Click<T>(T e, Action onClick, string tooltip, Color hoverFace, Color? hoverEdge = null) where T : VisualElement
        {
            if (!string.IsNullOrEmpty(tooltip)) e.tooltip = tooltip;
            if (onClick == null) return e;
            var face = e.style.backgroundColor;
            StyleColor t = e.style.borderTopColor, r = e.style.borderRightColor, b = e.style.borderBottomColor, l = e.style.borderLeftColor;
            e.RegisterCallback<PointerEnterEvent>(_ =>
            {
                e.style.backgroundColor = hoverFace;
                if (hoverEdge != null)
                    e.style.borderTopColor = e.style.borderRightColor = e.style.borderBottomColor = e.style.borderLeftColor = hoverEdge.Value;
            });
            e.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                e.style.backgroundColor = face;
                e.style.borderTopColor = t;
                e.style.borderRightColor = r;
                e.style.borderBottomColor = b;
                e.style.borderLeftColor = l;
            });
            e.RegisterCallback<ClickEvent>(_ => onClick());
            return e;
        }

        /// <summary>A colour a shade darker (the attention cards' brightness(0.97) under the pointer).</summary>
        public static Color Dim(Color c, float k = 0.97f) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        /// <summary>A pill of bold small text on a tint (StaffPanel's .trait and .agency, SchedulePanel's .rushTag).</summary>
        public static Label Tag(string text, Color face, Color ink, int size = Theme.FsXs, float padX = 6)
        {
            var l = Text(text, size, ink, 700, false);
            l.style.backgroundColor = face;
            Ui.Round(l, 999);
            l.style.paddingTop = 1;
            l.style.paddingBottom = 1;
            l.style.paddingLeft = padX;
            l.style.paddingRight = padX;
            l.style.flexShrink = 0;
            return l;
        }

        /// <summary>Level pips: `on` of `count` filled, the rest in the empty ink (Panel's .pip, StaffPanel's .pip).</summary>
        public static VisualElement Pips(int count, int on, Color fill, float w, float h, float gap, string tip = null)
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            r.style.flexShrink = 0;
            for (int i = 0; i < count; i++)
            {
                var p = new VisualElement();
                p.style.width = w;
                p.style.height = h;
                if (i > 0) p.style.marginLeft = gap;
                Ui.Round(p, h / 2 + 0.5f);
                p.style.backgroundColor = i < on ? fill : Theme.Ink150;
                r.Add(p);
            }
            if (tip != null) r.tooltip = tip;
            return r;
        }

        /// <summary>A small coloured disc or swatch.</summary>
        public static VisualElement Dot(Color c, float size)
        {
            var d = new VisualElement { pickingMode = PickingMode.Ignore };
            d.style.width = size;
            d.style.height = size;
            d.style.flexShrink = 0;
            d.style.backgroundColor = c;
            Ui.Round(d, size / 2);
            return d;
        }

        /// <summary>The change in a headline number as a pill (Panel.module.css .deltaUp, .deltaDown).</summary>
        public static Label Delta(string text, bool up)
        {
            var l = Text(text, Theme.FsCaption, up ? Theme.Green700 : Theme.Red700, 600, false);
            l.style.backgroundColor = up ? Theme.Green100 : Theme.Red100;
            Ui.Round(l, 999);
            l.style.paddingLeft = 5;
            l.style.paddingRight = 5;
            return l;
        }
    }
}
