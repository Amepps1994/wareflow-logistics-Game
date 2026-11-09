using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The Overview's and the Performance page's sections that the first port left out (the original
    /// DailyTargetSection, PeakSection, TrafficSection, DelaySection, DaysChart, TrackingSection and PerformancePanel's
    /// Operations, Finances, Site office, Recent transactions and Previous days), in their words and with their rules: the
    /// figures come from Sim/UiModel and Sim/Config as the TypeScript game's do. Also the traffic heat map's switch (the
    /// floor patches are WorldHeatmap) and its floor labels, the small charts (sparklines, the days chart, the stacked bar
    /// of lost time) and the icons these sections carry, drawn with UI Toolkit's vector painter.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>The traffic heat map is on (the original ui.heatmap); WorldView reads it.</summary>
        bool heatmap;
        /// <summary>The traffic zone whose cause is open under its row, if any.</summary>
        string trafficOpen;
        /// <summary>The shipment the player picked for the tracker (it stays there once it finishes), or null.</summary>
        string trackPickedId;
        /// <summary>The days chart's column under the pointer (-1: none).</summary>
        int daysHover = -1;

        public bool HeatmapOn => heatmap;

        // -------------------------------------------------------------------------------------------------------------
        // Colours of the original's tokens (styles/tokens.css) that the sections use (the tokens themselves are in Theme)

        static Color Blue600 => Theme.Blue600;
        static Color Blue500 => Theme.Blue500;
        static Color Blue300 => Theme.Blue300;
        static Color Amber500 => Theme.Amber500;
        static Color Violet500 => Theme.Violet500;
        static Color Red500 => Theme.Red500;
        static Color Green500 => Theme.Green500;
        static Color Ink600 => Theme.Ink600;
        static Color Ink300 => Theme.Ink300;

        static Color Alpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

        /// <summary>Text in a colour inside a rich-text label.</summary>
        static string Col(string text, Color c) => $"<color=#{Hex(c)}>{text}</color>";

        static void Border(VisualElement e, float w, Color c)
        {
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = w;
            e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = c;
        }

        /// <summary>A section whose heading carries an element on its right (a link, a count) instead of plain text.</summary>
        static VisualElement SectionWith(VisualElement parent, string title, VisualElement aside)
        {
            var body = Ui.Section(parent, title);
            if (aside != null && body.parent != null && body.parent.childCount > 0) body.parent[0].Add(aside);
            return body;
        }

        /// <summary>Stop a click on a button inside a clickable box from also clicking the box.</summary>
        static T Own<T>(T e) where T : VisualElement
        {
            e.RegisterCallback<ClickEvent>(ev => ev.StopPropagation());
            return e;
        }

        /// <summary>A button with an icon before its text (a button measures its own text only while it has no children).</summary>
        static Button IconBtn(string icon, string text, Action onClick, bool primary = false, bool enabled = true, string tooltip = null)
        {
            // primitives' .btn-sm with an icon: 26 px tall, 9 px each side; the icon and the label in the button's ink, white
            // on the primary blue, dark ink on the white secondary that turns blue under the pointer (off: half strength)
            var b = Ui.Btn("", onClick, primary, enabled, tooltip, Theme.FsMeta);
            b.style.minHeight = 26;
            Ui.Pad(b, 0, 9);
            Ui.Round(b, 6);
            Color rest = primary ? Theme.Paper : Theme.Ink800, hover = primary ? Theme.Paper : Theme.Blue700;
            var ink = rest;
            var r = Ui.Row(6);
            r.pickingMode = PickingMode.Ignore;
            var t = StylePb.Text(text, Theme.FsMeta, rest, 600, false);
            t.pickingMode = PickingMode.Ignore;
            var ic = PbIcon(icon, 14, () => ink);
            Ui.Kids(r, ic, t);
            b.Add(r);
            b.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (!b.enabledSelf) return;
                ink = hover;
                t.style.color = hover;
                ic.MarkDirtyRepaint();
            });
            b.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                ink = rest;
                t.style.color = rest;
                ic.MarkDirtyRepaint();
            });
            return b;
        }

        /// <summary>A label and a value on one line (the original's ledger-style Row).</summary>
        static VisualElement KvRow(VisualElement parent, string label, string value, Color? color = null, bool bold = false, bool boldValue = false)
        {
            // PerformancePanel's Row (Panel.module.css .ledgerRow): 13 px, 5 px above and below, an ink-100 rule between
            // rows; the label in ink-700, a signed figure in bold green or red, a plain one in ink
            var r = Ui.Row(8, false);
            r.style.paddingTop = 5;
            r.style.paddingBottom = 5;
            StylePb.RuleAbove(r, parent);
            var a = Ui.T(label, Theme.FsMeta, Theme.Ink700, bold);
            var v = Ui.T(value, Theme.FsMeta, color ?? Theme.Ink900, color != null || bold || boldValue, false);
            Ui.Kids(r, Ui.Grow(a), v);
            parent.Add(r);
            return r;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Numbers that ease to their new value and flash the way they went (the original AnimatedNumber)

        sealed class Eased
        {
            public double from, to, shown;
            public float start = -10, flashUntil = -10;
            public int dir;
        }

        readonly Dictionary<string, Eased> eased = new Dictionary<string, Eased>();

        /// <summary>
        /// A number that counts to its new value over 0.65 s and, unless `flash` is off, shows green or red for 0.9 s. With
        /// Reduced motion it shows the new value at once, the colour still saying which way it went (the original's).
        /// </summary>
        Label AnimatedNumber(string key, double value, Func<double, string> format, int size = 20, bool flash = true)
        {
            if (!eased.TryGetValue(key, out var a))
            {
                a = new Eased { from = value, to = value, shown = value };
                eased[key] = a;
            }
            if (value != a.to)
            {
                a.from = a.shown;
                a.to = value;
                a.start = Time.unscaledTime;
                if (flash)
                {
                    a.dir = value > a.shown ? 1 : -1;
                    a.flashUntil = Time.unscaledTime + 0.9f;
                }
            }
            // the tiles' and the cash's figures are Barlow ExtraBold in ink; the flash is primitives' .numUp and .numDown
            var l = Ui.T(format(a.shown), size, Theme.Ink900, false, false);
            Theme.Weight(l, 800);
            void Tick()
            {
                float k = GameSettings.Calm ? 1 : Mathf.Clamp01((Time.unscaledTime - a.start) / 0.65f);
                double e = 1 - Math.Pow(1 - k, 3);
                a.shown = k >= 1 ? a.to : a.from + (a.to - a.from) * e;
                l.text = format(a.shown);
                l.style.color = Time.unscaledTime < a.flashUntil ? (a.dir > 0 ? Theme.Green700 : Theme.Red700) : Theme.Ink900;
            }
            Tick();
            l.schedule.Execute(Tick).Every(16).Until(() => Time.unscaledTime > a.start + 0.7f && Time.unscaledTime > a.flashUntil + 0.05f);
            return l;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Icons (lucide's, as the original HUD draws them), stroked on a 24-unit grid

        /// <summary>An icon in a colour, `size` pixels square.</summary>
        static VisualElement Icon(string name, float size, Color color, float stroke = 2f) => PbIcon(name, size, () => color, stroke);

        /// <summary>An icon whose colour is read each time it is drawn (a button's icon that follows its ink under the
        /// pointer: call MarkDirtyRepaint when the colour changes).</summary>
        static VisualElement PbIcon(string name, float size, Func<Color> color, float stroke = 2f)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.width = size;
            e.style.height = size;
            e.style.flexShrink = 0;
            e.generateVisualContent += mgc =>
            {
                float k = e.contentRect.width / 24f;
                if (!(k > 0)) return;
                var p = mgc.painter2D;
                p.strokeColor = color();
                p.lineWidth = stroke * k;
                p.lineCap = LineCap.Round;
                p.lineJoin = LineJoin.Round;
                p.BeginPath();
                Glyph(name, p, k);
                p.Stroke();
            };
            return e;
        }

        static void Glyph(string name, Painter2D p, float k)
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
            void Dot(float x, float y) => Circle(x, y, 0.3f);
            void Rect(float x0, float y0, float x1, float y1, float r)
            {
                p.MoveTo(P(x0 + r, y0));
                p.ArcTo(P(x1, y0), P(x1, y1), r * k);
                p.ArcTo(P(x1, y1), P(x0, y1), r * k);
                p.ArcTo(P(x0, y1), P(x0, y0), r * k);
                p.ArcTo(P(x0, y0), P(x1, y0), r * k);
                p.ClosePath();
            }
            void Clipboard()
            {
                L(16, 4, 18, 4, 20, 6, 20, 20, 18, 22, 6, 22, 4, 20, 4, 6, 6, 4, 8, 4);
                Rect(8, 2, 16, 6, 1);
            }
            void Box()
            {
                L(21, 7, 12, 2, 3, 7, 3, 17, 12, 22);
                L(3, 7, 12, 12, 21, 7);
                L(12, 12, 12, 22);
            }
            switch (name)
            {
                case "circle-alert":
                    Circle(12, 12, 10);
                    L(12, 8, 12, 12);
                    Dot(12, 16);
                    break;
                case "triangle-alert":
                    Closed(12, 3, 21.5f, 19.5f, 2.5f, 19.5f);
                    L(12, 9, 12, 13);
                    Dot(12, 16.5f);
                    break;
                case "info":
                    Circle(12, 12, 10);
                    L(12, 16, 12, 12);
                    Dot(12, 8);
                    break;
                case "warehouse":
                    L(2, 21, 2, 8.4f, 12, 3.4f, 22, 8.4f, 22, 21);
                    L(6, 21, 6, 10, 18, 10, 18, 21);
                    L(6, 14, 18, 14);
                    L(6, 18, 18, 18);
                    break;
                case "calendar-clock":
                    L(21, 8, 21, 6, 19, 4, 5, 4, 3, 6, 3, 20, 5, 22, 8.5f, 22);
                    L(16, 2, 16, 6);
                    L(8, 2, 8, 6);
                    L(3, 10, 8, 10);
                    Circle(16, 16, 6);
                    L(16, 14, 16, 16.3f, 17.5f, 17.5f);
                    break;
                case "flame":
                    p.MoveTo(P(12, 2));
                    p.BezierCurveTo(P(12.5f, 6), P(19, 9), P(19, 14.5f));
                    p.Arc(P(12, 14.5f), 7 * k, Angle.Degrees(0), Angle.Degrees(180));
                    p.BezierCurveTo(P(5, 11.8f), P(6.6f, 9.8f), P(8.3f, 8.6f));
                    p.BezierCurveTo(P(8.3f, 11), P(9.4f, 12.6f), P(11, 12.6f));
                    p.BezierCurveTo(P(10, 9), P(10.5f, 5), P(12, 2));
                    p.ClosePath();
                    break;
                case "gift":
                    Rect(3, 8, 21, 12, 1);
                    L(5, 12, 5, 21, 19, 21, 19, 12);
                    L(12, 8, 12, 21);
                    p.MoveTo(P(12, 8));
                    p.BezierCurveTo(P(10, 3.5f), P(6, 4), P(7.5f, 8));
                    p.MoveTo(P(12, 8));
                    p.BezierCurveTo(P(14, 3.5f), P(18, 4), P(16.5f, 8));
                    break;
                case "truck":
                    L(5, 18, 3, 18, 2, 17, 2, 6, 4, 4, 12, 4, 14, 6, 14, 18);
                    L(9, 18, 15, 18);
                    L(14, 8, 17.5f, 8, 22, 13.5f, 22, 17, 21, 18, 19, 18);
                    Circle(17, 18, 2);
                    Circle(7, 18, 2);
                    break;
                case "tractor":
                    Circle(7, 15, 5);
                    Circle(18, 18, 2);
                    L(4, 11, 4, 4);
                    L(3, 4, 12, 4, 13, 11.2f);
                    L(8, 10.1f, 8, 4);
                    L(10, 11, 21, 12, 22, 13, 21.3f, 17, 20, 18);
                    L(16, 18, 11, 18);
                    L(18, 5, 17, 6, 17, 11.6f);
                    break;
                case "arrow-down-to-line":
                    L(12, 17, 12, 3);
                    L(6, 11, 12, 17, 18, 11);
                    L(19, 21, 5, 21);
                    break;
                case "arrow-up-from-line":
                    L(18, 9, 12, 3, 6, 9);
                    L(12, 3, 12, 17);
                    L(5, 21, 19, 21);
                    break;
                case "clipboard-list":
                    Clipboard();
                    L(12, 11, 16, 11);
                    L(12, 16, 16, 16);
                    Dot(8, 11);
                    Dot(8, 16);
                    break;
                case "clipboard-check":
                    Clipboard();
                    L(9, 14, 11, 16, 15, 12);
                    break;
                case "navigation":
                    Closed(3, 11, 22, 2, 13, 21, 11, 13);
                    break;
                case "map-pin":
                    p.MoveTo(P(4, 10));
                    p.Arc(P(12, 10), 8 * k, Angle.Degrees(180), Angle.Degrees(360));
                    p.BezierCurveTo(P(20, 15), P(14, 20.5f), P(12, 22));
                    p.BezierCurveTo(P(10, 20.5f), P(4, 15), P(4, 10));
                    p.ClosePath();
                    Circle(12, 10, 3);
                    break;
                case "package":
                    Box();
                    L(21, 7, 21, 17, 12, 22);
                    L(7.5f, 4.5f, 16.5f, 9.5f);
                    break;
                case "package-check":
                    Box();
                    L(21, 7, 21, 11);
                    L(15.5f, 18, 17.5f, 20, 21.5f, 16);
                    break;
                case "boxes":
                    Rect(2.5f, 13, 10.5f, 21, 1);
                    Rect(13.5f, 13, 21.5f, 21, 1);
                    Rect(8, 3, 16, 11, 1);
                    break;
                case "forklift":
                    L(12, 12, 5, 12, 3, 14, 3, 19);
                    Circle(13, 19, 2);
                    Circle(5, 19, 2);
                    L(8, 19, 11, 19);
                    L(16, 2, 16, 19, 22, 19);
                    L(6, 12, 6, 7, 8, 5, 11, 5, 16, 10);
                    break;
                case "minus":
                    L(5, 12, 19, 12);
                    break;
                case "plus":
                    L(5, 12, 19, 12);
                    L(12, 5, 12, 19);
                    break;
                case "chevron-left":
                    L(15, 18, 9, 12, 15, 6);
                    break;
                case "chevron-right":
                    L(9, 18, 15, 12, 9, 6);
                    break;
                default: // circle-check
                    Circle(12, 12, 10);
                    L(9, 12, 11, 14, 15, 10);
                    break;
            }
        }

        /// <summary>A rounded square with an icon in a tone (the original IconTile).</summary>
        static VisualElement IconTile(string icon, Tone tone, float size = 44, float iconSize = 22)
        {
            // primitives' .tile-*: the tone's pale gradient (its middle shade) with the icon in the tone's own colour; the
            // large tile's 11 px corners, the middle one's 9, the small one's 7
            var t = new VisualElement { pickingMode = PickingMode.Ignore };
            t.style.width = size;
            t.style.height = size;
            t.style.flexShrink = 0;
            t.style.alignItems = Align.Center;
            t.style.justifyContent = Justify.Center;
            t.style.backgroundColor = StylePb.TileBg(tone);
            Ui.Round(t, size >= 40 ? 11 : size >= 30 ? 9 : 7);
            t.Add(Icon(icon, iconSize, StylePb.TileInk(tone)));
            return t;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Small charts

        /// <summary>A trend line over the last samples, with the area under it and a dot on the latest (the original Sparkline).</summary>
        static VisualElement Sparkline(List<double> values, Tone tone, float width, float height, bool fill = true)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.width = width;
            e.style.height = height;
            e.style.flexShrink = 0;
            if (values == null || values.Count < 2) return e;
            // primitives' .spark-*: the line 1.8 px, the area under it at 12 %, the dot on the latest
            var c = StylePb.Spark(tone);
            double min = double.MaxValue, max = double.MinValue;
            foreach (var v in values)
            {
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
            double span = max - min;
            if (span == 0) span = 1;
            var pts = new Vector2[values.Count];
            for (int i = 0; i < values.Count; i++) pts[i] = new Vector2((float)i / (values.Count - 1) * width, (float)(height - 3 - (values[i] - min) / span * (height - 6)));
            e.generateVisualContent += mgc =>
            {
                var p = mgc.painter2D;
                if (fill)
                {
                    p.fillColor = Alpha(c, 0.12f);
                    p.BeginPath();
                    p.MoveTo(pts[0]);
                    for (int i = 1; i < pts.Length; i++) p.LineTo(pts[i]);
                    p.LineTo(new Vector2(width, height));
                    p.LineTo(new Vector2(0, height));
                    p.ClosePath();
                    p.Fill();
                }
                p.strokeColor = c;
                p.lineWidth = 1.8f;
                p.lineJoin = LineJoin.Round;
                p.lineCap = LineCap.Round;
                p.BeginPath();
                p.MoveTo(pts[0]);
                for (int i = 1; i < pts.Length; i++) p.LineTo(pts[i]);
                p.Stroke();
                p.fillColor = c;
                p.BeginPath();
                var last = pts[pts.Length - 1];
                p.Arc(last, 2.4f, Angle.Degrees(0), Angle.Degrees(360));
                p.Fill();
            };
            return e;
        }

        /// <summary>The last 30 metric samples' values (the original's `metrics.series.slice(-30)`).</summary>
        static List<double> Last30(List<MetricSample> series, Func<MetricSample, double> f)
        {
            var o = new List<double>();
            for (int i = Math.Max(0, series.Count - 30); i < series.Count; i++) o.Add(f(series[i]));
            return o;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Overview: the peak season (PeakSection) and the day's target (DailyTargetSection)

        /// <summary>A tinted block with a coloured edge, as the original's day target and peak cards (`line`: the tone's
        /// -100 shade round the other three sides).</summary>
        static VisualElement TintBlock(Color edge, Color? line = null)
        {
            // PeakSection / DailyTargetSection .peak, .daily: ink-50, a 1 px line in the tone's pale shade, a 4 px edge
            var b = new VisualElement();
            b.style.marginTop = 14;
            b.style.backgroundColor = Theme.Ink50;
            Ui.Round(b, Theme.RadiusMd);
            b.style.paddingTop = 9;
            b.style.paddingBottom = 10;
            b.style.paddingLeft = 11;
            b.style.paddingRight = 11;
            Border(b, 1, line ?? Alpha(edge, 0.25f));
            b.style.borderLeftWidth = 4;
            b.style.borderLeftColor = edge;
            return b;
        }

        /// <summary>The block's 22 px badge: the icon in the tone's -700 ink on its -100 shade (`bg`).</summary>
        static VisualElement Badge(string icon, Color c, Color? bg = null)
        {
            var b = new VisualElement { pickingMode = PickingMode.Ignore };
            b.style.width = 22;
            b.style.height = 22;
            b.style.flexShrink = 0;
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            b.style.backgroundColor = bg ?? Color.Lerp(Theme.Paper, c, 0.14f);
            Ui.Round(b, 6);
            b.Add(Icon(icon, 14, c));
            return b;
        }

        /// <summary>
        /// The peak season on the Overview page (config/peak): in the days before it, what is coming and the agency crews
        /// to take on; during it, the day it is on, the company's shipments, on-time share and revenue so far, and the crews.
        /// Nothing the rest of the year.
        /// </summary>
        void PeakSection(VisualElement c, GameState s)
        {
            var v = SiteViews.PeakOf(runner.Net.States, s);
            if (v == null) return;
            var cmd = runner.Commands;
            void Set(int n) => Run(() => cmd.SetAgencyCrews(n));
            bool coming = v.phase == PeakPhase.coming;
            string title = coming ? $"Peak season in {v.daysToStart} day{(v.daysToStart == 1 ? "" : "s")}" : $"Peak season · day {v.dayIndex} of {v.days}";
            // PeakSection.module.css: violet for the run-up, blue (.live) while it runs
            var edge = coming ? Violet500 : Blue500;
            var box = TintBlock(edge, coming ? Theme.Violet100 : Theme.Blue100);
            var head = Ui.Row(7);
            Ui.Kids(head, Badge("gift", coming ? Theme.Violet700 : Theme.Blue700, coming ? Theme.Violet100 : Theme.Blue100),
                Ui.Grow(Ui.T($"{title} {Col($"· {v.span}", Theme.Ink500)}", Theme.FsMeta, Theme.Ink900, true)));
            box.Add(head);
            var text = StylePb.Text(v.volumeText, Theme.FsCaption, Theme.Ink600, 500);
            text.style.marginTop = 6;
            box.Add(text);
            // graded by the share on time (A from 95%), with the best score of earlier years to beat
            string gradeNote = $"Graded by the share on time: A from {Js.S(JsMath.Round(Peak.GRADE_ON_TIME[0] * 100))}% pays a {Js.S(JsMath.Round(Peak.GRADE_BONUS[0] * 100))}% bonus on the peak's revenue, B from {Js.S(JsMath.Round(Peak.GRADE_ON_TIME[1] * 100))}% pays {Js.S(JsMath.Round(Peak.GRADE_BONUS[1] * 100))}%.";
            string bestNote = v.best != null ? $" Best to beat: {Format.FmtInt(v.best.Value)} shipments on time (year {Js.S((v.bestYear ?? 0) + 1)})." : "";
            var grading = StylePb.Text(gradeNote + bestNote, Theme.FsXs, Theme.Ink500, 500);
            grading.style.marginTop = 4;
            box.Add(grading);
            if (!coming)
            {
                var row = new VisualElement();
                row.style.marginTop = 8;
                row.Add(Ui.T($"Day {v.dayIndex} of {v.days} {StylePb.Strong($"{v.daysLeft}")} {(v.daysLeft == 1 ? "day" : "days")} left", Theme.FsMeta, Theme.Ink600));
                var bar = Ui.Bar(Math.Min(1, (double)v.dayIndex / v.days), Tone.info, -1, 4);
                bar.style.marginTop = 4;
                bar.tooltip = "How far through the peak season";
                row.Add(bar);
                box.Add(row);
                var figures = Ui.Row(6, false);
                figures.style.marginTop = 8;
                VisualElement Figure(string dt, string dd, Color? color = null)
                {
                    // .figures dt (600, 11 px, ink-400) over dd (700, 14 px, ink-900; a slipping share in red)
                    var f = new VisualElement();
                    f.style.flexGrow = 1;
                    f.style.flexBasis = 0;
                    f.Add(StylePb.Text(dt, Theme.FsXs, Theme.Ink400, 600, false));
                    var dl = Ui.T(dd, Theme.FsBody, color ?? Theme.Ink900, true, false);
                    dl.style.marginTop = 1;
                    f.Add(dl);
                    return f;
                }
                Ui.Kids(figures,
                    Figure("Shipped", Format.FmtInt(v.shipments)),
                    Figure("On time", v.onTime == null ? "–" : $"{Js.S(JsMath.Round(v.onTime.Value * 100))}%", v.onTime != null && v.onTime.Value < 0.9 ? Theme.Red700 : (Color?)null),
                    Figure("Revenue", Format.FmtMoney(v.revenue, false, true)),
                    Figure("Grade", v.grade ?? "–", v.grade != null && Peak.GradeRank(v.grade) >= 2 ? Theme.Red700 : (Color?)null));
                box.Add(figures);
            }
            var crews = new VisualElement();
            crews.style.marginTop = 9;
            crews.style.paddingTop = 8;
            crews.style.borderTopWidth = 1;
            crews.style.borderTopColor = Theme.Ink100;
            var top = Ui.Row(6);
            Button Step(string icon, string hint, bool enabled, Action run)
            {
                // .step: 24 px, an ink-150 line on white, the sign in ink-700; ink-100 under the pointer; off at 40 %
                var b = Ui.Btn("", run, false, enabled, hint);
                b.style.width = 24;
                b.style.height = 24;
                Ui.Pad(b, 0, 0);
                Ui.Round(b, 6);
                b.style.alignItems = Align.Center;
                b.style.justifyContent = Justify.Center;
                StylePb.Restyle(b, Theme.Paper, Theme.Ink150, Theme.Ink700, Theme.Ink100, Theme.Ink150, Theme.Ink700);
                if (!enabled) b.style.opacity = 0.4f;
                b.Add(Icon(icon, 13, Theme.Ink700));
                return b;
            }
            var count = Ui.T(Js.S(v.crews), Theme.FsBody, Theme.Ink900, true, false);
            count.style.minWidth = 14;
            count.style.unityTextAlign = TextAnchor.MiddleCenter;
            Ui.Kids(top, Ui.Grow(Ui.T("Agency crews", Theme.FsMeta, Theme.Ink900, true)),
                Step("minus", "One agency crew fewer", v.crews > 0, () => Set(v.crews - 1)), count,
                Step("plus", "One agency crew more", v.crews < v.maxCrews, () => Set(v.crews + 1)));
            crews.Add(top);
            var note = StylePb.Text($"Each adds {v.crewAdds}{(v.crewCostPerDay > 0 ? $", about {Format.FmtMoney(v.crewCostPerDay)} a day" : "")}. Rookies at a {Js.S(JsMath.Round((1.25 - 1) * 100))}% premium, released when the peak is over.", Theme.FsXs, Theme.Ink500, 500);
            note.style.marginTop = 4;
            crews.Add(note);
            box.Add(crews);
            c.Add(box);
        }

        /// <summary>
        /// The day's target on the Overview page, a different challenge each day: shipments so far against it and the on-time
        /// share (a shipments or punctual day), or the net result so far (a profit day); the reward at midnight and the streak.
        /// Not during the guided shift, which has no targets.
        /// </summary>
        void DailyTargetSection(VisualElement c, GameState s)
        {
            var net = runner.Net;
            var d = net.progress.daily;
            if ((s.tutorial != null && s.tutorial.active) || d == null) return;
            var p = Daily.DailyProgress(net.States, d.day);
            var kind = Daily.KindOf(d);
            double onTime = p.shipments != 0 ? (double)(p.shipments - p.late) / p.shipments : 1;
            double need = d.onTime;
            double netTarget = d.net ?? 0;
            bool met = Daily.DailyMet(d, p);
            double bonus = JsMath.Round((Daily.StreakMultiplier(d.streak) - 1) * 100);
            bool onTimeOk = onTime >= need - 1e-9;
            // DailyTargetSection.module.css: amber until the target is met, then green (.met)
            var edge = met ? Green500 : Amber500;
            var box = TintBlock(edge, met ? Theme.Green100 : Theme.Amber100);
            var head = Ui.Row(7);
            VisualElement streak = null;
            if (d.streak > 0)
            {
                // .streak: a pill in amber-100 with the flame and the count in bold amber-700
                var sr = Ui.Row(3);
                sr.style.backgroundColor = Theme.Amber100;
                Theme.Pill(sr);
                Ui.Pad(sr, 1, 7);
                sr.tooltip = $"{d.streak} days in a row: the reward is {Js.S(bonus)}% higher";
                Ui.Kids(sr, Icon("flame", 13, Theme.Amber700), Ui.T(Js.S(d.streak), Theme.FsCaption, Theme.Amber700, true, false));
                streak = sr;
            }
            Ui.Kids(head, Badge("calendar-clock", met ? Theme.Green700 : Theme.Amber700, met ? Theme.Green100 : Theme.Amber100),
                Ui.Grow(Ui.T($"Day {d.day} target {Col($"· {Daily.DAILY_KIND_NAME[kind]}", Theme.Ink500)}", Theme.FsMeta, Theme.Ink900, true)), streak);
            box.Add(head);
            string rewardText = met ? $"{Format.FmtMoney(d.reward)} at midnight" : Format.FmtMoney(d.reward);
            // .reward: ExtraBold ink at 12 px
            Label Reward() => StylePb.Text(rewardText, Theme.FsCaption, Theme.Ink900, 800, false);
            var row = new VisualElement();
            row.style.marginTop = 8;
            var foot = Ui.Row(8);
            foot.style.marginTop = 7;
            if (kind == DailyKind.revenue)
            {
                double takings = d.revenue ?? 0;
                row.Add(Ui.T($"Revenue today {StylePb.Strong(Format.FmtMoney(p.revenue))} / {Format.FmtMoney(takings)}", Theme.FsMeta, Theme.Ink600));
                var bar = Ui.Bar(Math.Max(0, Math.Min(1, p.revenue / Math.Max(1, takings))), p.revenue >= takings ? Tone.good : Tone.info, -1, 4);
                bar.tooltip = "Revenue towards the day's target";
                bar.style.marginTop = 4;
                row.Add(bar);
                Ui.Kids(foot, Ui.Grow(StylePb.Text("What the deliveries and orders paid today, all sites", Theme.FsCaption, Theme.Ink400, 500)), Reward());
            }
            else if (kind == DailyKind.clean)
            {
                row.Add(Ui.T($"Shipments {StylePb.Strong($"{p.shipments}")} / {d.shipments}", Theme.FsMeta, Theme.Ink600));
                var bar = Ui.Bar(Math.Min(1, (double)p.shipments / Math.Max(1, d.shipments)), p.shipments >= d.shipments ? Tone.good : Tone.info, -1, 4);
                bar.tooltip = "Shipments towards the day's target";
                bar.style.marginTop = 4;
                row.Add(bar);
                double allowed = d.penaltyShare ?? Daily.DAILY.cleanShare;
                double share = p.revenue > 0 ? p.penalties / p.revenue : 0;
                bool clean = p.penalties <= allowed * p.revenue + 1e-9;
                var pen = StylePb.Text($"Penalties {Js.S(JsMath.Round(share * 100))}% of revenue {Col($"(at most {Js.S(JsMath.Round(allowed * 100))}%)", Theme.Ink400)}", Theme.FsCaption, clean ? Theme.Green700 : Theme.Red700, 600);
                Ui.Kids(foot, Ui.Grow(pen), Reward());
            }
            else if (kind == DailyKind.profit)
            {
                row.Add(Ui.T($"Net today {StylePb.Strong(Format.FmtMoney(p.net))} / {Format.FmtMoney(netTarget)}", Theme.FsMeta, Theme.Ink600));
                var bar = Ui.Bar(Math.Max(0, Math.Min(1, p.net / Math.Max(1, netTarget))), p.net >= netTarget ? Tone.good : Tone.info, -1, 4);
                bar.tooltip = "Net result towards the day's target";
                bar.style.marginTop = 4;
                row.Add(bar);
                Ui.Kids(foot, Ui.Grow(StylePb.Text("Revenue less wages, costs and penalties", Theme.FsCaption, Theme.Ink400, 500)), Reward());
            }
            else
            {
                row.Add(Ui.T($"Shipments {StylePb.Strong($"{p.shipments}")} / {d.shipments}", Theme.FsMeta, Theme.Ink600));
                var bar = Ui.Bar(Math.Min(1, (double)p.shipments / Math.Max(1, d.shipments)), p.shipments >= d.shipments ? Tone.good : Tone.info, -1, 4);
                bar.tooltip = "Shipments towards the day's target";
                bar.style.marginTop = 4;
                row.Add(bar);
                // .foot is SemiBold 12 px: the share in green or red, the need after it in ink-400
                var share = StylePb.Text($"{Js.S(JsMath.Round(onTime * 100))}% on time {Col($"(need {Js.S(JsMath.Round(need * 100))}%)", Theme.Ink400)}", Theme.FsCaption, onTimeOk ? Theme.Green700 : Theme.Red700, 600);
                Ui.Kids(foot, Ui.Grow(share), Reward());
            }
            box.Add(row);
            box.Add(foot);
            c.Add(box);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Overview: the trucks list's yard tractor row, and shipment tracking (TrackingSection)

        /// <summary>YT-1 heads the trucks list when the site has a yard tractor.</summary>
        void TractorRow(VisualElement body, GameState s)
        {
            var y = s.yard?.tractor;
            if (y == null) return;
            string where = !string.IsNullOrEmpty(y.at) ? Describe.TractorSpotShort(s, y.at) : !string.IsNullOrEmpty(y.dest) ? $"To {Describe.TractorSpotShort(s, y.dest).Replace("Bay", "bay")}" : "Yard";
            string id = y.id;
            ListRow(body, id, $"Yard tractor · {where}", Describe.TRACTOR_STATUS_SHORT[y.status], Describe.TRACTOR_STATUS_TONE[y.status], null, $"{y.helpedToday} guided",
                () => Select(new EntityRef(EntityKind.tractor, id)), selected?.kind == EntityKind.tractor, Tone.good, null, Icon("tractor", 13, Theme.Blue600));
        }

        /// <summary>Track a shipment on the Overview; one the player picked stays there after it finishes.</summary>
        void TrackShipment(string id, bool picked = true)
        {
            trackedShipment = id;
            trackPickedId = id != null && picked ? id : null;
            panelDirty = true;
        }

        /// <summary>Open the Overview with a shipment on its tracker, as the player's pick (the original uiStore showTracking).</summary>
        void ShowTracking(string id)
        {
            TrackShipment(id);
            ShowTab(HudTab.overview);
        }

        /// <summary>An icon for each step of the inbound and outbound flows (Views.Tracking).</summary>
        static readonly Dictionary<string, string> STEP_ICON = new Dictionary<string, string>
        {
            ["order"] = "clipboard-list", ["recorded"] = "clipboard-check", ["notice"] = "navigation", ["arrived"] = "map-pin", ["received"] = "package-check",
            ["processed"] = "clipboard-check", ["replenished"] = "boxes", ["picked"] = "forklift", ["loaded"] = "package", ["shipped"] = "truck", ["delivered"] = "circle-check",
        };

        /// <summary>
        /// The Overview page's shipment timeline, step by step as the logistics flow runs it (inbound: purchase order to
        /// receiving; outbound: customer order to delivery), with the arrows to step through the shipments.
        /// </summary>
        void TrackingSection(VisualElement c, GameState s, TrackingView view, List<ShipmentPick> list)
        {
            VisualElement aside = null;
            if (view != null)
            {
                // TrackingSection .meta: the truck as a bold ink-800 link (blue and underlined under the pointer), then the
                // carrier in the heading note's ink-500
                var meta = Ui.Row(0);
                if (!string.IsNullOrEmpty(view.truckId))
                {
                    string tid = view.truckId;
                    var link = Ui.T(tid, Theme.FsCaption, Theme.Ink800, true, false);
                    StylePb.Underline(link, Theme.Ink800, Theme.Blue600);
                    link.RegisterCallback<ClickEvent>(_ => Select(new EntityRef(EntityKind.truck, tid)));
                    meta.Add(link);
                    meta.Add(Ui.T(" · ", Theme.FsCaption, Theme.Ink500, false, false));
                }
                meta.Add(Ui.T(view.carrier ?? "", Theme.FsCaption, Theme.Ink500, false, false));
                aside = meta;
            }
            var body = SectionWith(c, "Shipment tracking", aside);
            if (view == null)
            {
                var empty = Ui.T("No shipments yet.", Theme.FsMeta, Theme.Ink500);
                empty.style.paddingTop = 8;
                empty.style.paddingBottom = 2;
                body.Add(empty);
                return;
            }
            int idx = list.FindIndex(x => x.id == view.id);
            void StepTo(int dir)
            {
                if (list.Count == 0) return;
                // from nothing tracked, Next starts at the first entry and Previous at the last
                var next = list[idx < 0 ? (dir > 0 ? 0 : list.Count - 1) : (idx + dir + list.Count) % list.Count];
                TrackShipment(next.id);
            }
            body.Add(Timeline(view));

            // TrackingSection .card: ink-50 with an ink-100 line and the large radius; the main part turns white under the pointer
            var card = Ui.Row(4);
            card.style.marginTop = 8;
            StylePb.Pad(card, 6, 4, 6, 6);
            StylePb.Box(card, Theme.Ink50, Theme.Ink100, Theme.RadiusLg);
            var main = Ui.Row(9);
            StylePb.Pad(main, 4, 6, 4, 4);
            Ui.Round(main, 10);
            StylePb.Hover(main, StylePb.None, StylePb.None, Theme.Paper, StylePb.None, null, 0);
            var thumb = new VisualElement { pickingMode = PickingMode.Ignore };
            thumb.style.width = 40;
            thumb.style.height = 40;
            thumb.style.flexShrink = 0;
            thumb.style.alignItems = Align.Center;
            thumb.style.justifyContent = Justify.Center;
            Ui.Round(thumb, 10);
            // .thumbIn / .thumbOut: a pale blue or violet tint, the truck in blue-600 or violet-500
            bool inbound = view.type == ShipmentType.inbound;
            thumb.style.backgroundColor = inbound ? StylePb.ThumbIn : StylePb.ThumbOut;
            thumb.Add(Icon("truck", 20, inbound ? Blue600 : Violet500));
            var text = new VisualElement();
            var idRow = Ui.Row(6);
            idRow.style.flexWrap = Wrap.Wrap;
            idRow.Add(StylePb.Text($"#{view.id}", Theme.FsMeta, Theme.Ink900, 800, false));
            if (view.priority != Priority.standard)
            {
                // .prio: bold 11 px amber-700 capitals on amber-100
                var prio = Ui.T(view.priority.ToString().ToUpperInvariant(), Theme.FsXs, Theme.Amber700, true, false);
                prio.style.backgroundColor = Theme.Amber100;
                Ui.Round(prio, 4);
                Ui.Pad(prio, 1, 5);
                prio.style.letterSpacing = 0.66f;
                Ui.Kids(idRow, prio);
            }
            Ui.Kids(idRow, Ui.Chip(view.status, view.tone));
            text.Add(idRow);
            var route = Ui.T(view.route, Theme.FsCaption, Theme.Ink500, false, false);
            route.style.overflow = Overflow.Hidden;
            route.style.textOverflow = TextOverflow.Ellipsis;
            route.tooltip = view.route;
            route.style.marginTop = 2;
            text.Add(route);
            var detail = StylePb.Text($"{view.siteCode} · {view.detail} · {view.pallets}{(!string.IsNullOrEmpty(view.lostTotal) ? $" · lost {view.lostTotal}" : "")}", Theme.FsCaption, view.late ? Theme.Red700 : Theme.Ink500, view.late ? 600 : 400);
            if (!string.IsNullOrEmpty(view.lost)) detail.tooltip = $"Time lost: {view.lost}";
            detail.style.marginTop = 2;
            text.Add(detail);
            Ui.Kids(main, thumb, Ui.Grow(text));
            string sid = view.id;
            main.RegisterCallback<ClickEvent>(_ => Select(new EntityRef(EntityKind.shipment, sid), false));
            main.tooltip = "Show shipment details";
            var nav = new VisualElement();
            nav.style.alignItems = Align.Center;
            nav.style.flexShrink = 0;
            Button Arrow(string icon, string hint, int dir)
            {
                // primitives' .iconBtn.icon-sm: 26 px, no face, the chevron in ink-600; ink-100 and ink-900 under the pointer
                var b = Ui.Btn("", () => StepTo(dir), false, true, hint);
                b.style.width = 26;
                b.style.height = 26;
                Ui.Pad(b, 0, 0);
                Ui.Round(b, 8);
                b.style.alignItems = Align.Center;
                b.style.justifyContent = Justify.Center;
                var ink = Theme.Ink600;
                var ic = PbIcon(icon, 15, () => ink);
                StylePb.Restyle(b, StylePb.None, StylePb.None, Theme.Ink600, Theme.Ink100, StylePb.None, Theme.Ink900, 0, on =>
                {
                    ink = on ? Theme.Ink900 : Theme.Ink600;
                    ic.MarkDirtyRepaint();
                });
                b.Add(ic);
                return b;
            }
            nav.Add(Arrow("chevron-left", "Previous shipment", -1));
            nav.Add(StylePb.Text($"{idx + 1}/{list.Count}", Theme.FsCaption, Theme.Ink400, 600, false));
            nav.Add(Arrow("chevron-right", "Next shipment", 1));
            Ui.Kids(card, Ui.Grow(main), nav);
            body.Add(card);
        }

        /// <summary>The shipment's steps across the panel's width: an order's seven steps put every other label above the line.</summary>
        static VisualElement Timeline(TrackingView v)
        {
            bool dense = v.steps.Count > 5;
            float circle = dense ? 22 : 26;
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.marginTop = 4;
            for (int i = 0; i < v.steps.Count; i++)
            {
                var st = v.steps[i];
                bool last = i == v.steps.Count - 1;
                var next = last ? null : v.steps[i + 1];
                bool reached = st.state == StepState.done;
                bool nextReached = next != null && next.state != StepState.pending;
                bool above = dense && i % 2 == 1;
                var step = new VisualElement();
                step.style.flexGrow = 1;
                step.style.flexBasis = 0;
                step.style.minWidth = 0;
                step.style.alignItems = Align.Center;
                if (!string.IsNullOrEmpty(st.hint)) step.tooltip = st.hint;
                VisualElement Text(bool filled)
                {
                    var t = new VisualElement { pickingMode = PickingMode.Ignore };
                    t.style.alignItems = Align.Center;
                    if (dense)
                    {
                        // a label may use the width of the steps either side, whose labels are on the other side of the line
                        t.style.width = Length.Percent(200);
                        t.style.marginLeft = Length.Percent(-50);
                        t.style.marginRight = Length.Percent(-50);
                        t.style.minHeight = 30;
                        t.style.justifyContent = above ? Justify.FlexEnd : Justify.FlexStart;
                    }
                    else t.style.maxWidth = Length.Percent(100);
                    if (!filled) return t;
                    // .label: SemiBold 12 px, ink-500 ahead, ink-900 done, blue-700 now; .time in ink-400
                    var label = StylePb.Text(st.label, Theme.FsCaption, st.state == StepState.current ? Theme.Blue700 : st.state == StepState.done ? Theme.Ink900 : Theme.Ink500, 600);
                    label.style.unityTextAlign = TextAnchor.UpperCenter;
                    label.pickingMode = PickingMode.Ignore;
                    t.Add(label);
                    string time = !string.IsNullOrEmpty(st.time) ? st.time : st.state == StepState.pending ? "—" : "";
                    if (time != "")
                    {
                        var tl = Ui.T(time, Theme.FsCaption, Theme.Ink400, false, false);
                        tl.pickingMode = PickingMode.Ignore;
                        tl.style.marginTop = 2;
                        t.Add(tl);
                    }
                    return t;
                }
                if (dense) step.Add(Text(above));
                var node = new VisualElement { pickingMode = PickingMode.Ignore };
                node.style.height = 28;
                node.style.width = Length.Percent(100);
                node.style.alignItems = Align.Center;
                node.style.justifyContent = Justify.Center;
                node.style.marginTop = 3;
                node.style.marginBottom = 3;
                if (!last)
                {
                    // the line to the next step, from this circle's edge to the next one's
                    var line = new VisualElement { pickingMode = PickingMode.Ignore };
                    line.style.position = Position.Absolute;
                    line.style.top = Length.Percent(50);
                    line.style.marginTop = -1.5f;
                    line.style.height = 3;
                    line.style.left = Length.Percent(50);
                    line.style.right = Length.Percent(-50);
                    line.style.marginLeft = circle / 2 + 3;
                    line.style.marginRight = circle / 2 + 3;
                    // .line: ink-150, filled blue to a step reached (half way, fading, to the step under way)
                    line.style.backgroundColor = Theme.Ink150;
                    Ui.Round(line, 2);
                    line.style.overflow = Overflow.Hidden;
                    if (reached)
                    {
                        var fill = new VisualElement { pickingMode = PickingMode.Ignore };
                        fill.style.height = 3;
                        fill.style.width = Length.Percent(nextReached ? 100 : 50);
                        fill.style.backgroundColor = nextReached ? Blue600 : Alpha(Blue600, 0.65f);
                        line.Add(fill);
                    }
                    node.Add(line);
                }
                var ring = new VisualElement { pickingMode = PickingMode.Ignore };
                ring.style.width = circle;
                ring.style.height = circle;
                ring.style.alignItems = Align.Center;
                ring.style.justifyContent = Justify.Center;
                Ui.Round(ring, circle / 2);
                // .circle: ink-100 with the icon in ink-400 ahead; blue-600 with a white icon done; the step under way white
                // with a 2 px blue ring outside the circle and a pale blue halo beyond it (the original's two box shadows)
                Color iconColor;
                if (st.state == StepState.done)
                {
                    ring.style.backgroundColor = Blue600;
                    iconColor = Theme.Paper;
                }
                else if (st.state == StepState.current)
                {
                    var halo = new VisualElement { pickingMode = PickingMode.Ignore };
                    halo.style.position = Position.Absolute;
                    halo.style.left = Length.Percent(50);
                    halo.style.top = Length.Percent(50);
                    halo.style.width = circle + 12;
                    halo.style.height = circle + 12;
                    halo.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                    Ui.Round(halo, (circle + 12) / 2);
                    halo.style.backgroundColor = Alpha(Blue600, 0.14f);
                    node.Add(halo);
                    ring.style.width = circle + 4;
                    ring.style.height = circle + 4;
                    Ui.Round(ring, (circle + 4) / 2);
                    ring.style.backgroundColor = Theme.Paper;
                    Border(ring, 2, Blue600);
                    iconColor = Blue600;
                }
                else
                {
                    ring.style.backgroundColor = Theme.Ink100;
                    iconColor = Theme.Ink400;
                }
                string icon = st.key == "received" && st.state != StepState.done ? "arrow-down-to-line" : STEP_ICON.TryGetValue(st.key ?? "", out var ic) ? ic : "circle-check";
                ring.Add(Icon(icon, 13, iconColor, 2.3f));
                node.Add(ring);
                step.Add(node);
                step.Add(Text(!above));
                row.Add(step);
            }
            return row;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Performance: Operations (the metric grid)

        /// <summary>One figure of the Operations grid: label, value and unit, a trend line and a line under it (the original Metric).</summary>
        static VisualElement Metric(string label, string value, string unit = null, string sub = null, List<double> series = null, Tone tone = Tone.info, string title = null)
        {
            // Panel.module.css .metric: a white card with an ink-100 line; the label in ink-500, the value ExtraBold 17 px
            // with its unit SemiBold in ink-500, the line under it in ink-400
            var m = new VisualElement();
            m.style.width = new Length(48.5f, LengthUnit.Percent);
            m.style.marginTop = 8;
            Ui.Pad(m, 9, 11);
            StylePb.Box(m, Theme.Paper, Theme.Ink100, Theme.RadiusMd);
            m.Add(Ui.T(label, Theme.FsCaption, Theme.Ink500, false, false));
            var v = Ui.Row(2, false);
            v.style.alignItems = Align.FlexEnd;
            v.style.marginTop = 2;
            Ui.Kids(v, StylePb.Text(value, Theme.FsH2, Theme.Ink900, 800, false), unit != null ? StylePb.Text(unit, Theme.FsCaption, Theme.Ink500, 600, false) : null);
            m.Add(v);
            if (series != null && series.Count > 1)
            {
                var sp = Sparkline(series, tone, 128, 22);
                sp.style.marginTop = 2;
                m.Add(sp);
            }
            if (!string.IsNullOrEmpty(sub))
            {
                var s = Ui.T(sub, Theme.FsCaption, Theme.Ink400);
                s.style.marginTop = 2;
                m.Add(s);
            }
            if (!string.IsNullOrEmpty(title)) m.tooltip = title;
            return m;
        }

        void OperationsSection(VisualElement c, GameState s, PerfView p)
        {
            var body = Ui.Section(c, "Operations", "live");
            var series = s.metrics.series;
            var onTime = Last30(series, x => JsMath.Round(x.onTime * 1000) / 10);
            var dock = Last30(series, x => JsMath.Round(x.dockUtil * 100));
            var thr = Last30(series, x => x.throughput);
            var queue = Last30(series, x => x.queue);
            double lastQueue = queue.Count > 0 ? queue[queue.Count - 1] : 0;
            var grid = Ui.Tiles();
            grid.Add(Metric("On-time delivery", $"{Js.Fixed(p.onTime, 1)}%", null, "rolling 56 shipments", onTime, p.onTime < 90 ? Tone.warn : Tone.good, "Share of recent shipments finished before their deadline"));
            grid.Add(Metric("Throughput", Format.FmtInt(p.throughput), "pallets/h", "pallet moves, last hour", thr, Tone.accent));
            grid.Add(Metric("Dock utilization", $"{Js.S(p.dockUtil)}%", null, "share of time docks are busy", dock, Tone.info));
            grid.Add(Metric("Trucks waiting", queue.Count > 0 ? Format.FmtInt(lastQueue) : "0", null, $"avg wait {Js.S(p.avgWait)} min", queue, queue.Count > 0 && lastQueue >= 3 ? Tone.warn : Tone.neutral));
            grid.Add(Metric("Avg turnaround", Format.FmtInt(p.turnaround), "min", "gate in to gate out"));
            grid.Add(Metric("Forklift utilization", $"{Js.S(p.forkliftUtil)}%", null, p.forkliftUtil > 85 ? "fleet is stretched" : "share of time working"));
            grid.Add(Metric("Warehouse utilization", $"{Js.S(p.warehouseUtil)}%", null, "rack positions in use"));
            grid.Add(Metric("Inventory accuracy", $"{Js.Fixed(p.accuracy, 1)}%", null, "records vs. physical count"));
            grid.Add(Metric("Orders completed", Format.FmtInt(p.completed), null, "today"));
            grid.Add(Metric("Late shipments", Format.FmtInt(p.late), null, "today", null, p.late != 0 ? Tone.bad : Tone.neutral));
            grid.Add(Metric("Perfect orders", p.perfectRate == null ? "—" : $"{Js.S(p.perfectRate.Value)}%", null, "on time, in full, undamaged today", null, p.perfectRate != null && p.perfectRate.Value < 90 ? Tone.warn : Tone.good,
                "The share of today's finished shipments that were on time, in full and undamaged: what a client judges a hub by"));
            grid.Add(Metric("Dock to stock", p.dockToStock == null ? "—" : Format.FmtInt(p.dockToStock.Value), p.dockToStock == null ? null : "min", "gate to the last pallet stocked", null, Tone.info,
                "How long a delivery takes from the gate until its last pallet is in the racks or on its way to an order (recent average)"));
            grid.Add(Metric("Moves per labour hour", p.movesPerLabourHour == null ? "—" : Js.Fixed(p.movesPerLabourHour.Value, 1), null, "pallet moves per staff hour today", null, Tone.info,
                "Forklift moves, cages conveyed and pallets sorted today, divided by the hours everyone has worked on site"));
            grid.Add(Metric("Cross-docked", Format.FmtInt(p.crossDocked), null, "sort lane straight to an order", null, Tone.info,
                "Sorted cages and pallets an open order was short of, picked straight from the sort lanes to its door instead of being stowed first"));
            body.Add(grid);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Performance: Where time went (DelaySection)

        /// <summary>Each cause's colour in the bar and its dot (the original's c-&lt;cause&gt; classes; causes without one show none).</summary>
        static Color? CauseColor(DelayCause c)
        {
            switch (c)
            {
                case DelayCause.dock: return Blue600;
                case DelayCause.assign: return Blue300;
                case DelayCause.forklift: return Amber500;
                case DelayCause.picking: return Violet500;
                case DelayCause.stock: return Red500;
                case DelayCause.storage: return Palette.Hex("#b0476b");
                case DelayCause.gate: return Green500;
                case DelayCause.traffic: return Palette.Hex("#3aa6b9");
                case DelayCause.fault: return Ink600;
                case DelayCause.road: return Ink300;
                default: return null;
            }
        }

        /// <summary>Where today's truck time went: waiting for docks, forklifts, picks, stock… and what to fix first.</summary>
        void DelaySection(VisualElement c, GameState s)
        {
            var v = DelayViews.View(s);
            double total = v.totalMinutes;
            bool anyLate = v.rows.Exists(r => r.late > 0);
            var body = Ui.Section(c, "Where time went", total >= 1 ? $"{DelayViews.LostText(total)} lost today" : "today");
            if (v.rows.Count == 0) Ui.Add(body, "No truck has waited for anything yet today.", Theme.FsMeta, Theme.Ink500);
            else
            {
                // DelaySection .bar: the causes side by side on ink-100, a white hairline between them
                var bar = new VisualElement();
                bar.style.flexDirection = FlexDirection.Row;
                bar.style.height = 10;
                bar.style.overflow = Overflow.Hidden;
                Ui.Round(bar, 5);
                bar.style.backgroundColor = Theme.Ink100;
                bar.style.marginTop = 4;
                foreach (var r in v.rows)
                {
                    if (r.minutes < 1) continue;
                    var seg = new VisualElement();
                    seg.style.flexGrow = (float)r.minutes;
                    seg.style.flexBasis = 0;
                    seg.style.minWidth = 2;
                    seg.style.height = Length.Percent(100);
                    var col = CauseColor(r.cause);
                    if (col != null) seg.style.backgroundColor = col.Value;
                    if (bar.childCount > 0)
                    {
                        seg.style.borderLeftWidth = 1.5f;
                        seg.style.borderLeftColor = Theme.Paper;
                    }
                    seg.tooltip = $"{r.label}: {DelayViews.LostText(r.minutes)}";
                    bar.Add(seg);
                }
                body.Add(bar);
                var rows = new VisualElement();
                rows.style.marginTop = 9;
                foreach (var r in v.rows)
                {
                    var line = Ui.Row(8);
                    line.style.marginTop = 3;
                    var dot = new VisualElement();
                    dot.style.width = 9;
                    dot.style.height = 9;
                    dot.style.flexShrink = 0;
                    Ui.Round(dot, 3);
                    var col = CauseColor(r.cause);
                    if (col != null) dot.style.backgroundColor = col.Value;
                    VisualElement late = null;
                    if (anyLate)
                    {
                        // .late in red-700; none, a dash in ink-400 (the original's ink-300 reads too faint on white)
                        var l = Ui.T(r.late > 0 ? $"{r.late} late" : "—", Theme.FsCaption, r.late > 0 ? Theme.Red700 : Theme.Ink400, false, false);
                        l.style.minWidth = 46;
                        l.style.unityTextAlign = TextAnchor.MiddleRight;
                        l.tooltip = "Late shipments today with this as the main cause";
                        late = l;
                    }
                    Ui.Kids(line, dot, Ui.Grow(Ui.T(r.label, Theme.FsMeta, Theme.Ink700)), StylePb.Text(DelayViews.LostText(r.minutes), Theme.FsMeta, Theme.Ink900, 600, false), late);
                    rows.Add(line);
                }
                body.Add(rows);
            }
            if (v.advice != null)
            {
                // Panel.module.css .alert.alert-warn: amber-100, the triangle in amber-700, the title bold in ink and the
                // detail in ink-600; .alertFix a white-ish bold blue-700 button, underlined under the pointer
                var a = v.advice;
                var box = new VisualElement();
                box.style.backgroundColor = Theme.Amber100;
                Ui.Round(box, 9);
                box.style.marginTop = 10;
                var r = Ui.Row(9, false);
                StylePb.Pad(r, 8, 0, 8, 9);
                var text = new VisualElement();
                text.style.paddingRight = 9;
                text.Add(Ui.T(a.title, Theme.FsMeta, Theme.Ink900, true));
                var detail = Ui.T(a.detail, Theme.FsCaption, Theme.Ink600);
                detail.style.marginTop = 1;
                text.Add(detail);
                Button fix = null;
                if (a.upgrade != null || a.staff == true)
                {
                    bool staff = a.staff == true;
                    fix = Ui.Btn("Fix", () => ShowTab(staff ? HudTab.staff : HudTab.upgrades), false, true, staff ? "Open the Staff tab" : "Open upgrades", Theme.FsBody);
                    Theme.Weight(fix, 700);
                    Ui.Round(fix, 6);
                    Ui.Pad(fix, 4, 8);
                    fix.style.minHeight = 24;
                    fix.style.marginRight = 8;
                    fix.style.alignSelf = Align.Center;
                    StylePb.Restyle(fix, StylePb.A(Theme.Paper, 0.85f), StylePb.None, Theme.Blue700, Theme.Paper, StylePb.None, Theme.Blue700, 0);
                    StylePb.Underline(fix, Theme.Blue700, Theme.Blue700);
                }
                var icon = Icon("triangle-alert", 16, Theme.Amber700);
                icon.style.marginTop = 1;
                Ui.Kids(r, icon, Ui.Grow(text), fix);
                box.Add(r);
                body.Add(box);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Performance: Forklift traffic (TrafficSection) and the heat map's switch

        /// <summary>Zones listed: the busiest, at most this many.</summary>
        const int TRAFFIC_SHOWN = 6;

        static string TrafficMinutes(double m) => m < 1 ? "under a minute" : $"{Js.S(JsMath.Round(m))} min";

        /// <summary>
        /// Turn the heat map on or off. It is drawn on the warehouse floor, so turning it on with the roof down brings the
        /// camera in over the warehouse, close enough to lift the roof (the original opens its Operations view, which the
        /// port does not have yet), unless the roof is set to stay open.
        /// </summary>
        public void SetHeatmap(bool on) => ShowHeatmap(on);

        void ShowHeatmap(bool next)
        {
            heatmap = next;
            panelDirty = true;
            if (!next) return;
            var view = runner.GetComponent<WorldView>();
            if (view == null || view.RoofOff || GameSettings.Cutaway == "on") return;
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig == null) return;
            var b = GetLayout(runner.Net.Active.state).building;
            rig.Focus((b.x0 + b.x1) / 2, (b.z0 + b.z1) / 2);
            // the original's Operations view frames the warehouse between zoom 1.35 and 2.3
            rig.distance = Mathf.Min(rig.distance, 85f / 1.6f);
        }

        /// <summary>Frame a zone with the camera (the original's point request at zoom 2.2), the heat map on, and open or close its cause.</summary>
        void FrameZone(ZoneHeat z)
        {
            if (!heatmap) heatmap = true;
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig != null)
            {
                rig.Focus((z.x0 + z.x1) / 2, (z.z0 + z.z1) / 2);
                rig.distance = 85f / 2.2f;
            }
            trafficOpen = trafficOpen == z.id ? null : z.id;
            panelDirty = true;
        }

        /// <summary>A heat band's swatch: its colour, striped from congested up.</summary>
        static VisualElement HeatSwatch(int band, float w, float h)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.width = w;
            e.style.height = h;
            e.style.flexShrink = 0;
            // the band's own colour (the floor's heat map: it keeps its hue), in TrafficSection's ink-200 line
            e.style.backgroundColor = Palette.Hex(TrafficViews.HEAT_COLOR[band]);
            Ui.Round(e, 3);
            Border(e, 1, Theme.Ink200);
            e.style.overflow = Overflow.Hidden;
            // .striped: congested and jammed carry dark 45° stripes, 3 px in every 7, each cut to the swatch
            if (band >= 3) StylePb.Stripes(e, new Color(0, 0, 0, 0.28f), 3, 7 * 1.41f, false);
            return e;
        }

        /// <summary>
        /// Forklift traffic on the Performance page: the lanes and cross-aisle stretches where forklifts and jobs waited most in
        /// the last two game hours, from the lanes' own record (TrafficMeter), against the two hours before; a button puts the
        /// heat map on the floor, and a zone's row frames it and opens why it is hot and what can be done about it with the
        /// game's own controls (TrafficCause; the heat map changes no rule).
        /// </summary>
        void TrafficSection(VisualElement c, GameState s)
        {
            var t = TrafficViews.View(s);
            double minutes = JsMath.Round(t.minutes);
            var zones = t.zones.FindAll(z => z.band >= 1);
            if (zones.Count > TRAFFIC_SHOWN) zones = zones.GetRange(0, TRAFFIC_SHOWN);
            var body = Ui.Section(c, "Forklift traffic", minutes != 0 ? $"last {(minutes >= 115 ? "2 h" : $"{Js.S(minutes)} min")}" : "measuring");
            var head = Ui.Row(12);
            head.style.flexWrap = Wrap.Wrap;
            bool on = heatmap;
            var toggle = IconBtn("flame", on ? "Hide heat map" : "Show heat map", () => ShowHeatmap(!on), on);
            // TrafficSection .legend: 12 px keys in ink-500
            var legend = Ui.Row(10);
            legend.style.flexWrap = Wrap.Wrap;
            for (int b = 1; b <= 4; b++)
            {
                var key = Ui.Row(4);
                Ui.Kids(key, HeatSwatch(b, 12, 12), Ui.T(TrafficViews.HEAT_LABEL[b], Theme.FsCaption, Theme.Ink500, false, false));
                Ui.Kids(legend, key);
            }
            Ui.Kids(head, toggle, legend);
            body.Add(head);
            if (zones.Count > 0)
            {
                var list = new VisualElement();
                list.style.marginTop = 8;
                foreach (var z in zones)
                {
                    var zone = z;
                    // .zone: ink-50 with an ink-100 line, blue-50 and blue-200 under the pointer (and while its cause is open)
                    var row = Ui.Row(8);
                    row.style.marginTop = list.childCount > 0 ? 4 : 0;
                    Ui.Pad(row, 6, 8);
                    Ui.Round(row, Theme.RadiusMd);
                    bool open = trafficOpen == z.id;
                    StylePb.Hover(row, Theme.Ink50, open ? Theme.Blue200 : Theme.Ink100, Theme.Blue50, Theme.Blue200);
                    var col = new VisualElement();
                    var top = Ui.Row(8);
                    var name = Ui.T(z.label, Theme.FsMeta, Theme.Ink900, true, false);
                    name.style.overflow = Overflow.Hidden;
                    name.style.textOverflow = TextOverflow.Ellipsis;
                    Ui.Kids(top, Ui.Grow(name), Ui.Chip(TrafficViews.HEAT_LABEL[z.band], z.tone));
                    col.Add(top);
                    string fig = $"held up {TrafficMinutes(z.queuedMin + z.jobsMin)} · in use {Js.S(JsMath.Round(z.heldPct * 100))}%{(z.kind == TrafficZoneKind.cross ? "" : $" · {Js.S(z.went)} in")}"
                        + (z.before != null ? $" · before: {TrafficViews.HEAT_LABEL[z.before.band].ToLowerInvariant()}, {TrafficMinutes(z.before.queuedMin + z.before.jobsMin)}" : "");
                    var figures = Ui.T(fig, Theme.FsCaption, Theme.Ink500);
                    figures.style.marginTop = 2;
                    col.Add(figures);
                    Ui.Kids(row, HeatSwatch(z.band, 12, 30), Ui.Grow(col));
                    row.RegisterCallback<ClickEvent>(_ => FrameZone(zone));
                    row.tooltip = $"{z.why} Click to see it on the floor and why.";
                    list.Add(row);
                    if (trafficOpen == z.id) Cause(list, s, z.id);
                }
                body.Add(list);
            }
            else
            {
                string empty = minutes >= 20 ? "No lane held a forklift or a job up in this time."
                    : minutes != 0 ? $"Collecting: {Js.S(minutes)} min measured so far, too soon to call the lanes clear."
                    : "The lanes are measured from now: the first figures come in ten game minutes.";
                var e = Ui.T(empty, Theme.FsCaption, Theme.Ink500);
                e.style.marginTop = 8;
                body.Add(e);
            }
            // Panel.module.css .hint: 12 px in ink-500
            var hint = Ui.T("Held up: forklifts queueing for a lane (or at a junction on the cross aisle) and jobs waiting for room in it. A lane takes one forklift at a time, so when the waiting is in the lanes another forklift adds to the queue rather than clearing it; spreading stock over more aisles, another dock or one forklift per door (Settings) can.", Theme.FsCaption, Theme.Ink500);
            hint.style.marginTop = 8;
            body.Add(hint);
        }

        /// <summary>Why a zone is hot, and the game's own controls that act on that kind of lane (TrafficCause).</summary>
        void Cause(VisualElement parent, GameState s, string id)
        {
            var c = TrafficCause.ZoneCause(s, id);
            if (c == null) return;
            // TrafficSection .cause: a white box with an ink-100 line; the headline bold in ink, the lines in ink-600, what
            // can be done in ink-800 with a bold blue Open, a caution in amber-700
            var box = new VisualElement();
            box.style.marginTop = 2;
            box.style.marginBottom = 6;
            Ui.Pad(box, 8, 10);
            StylePb.Box(box, Theme.Paper, Theme.Ink100, Theme.RadiusMd);
            Label Line(string text, Color color, bool bold = false, int size = Theme.FsCaption)
            {
                var l = Ui.T(text, size, color, bold);
                l.style.marginTop = 4;
                box.Add(l);
                return l;
            }
            Line(c.headline, Theme.Ink900, true, Theme.FsMeta).style.marginTop = 0;
            Line(c.figures, Theme.Ink600);
            Line(c.trend, Theme.Ink600);
            if (!string.IsNullOrEmpty(c.now)) Line(c.now, Theme.Ink600);
            if (c.state == LaneState.blocked || c.state == LaneState.flowing)
            {
                var actions = new VisualElement();
                actions.style.marginTop = 4;
                foreach (var a in c.actions)
                {
                    var r = Ui.Row(6, false);
                    r.style.marginTop = 3;
                    var text = Ui.T(a.text, Theme.FsCaption, Theme.Ink800);
                    Button open = null;
                    if (a.tab != null)
                    {
                        var tab = (HudTab)Enum.Parse(typeof(HudTab), a.tab.Value.ToString());
                        open = Link("Open", () => OpenTab(tab), null, Theme.FsCaption);
                        Ui.Pad(open, 0, 2);
                    }
                    Ui.Kids(r, Ui.T("•", Theme.FsCaption, Theme.Ink800, false, false), Ui.Grow(text), open);
                    actions.Add(r);
                }
                box.Add(actions);
            }
            if (!string.IsNullOrEmpty(c.caution)) Line(c.caution, Theme.Amber700);
            Line("An observation of the last hours, not a promise: the heat map shows where forklifts waited; it changes no rule.", Theme.Ink600);
            parent.Add(box);
        }

        /// <summary>Heat map zones named on the floor at most (the busiest).</summary>
        const int HEAT_LABELS = 4;

        /// <summary>The heat map's busy zones, by name and band, so the band never rests on colour alone (the original worldLabels' view.heat).</summary>
        static IEnumerable<LabelSpec> HeatLabels(WorldView view)
        {
            var zones = view != null ? view.HeatZones : null;
            if (zones == null) yield break;
            // the busiest few only (the zones come busiest first): more would bury the trucks and forklifts under labels
            for (int i = 0; i < zones.Count && i < HEAT_LABELS; i++)
            {
                var z = zones[i];
                if (z.band < 2) continue;
                double waited = JsMath.Round(z.queuedMin + z.jobsMin);
                yield return new LabelSpec
                {
                    key = $"heat:{z.id}",
                    title = z.label,
                    sub = $"{TrafficViews.HEAT_LABEL[z.band]} · {Js.S(waited)} min held up",
                    tone = z.band >= 3 ? LabelTone.bad : LabelTone.warn,
                    pos = WorldView.W((z.x0 + z.x1) / 2, FLOOR_Y + 0.6, (z.z0 + z.z1) / 2),
                    compact = true,
                };
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Performance: Finances, the site office, recent transactions and previous days

        static string RepLabel(double r) => r >= 85 ? "Excellent" : r >= 70 ? "Good" : r >= 50 ? "Fair" : r >= 30 ? "Poor" : "Critical";

        void FinancesSection(VisualElement c, GameState s, PerfView p)
        {
            // the lines and their notes come from Sim/UiModel (FinanceViews.Today): the day's counters as Views.Perf has them,
            // the purchases and rewards the overlays' tally counts as their ledger lines arrive (moneyTally), and the late
            // penalties at risk on the shipments running late
            var f = FinanceViews.Today(s, p, moneyTally.Today(s), FinanceViews.PenaltiesAtRisk(s), runner?.Net?.sites.Count ?? 1);
            double cash = JsMath.Round(s.economy.cash);
            var cashSeries = Last30(s.metrics.series, x => JsMath.Round(x.cash));
            var body = Ui.Section(c, "Finances", "today");
            // Panel.module.css .money: a pale blue block (its gradient's middle shade) with a blue-100 line, the cash ExtraBold
            // 24 px over the trend
            var money = Ui.Row(8);
            money.style.alignItems = Align.FlexEnd;
            Ui.Pad(money, 11, 12);
            StylePb.Box(money, StylePb.Money, Theme.Blue100, Theme.RadiusMd);
            var left = new VisualElement();
            left.Add(Ui.T("Cash", Theme.FsCaption, Theme.Ink500, false, false));
            left.Add(AnimatedNumber($"{s.siteId}:cash", cash, n => Format.FmtMoney(JsMath.Round(n)), Theme.FsDisplay));
            Ui.Kids(money, Ui.Grow(left), Sparkline(cashSeries, cash < 0 ? Tone.bad : Tone.info, 120, 34));
            body.Add(money);
            var kvs = new VisualElement();
            kvs.style.marginTop = 8;
            // .pos and .neg: bold green-700 and red-700 (the reputation lines below use them)
            var pos = Theme.Green700;
            var neg = Theme.Red700;
            // the penalties at risk are in no figure yet: a block of their own under the column
            VisualElement aside = null;
            foreach (var l in f.lines)
            {
                var into = kvs;
                if (l.row == FinanceRow.risk)
                {
                    if (aside == null)
                    {
                        aside = new VisualElement();
                        aside.style.marginTop = 8;
                    }
                    into = aside;
                }
                // a figure in its tone's ink (green-700, red-700, amber-700), plain ink without one; the subtotal and the total
                // bold, the margin's figure bold in ink
                bool strong = l.row == FinanceRow.subtotal || l.row == FinanceRow.total;
                var row = KvRow(into, l.label, l.value, l.tone != null ? Theme.ToneInk(l.tone.Value) : (Color?)null, strong, l.row == FinanceRow.ratio);
                if (l.tip != null) row.tooltip = l.tip;
            }
            body.Add(kvs);
            if (aside != null) body.Add(aside);
            foreach (var note in f.notes)
            {
                var caption = Ui.T(note, Theme.FsCaption, Theme.Ink400);
                caption.style.marginTop = 6;
                body.Add(caption);
            }

            // Panel.module.css .progressBlock: an ink-50 block, the head in ink-500 with the figure bold in ink, the bar, the
            // explanation in ink-400
            var rep = new VisualElement();
            rep.style.marginTop = 10;
            Ui.Pad(rep, 10, 12);
            Ui.Round(rep, Theme.RadiusMd);
            rep.style.backgroundColor = Theme.Ink50;
            var rh = Ui.Row();
            Ui.Kids(rh, Ui.Grow(Ui.T("Reputation", Theme.FsMeta, Theme.Ink500)), Ui.T($"{Js.S(p.reputation)}/100 · {RepLabel(p.reputation)}", Theme.FsMeta, Theme.Ink900, true, false));
            rep.Add(rh);
            var bar = Ui.Bar(p.reputation / 100, p.reputation >= 60 ? Tone.good : p.reputation >= 40 ? Tone.warn : Tone.bad, -1, 6);
            bar.style.marginTop = 6;
            bar.tooltip = "Reputation";
            rep.Add(bar);
            var why = Ui.T("It settles a little above your on-time share: each shipment on time adds less the higher it is, while late or short loads, trucks queued on the road and damaged goods cost it. Better reputation brings bigger, better-paid contracts and opens new sites.", Theme.FsCaption, Theme.Ink400);
            why.style.marginTop = 6;
            rep.Add(why);
            var moved = Views.ReputationToday(s);
            if (moved.Count > 0)
            {
                var list = new VisualElement();
                list.style.marginTop = 8;
                list.Add(Ui.T("What moved it today", Theme.FsCaption, Theme.Ink500, false, false));
                for (int i = 0; i < moved.Count && i < 4; i++)
                {
                    var r = moved[i];
                    KvRow(list, r.label, $"{(r.change > 0 ? "+" : "−")}{Js.Fixed(Math.Abs(r.change), 1)}", r.change > 0 ? pos : neg);
                }
                rep.Add(list);
            }
            body.Add(rep);
        }

        void OfficeSection(VisualElement c, GameState s)
        {
            var office = StaffViews.OfficeOf(s);
            if (!office.staffed) return;
            var pos = Theme.Green700;
            var section = Ui.Section(c, "Site office", "today");
            // the figures' rows (Panel.module.css .kvs, 8 px under the heading)
            var body = new VisualElement();
            body.style.marginTop = 8;
            section.Add(body);
            KvRow(body, "Penalties, claims & detention disputed", Format.FmtMoney(office.disputedToday, true), office.disputedToday != 0 ? pos : (Color?)null);
            KvRow(body, "Running costs negotiated down", Format.FmtMoney(office.costSavedToday, true), office.costSavedToday != 0 ? pos : (Color?)null);
            KvRow(body, "Stock records fixed from the system", Js.S(office.recordsFixedToday), null, false, true);
            if (office.rows.Exists(r => r.role == OfficeRole.logistics && r.count > 0))
            {
                KvRow(body, "Deliveries booked in from shipping notices", Js.S(office.advisedToday), null, false, true);
                KvRow(body, "Paid for tracking on orders", Format.FmtMoney(office.trackingToday, true), office.trackingToday != 0 ? pos : (Color?)null);
            }
            var roles = new VisualElement();
            roles.style.marginTop = 8;
            foreach (var r in office.rows)
            {
                if (r.count <= 0) continue;
                // .tileSub: 12 px in ink-400, the role in bold
                var l = Ui.T($"<b>{(r.count == 1 ? r.label : $"{r.count} {Office.RoleWords(r.plural)}")}:</b> {r.text}", Theme.FsCaption, Theme.Ink400);
                l.style.marginTop = 3;
                roles.Add(l);
            }
            body.Add(roles);
        }

        void TransactionsSection(VisualElement c, GameState s)
        {
            var body = Ui.Section(c, "Recent transactions");
            // Panel.module.css .ledger: 13 px rows with an ink-100 rule between them, the time in ink-400 in a 40 px
            // column, the line in ink-700, the amount bold in green or red
            var ledger = new VisualElement();
            ledger.style.marginTop = 6;
            body.Add(ledger);
            var rows = Views.LedgerRows(s, 7);
            if (rows.Count == 0) Ui.Add(ledger, "No transactions yet.", Theme.FsCaption, Theme.Ink400);
            foreach (var l in rows)
            {
                var r = Ui.Row(8, false);
                r.style.paddingTop = 5;
                r.style.paddingBottom = 5;
                StylePb.RuleAbove(r, ledger);
                var time = Ui.T(l.t, Theme.FsMeta, Theme.Ink400, false, false);
                time.style.width = 40;
                time.style.flexShrink = 0;
                Ui.Kids(r, time, Ui.Grow(Ui.T(l.label, Theme.FsMeta, Theme.Ink700)), Ui.T(Format.FmtMoney(l.amount, true), Theme.FsMeta, l.amount >= 0 ? Theme.Green700 : Theme.Red700, true, false));
                ledger.Add(r);
            }
            // the ledger's cap, said where its lines are shown (Helpers.AddLedger keeps its newest FinanceViews.LEDGER_CAP)
            if (rows.Count > 0)
            {
                var cap = Ui.T(FinanceViews.LedgerNote(), Theme.FsCaption, Theme.Ink400);
                cap.style.marginTop = 6;
                body.Add(cap);
            }
        }

        void PreviousDaysSection(VisualElement c, GameState s)
        {
            var all = s.economy.days;
            if (all.Count == 0) return;
            var body = Ui.Section(c, "Previous days", "net result per day");
            var chart = DaysChart(s, out var tip);
            if (chart != null) body.Add(chart);
            // Panel.module.css .days: the heads SemiBold 12 px in ink-400, the cells 13 px in ink-700 with an ink-100 rule above
            // each row, the net and a late count bold in green or red
            var table = new VisualElement();
            Label Cell(string text, float width, Color color, bool head = false, bool grow = false, string tip = null, bool strong = false)
            {
                var l = StylePb.Text(text, head ? Theme.FsCaption : Theme.FsMeta, color, head ? 600 : strong ? 700 : 400, false);
                if (grow) Ui.Grow(l);
                else l.style.width = width;
                l.style.unityTextAlign = grow ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
                if (tip != null) l.tooltip = tip;
                return l;
            }
            var hr = Ui.Row(4);
            hr.style.paddingTop = 4;
            hr.style.paddingBottom = 4;
            var th = Theme.Ink400;
            Ui.Kids(hr, Cell("Day", 0, th, true, true), Cell("Revenue", 66, th, true), Cell("All costs", 66, th, true, false, "Costs plus penalties, claims and detention"), Cell("Net", 66, th, true), Cell("Shipped", 52, th, true), Cell("Late", 36, th, true));
            table.Add(hr);
            var td = Theme.Ink700;
            for (int i = all.Count - 1; i >= 0 && i >= all.Count - 7; i--)
            {
                var d = all[i];
                double dayNet = d.revenue - d.costs - d.penalties;
                var r = Ui.Row(4);
                r.style.paddingTop = 5;
                r.style.paddingBottom = 5;
                r.style.borderTopWidth = 1;
                r.style.borderTopColor = Theme.Ink100;
                Ui.Kids(r, Cell($"Day {d.day}", 0, td, false, true), Cell(Format.FmtMoney(d.revenue), 66, td), Cell(Format.FmtMoney(d.costs + d.penalties), 66, td),
                    Cell(Format.FmtMoney(dayNet, true), 66, dayNet >= 0 ? Theme.Green700 : Theme.Red700, false, false, null, true), Cell(Js.S(d.shipments), 52, td),
                    Cell(Js.S(d.late), 36, d.late > 0 ? Theme.Red700 : td, false, false, null, d.late > 0));
                table.Add(r);
                // a row opens that day's report card again (any day still on record: HudOverlays.OpenDayReport)
                int dayNo = d.day;
                StylePa.Click(r, () => OpenDayReport(dayNo), $"Open the day {dayNo} report", Theme.Blue50);
            }
            body.Add(table);
            // the chart's tip goes after the table, so it draws over what follows the chart
            if (tip != null) body.Add(tip);
        }

        /// <summary>A clean axis value at or above v: 1, 2, 2.5 or 5 times a power of ten.</summary>
        static double NiceCeil(double v)
        {
            if (v <= 0) return 0;
            double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
            foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (m * p >= v) return m * p;
            return 10 * p;
        }

        /// <summary>An axis value in round thousands: $20k, −$2.5k.</summary>
        static string AxisLabel(double v)
        {
            if (v == 0) return "0";
            double a = Math.Abs(v);
            string text = a >= 1000 ? $"${(a / 1000).ToString("#,##0.#", System.Globalization.CultureInfo.GetCultureInfo("en-US"))}k" : $"${Js.S(a)}";
            return v < 0 ? $"−{text}" : text;
        }

        /// <summary>
        /// The site's net result for each of the last 14 days, profit above the line and loss below it, with the day's
        /// figures on hover (DaysChart). The table under it carries the same numbers. Null with fewer than two days.
        /// </summary>
        VisualElement DaysChart(GameState s, out VisualElement tipOut)
        {
            const float H = 116, TOP = 8, BOTTOM = 18, LEFT = 34, MAX_BAR = 16, R = 4, TIP_ROOM = 70;
            tipOut = null;
            var src = s.economy.days;
            var days = new List<(int day, double net, int shipments, int late)>();
            for (int i = Math.Max(0, src.Count - 14); i < src.Count; i++)
            {
                var d = src[i];
                days.Add((d.day, JsMath.Round(d.revenue - d.costs - d.penalties), d.shipments, d.late));
            }
            if (days.Count < 2) return null;
            if (daysHover >= days.Count) daysHover = -1;
            double hiMax = 0, loMax = 0;
            foreach (var d in days)
            {
                hiMax = Math.Max(hiMax, d.net);
                loMax = Math.Max(loMax, -d.net);
            }
            double hi = NiceCeil(hiMax), lo = -NiceCeil(loMax);
            double span = hi - lo;
            if (span == 0) span = 1;
            float plotH = H - TOP - BOTTOM;
            float Y(double v) => (float)(TOP + (hi - v) / span * plotH);
            float baseY = Y(0);
            var wrap = new VisualElement();
            wrap.style.height = H;
            wrap.style.marginTop = 2;
            wrap.style.marginBottom = 8;
            // the zero line always (also when every day is a loss); the top and bottom values only where their labels clear it
            var ticks = new List<double> { 0 };
            foreach (var v in new[] { hi, lo }) if (v != 0 && Math.Abs(Y(v) - baseY) >= 12) ticks.Add(v);
            // DaysChart .tick: SemiBold 11 px in ink-400
            foreach (var v in ticks)
            {
                var l = StylePb.Text(AxisLabel(v), Theme.FsXs, Theme.Ink400, 600, false);
                l.pickingMode = PickingMode.Ignore;
                l.style.position = Position.Absolute;
                l.style.left = 0;
                l.style.width = LEFT - 6;
                l.style.top = Y(v) - 7;
                l.style.unityTextAlign = TextAnchor.MiddleRight;
                wrap.Add(l);
            }
            var firstLabel = StylePb.Text($"Day {days[0].day}", Theme.FsXs, Theme.Ink400, 600, false);
            var lastLabel = StylePb.Text($"Day {days[days.Count - 1].day}", Theme.FsXs, Theme.Ink400, 600, false);
            foreach (var l in new[] { firstLabel, lastLabel })
            {
                l.pickingMode = PickingMode.Ignore;
                l.style.position = Position.Absolute;
                l.style.top = H - 14;
                l.style.translate = new Translate(Length.Percent(-50), 0);
                wrap.Add(l);
            }
            // the tip goes on the section's body after the table (PreviousDaysSection), so it draws over what follows the chart
            var tip = new VisualElement { pickingMode = PickingMode.Ignore };
            tipOut = tip;
            // DaysChart .tip: ink-900 with white text, the day ExtraBold, the figures SemiBold in ink-200
            tip.style.position = Position.Absolute;
            tip.style.backgroundColor = Theme.Ink900;
            Ui.Round(tip, 8);
            Ui.Pad(tip, 6, 9);
            tip.style.display = DisplayStyle.None;
            var tipDay = StylePb.Text("", Theme.FsCaption, Theme.Paper, 800, false);
            var tipNet = StylePb.Text("", Theme.FsCaption, Theme.Ink200, 600, false);
            var tipShip = StylePb.Text("", Theme.FsCaption, Theme.Ink200, 600, false);
            tip.Add(tipDay);
            tip.Add(tipNet);
            tip.Add(tipShip);
            // the panel body's width until the chart has been laid out
            float W() => wrap.contentRect.width > 0 ? wrap.contentRect.width : 446;
            float Slot() => (W() - LEFT) / days.Count;
            void Place()
            {
                float w = W(), slot = Slot();
                float bw = Math.Min(MAX_BAR, slot - 2);
                firstLabel.style.left = LEFT + (slot - bw) / 2 + bw / 2;
                lastLabel.style.left = LEFT + (days.Count - 1) * slot + (slot - bw) / 2 + bw / 2;
                // no figures until the chart is laid out in the panel (the tip is placed from where the chart is)
                if (daysHover < 0 || daysHover >= days.Count || wrap.panel == null || float.IsNaN(wrap.layout.height) || wrap.layout.height <= 0)
                {
                    tip.style.display = DisplayStyle.None;
                    return;
                }
                var h = days[daysHover];
                tipDay.text = $"Day {h.day}";
                tipNet.text = $"{Format.FmtMoney(h.net, true)} net";
                tipShip.text = $"{h.shipments} shipped{(h.late != 0 ? $", {h.late} late" : "")}";
                tip.style.display = DisplayStyle.Flex;
                float pct = Mathf.Min(80, Mathf.Max(20, (LEFT + (daysHover + 0.5f) * slot) / w * 100));
                tip.style.left = Length.Percent(pct);
                // above the chart unless the scrolling panel would cut it off there
                var view = panelScroll != null ? panelScroll.contentViewport.worldBound : new Rect();
                bool below = panelScroll != null && wrap.worldBound.yMin - view.yMin < TIP_ROOM;
                var at = wrap.layout;
                if (below)
                {
                    tip.style.top = at.yMax + 6;
                    tip.style.translate = new Translate(Length.Percent(-50), 0);
                }
                else
                {
                    tip.style.top = at.yMin - 6;
                    tip.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
                }
            }
            wrap.generateVisualContent += mgc =>
            {
                var p = mgc.painter2D;
                float w = W(), slot = Slot();
                float bw = Math.Min(MAX_BAR, slot - 2);
                p.lineWidth = 1;
                foreach (var v in ticks)
                {
                    // .zero in ink-300, .grid in ink-100
                    p.strokeColor = v == 0 ? Theme.Ink300 : Theme.Ink100;
                    p.BeginPath();
                    p.MoveTo(new Vector2(LEFT, Y(v)));
                    p.LineTo(new Vector2(w, Y(v)));
                    p.Stroke();
                }
                for (int i = 0; i < days.Count; i++)
                {
                    var d = days[i];
                    if (d.net == 0) continue;
                    float x = LEFT + i * slot + (slot - bw) / 2;
                    float y = Y(d.net);
                    var col = d.net > 0 ? Blue500 : Red500;
                    p.fillColor = daysHover < 0 || daysHover == i ? col : Alpha(col, 0.45f);
                    // a bar from the baseline to y, rounded only at its data end (top when positive, bottom when negative)
                    float hgt = Math.Abs(baseY - y);
                    float r = Math.Min(R, Math.Min(bw / 2, hgt));
                    p.BeginPath();
                    p.MoveTo(new Vector2(x, baseY));
                    if (y <= baseY)
                    {
                        p.LineTo(new Vector2(x, y + r));
                        p.QuadraticCurveTo(new Vector2(x, y), new Vector2(x + r, y));
                        p.LineTo(new Vector2(x + bw - r, y));
                        p.QuadraticCurveTo(new Vector2(x + bw, y), new Vector2(x + bw, y + r));
                    }
                    else
                    {
                        p.LineTo(new Vector2(x, y - r));
                        p.QuadraticCurveTo(new Vector2(x, y), new Vector2(x + r, y));
                        p.LineTo(new Vector2(x + bw - r, y));
                        p.QuadraticCurveTo(new Vector2(x + bw, y), new Vector2(x + bw, y - r));
                    }
                    p.LineTo(new Vector2(x + bw, baseY));
                    p.ClosePath();
                    p.Fill();
                }
            };
            // the whole column answers the pointer, not just the bar
            wrap.RegisterCallback<PointerMoveEvent>(e =>
            {
                float lx = e.localPosition.x;
                int i = lx < LEFT ? -1 : Mathf.FloorToInt((lx - LEFT) / Slot());
                if (i >= days.Count || e.localPosition.y > H - BOTTOM) i = -1;
                if (i == daysHover) return;
                daysHover = i;
                wrap.MarkDirtyRepaint();
                Place();
            });
            wrap.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (wrap.panel == null || daysHover < 0) return;
                daysHover = -1;
                wrap.MarkDirtyRepaint();
                Place();
            });
            wrap.RegisterCallback<GeometryChangedEvent>(_ => Place());
            // the panel is rebuilt under a still pointer, so a leave can be missed: put the figures away once it is off the chart
            wrap.schedule.Execute(() =>
            {
                if (daysHover < 0 || wrap.panel == null) return;
                var mouse = Mouse.current;
                if (mouse == null) return;
                var m = mouse.position.ReadValue();
                var at = RuntimePanelUtils.ScreenToPanel(wrap.panel, new Vector2(m.x, Screen.height - m.y));
                if (wrap.worldBound.Contains(at)) return;
                daysHover = -1;
                wrap.MarkDirtyRepaint();
                Place();
            }).Every(120);
            Place();
            return wrap;
        }
    }
}
