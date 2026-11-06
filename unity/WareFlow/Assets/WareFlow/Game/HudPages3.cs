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
        // Colours of the original's tokens (styles/tokens.css) that the sections use

        static readonly Color Blue600 = Palette.Hex("#2554e8");
        static readonly Color Blue500 = Palette.Hex("#3b6cf0");
        static readonly Color Blue300 = Palette.Hex("#8fb1ff");
        static readonly Color Amber500 = Palette.Hex("#f0a020");
        static readonly Color Violet500 = Palette.Hex("#6d5ce0");
        static readonly Color Red500 = Palette.Hex("#e0483e");
        static readonly Color Green500 = Palette.Hex("#1f9d62");
        static readonly Color Ink600 = Palette.Hex("#45527a");
        static readonly Color Ink300 = Palette.Hex("#a7b0c6");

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
            var b = Ui.Btn("", onClick, primary, enabled, tooltip);
            var r = Ui.Row(5);
            r.pickingMode = PickingMode.Ignore;
            var t = Ui.T(text, 12, enabled ? Ui.Ink : Ui.Faint, false, false);
            t.pickingMode = PickingMode.Ignore;
            Ui.Kids(r, Icon(icon, 13, enabled ? Ui.Ink : Ui.Faint), t);
            b.Add(r);
            return b;
        }

        /// <summary>A label and a value on one line (the original's ledger-style Row).</summary>
        static VisualElement KvRow(VisualElement parent, string label, string value, Color? color = null, bool bold = false, bool boldValue = false)
        {
            var r = Ui.Row();
            r.style.marginTop = 3;
            var a = Ui.T(label, 12, bold ? Ui.Ink : Ui.Muted, bold);
            Ui.Kids(r, Ui.Grow(a), Ui.T(value, 12, color ?? Ui.Ink, bold || boldValue, false));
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

        /// <summary>A number that counts to its new value over 0.65 s and, unless `flash` is off, shows green or red for 0.9 s.</summary>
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
            var l = Ui.T(format(a.shown), size, Ui.Ink, true, false);
            void Tick()
            {
                float k = Mathf.Clamp01((Time.unscaledTime - a.start) / 0.65f);
                double e = 1 - Math.Pow(1 - k, 3);
                a.shown = k >= 1 ? a.to : a.from + (a.to - a.from) * e;
                l.text = format(a.shown);
                l.style.color = Time.unscaledTime < a.flashUntil ? Ui.ToneColor(a.dir > 0 ? Tone.good : Tone.bad) : Ui.Ink;
            }
            Tick();
            l.schedule.Execute(Tick).Every(16).Until(() => Time.unscaledTime > a.start + 0.7f && Time.unscaledTime > a.flashUntil + 0.05f);
            return l;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Icons (lucide's, as the original HUD draws them), stroked on a 24-unit grid

        /// <summary>An icon in a colour, `size` pixels square.</summary>
        static VisualElement Icon(string name, float size, Color color, float stroke = 2f)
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
                p.strokeColor = color;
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
            var c = Ui.ToneColor(tone);
            var t = new VisualElement { pickingMode = PickingMode.Ignore };
            t.style.width = size;
            t.style.height = size;
            t.style.flexShrink = 0;
            t.style.alignItems = Align.Center;
            t.style.justifyContent = Justify.Center;
            t.style.backgroundColor = Alpha(c, 0.16f);
            Ui.Round(t, size * 0.24f);
            t.Add(Icon(icon, iconSize, c));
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
            var c = Ui.ToneColor(tone);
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
                    p.fillColor = Alpha(c, 0.14f);
                    p.BeginPath();
                    p.MoveTo(pts[0]);
                    for (int i = 1; i < pts.Length; i++) p.LineTo(pts[i]);
                    p.LineTo(new Vector2(width, height));
                    p.LineTo(new Vector2(0, height));
                    p.ClosePath();
                    p.Fill();
                }
                p.strokeColor = c;
                p.lineWidth = 1.6f;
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

        /// <summary>A tinted block with a coloured edge, as the original's day target and peak cards.</summary>
        static VisualElement TintBlock(Color edge)
        {
            var b = new VisualElement();
            b.style.marginTop = 14;
            b.style.backgroundColor = Ui.Card;
            Ui.Round(b, 8);
            b.style.paddingTop = 9;
            b.style.paddingBottom = 10;
            b.style.paddingLeft = 11;
            b.style.paddingRight = 11;
            Border(b, 1, Alpha(edge, 0.25f));
            b.style.borderLeftWidth = 4;
            b.style.borderLeftColor = edge;
            return b;
        }

        static VisualElement Badge(string icon, Color c)
        {
            var b = new VisualElement { pickingMode = PickingMode.Ignore };
            b.style.width = 22;
            b.style.height = 22;
            b.style.flexShrink = 0;
            b.style.alignItems = Align.Center;
            b.style.justifyContent = Justify.Center;
            b.style.backgroundColor = Alpha(c, 0.2f);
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
            var edge = coming ? Violet500 : Blue500;
            var box = TintBlock(edge);
            var head = Ui.Row(7);
            Ui.Kids(head, Badge("gift", coming ? Palette.Hex("#a99bff") : Blue300), Ui.Grow(Ui.T($"{title} {Col($"· {v.span}", Ui.Muted)}", 12, Ui.Ink, true)));
            box.Add(head);
            var text = Ui.T(v.volumeText, 11, Ui.Muted);
            text.style.marginTop = 6;
            box.Add(text);
            if (!coming)
            {
                var row = new VisualElement();
                row.style.marginTop = 8;
                row.Add(Ui.T($"Day {v.dayIndex} of {v.days} <b>{v.daysLeft}</b> {(v.daysLeft == 1 ? "day" : "days")} left", 12, Ui.Muted));
                var bar = Ui.Bar(Math.Min(1, (double)v.dayIndex / v.days), Tone.info, -1, 4);
                bar.style.marginTop = 4;
                bar.tooltip = "How far through the peak season";
                row.Add(bar);
                box.Add(row);
                var figures = Ui.Row(6, false);
                figures.style.marginTop = 8;
                VisualElement Figure(string dt, string dd, Color? color = null)
                {
                    var f = new VisualElement();
                    f.style.flexGrow = 1;
                    f.style.flexBasis = 0;
                    f.Add(Ui.T(dt, 10, Ui.Faint, true, false));
                    f.Add(Ui.T(dd, 14, color ?? Ui.Ink, true, false));
                    return f;
                }
                Ui.Kids(figures,
                    Figure("Shipped", Format.FmtInt(v.shipments)),
                    Figure("On time", v.onTime == null ? "–" : $"{Js.S(JsMath.Round(v.onTime.Value * 100))}%", v.onTime != null && v.onTime.Value < 0.9 ? Ui.ToneColor(Tone.bad) : (Color?)null),
                    Figure("Revenue", Format.FmtMoney(v.revenue, false, true)));
                box.Add(figures);
            }
            var crews = new VisualElement();
            crews.style.marginTop = 9;
            crews.style.paddingTop = 8;
            crews.style.borderTopWidth = 1;
            crews.style.borderTopColor = Ui.Line;
            var top = Ui.Row(6);
            Button Step(string icon, string hint, bool enabled, Action run)
            {
                var b = Ui.Btn("", run, false, enabled, hint);
                b.style.width = 24;
                b.style.height = 24;
                Ui.Pad(b, 0, 0);
                b.style.alignItems = Align.Center;
                b.style.justifyContent = Justify.Center;
                Border(b, 1, new Color(1, 1, 1, 0.14f));
                if (!enabled) b.style.opacity = 0.4f;
                b.Add(Icon(icon, 13, Ui.Ink));
                return b;
            }
            var count = Ui.T(Js.S(v.crews), 13, Ui.Ink, true, false);
            count.style.minWidth = 14;
            count.style.unityTextAlign = TextAnchor.MiddleCenter;
            Ui.Kids(top, Ui.Grow(Ui.T("Agency crews", 12, Ui.Ink, true)),
                Step("minus", "One agency crew fewer", v.crews > 0, () => Set(v.crews - 1)), count,
                Step("plus", "One agency crew more", v.crews < v.maxCrews, () => Set(v.crews + 1)));
            crews.Add(top);
            var note = Ui.T($"Each adds {v.crewAdds}{(v.crewCostPerDay > 0 ? $", about {Format.FmtMoney(v.crewCostPerDay)} a day" : "")}. Rookies at a {Js.S(JsMath.Round((1.25 - 1) * 100))}% premium, released when the peak is over.", 10, Ui.Muted);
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
            var edge = met ? Green500 : Amber500;
            var box = TintBlock(edge);
            var head = Ui.Row(7);
            VisualElement streak = null;
            if (d.streak > 0)
            {
                var sr = Ui.Row(3);
                sr.style.backgroundColor = Alpha(Amber500, 0.18f);
                Ui.Round(sr, 9);
                Ui.Pad(sr, 1, 7);
                sr.tooltip = $"{d.streak} days in a row: the reward is {Js.S(bonus)}% higher";
                Ui.Kids(sr, Icon("flame", 13, Amber500), Ui.T(Js.S(d.streak), 11, Amber500, true, false));
                streak = sr;
            }
            Ui.Kids(head, Badge("calendar-clock", met ? Palette.Hex("#34c37f") : Amber500), Ui.Grow(Ui.T($"Day {d.day} target {Col($"· {Daily.DAILY_KIND_NAME[kind]}", Ui.Muted)}", 12, Ui.Ink, true)), streak);
            box.Add(head);
            string rewardText = met ? $"{Format.FmtMoney(d.reward)} at midnight" : Format.FmtMoney(d.reward);
            var row = new VisualElement();
            row.style.marginTop = 8;
            var foot = Ui.Row(8);
            foot.style.marginTop = 7;
            if (kind == DailyKind.profit)
            {
                row.Add(Ui.T($"Net today <b>{Format.FmtMoney(p.net)}</b> / {Format.FmtMoney(netTarget)}", 12, Ui.Muted));
                var bar = Ui.Bar(Math.Max(0, Math.Min(1, p.net / Math.Max(1, netTarget))), p.net >= netTarget ? Tone.good : Tone.info, -1, 4);
                bar.tooltip = "Net result towards the day's target";
                bar.style.marginTop = 4;
                row.Add(bar);
                Ui.Kids(foot, Ui.Grow(Ui.T("Revenue less wages, costs and penalties", 11, Ui.Faint)), Ui.T(rewardText, 11, Ui.Ink, true, false));
            }
            else
            {
                row.Add(Ui.T($"Shipments <b>{p.shipments}</b> / {d.shipments}", 12, Ui.Muted));
                var bar = Ui.Bar(Math.Min(1, (double)p.shipments / Math.Max(1, d.shipments)), p.shipments >= d.shipments ? Tone.good : Tone.info, -1, 4);
                bar.tooltip = "Shipments towards the day's target";
                bar.style.marginTop = 4;
                row.Add(bar);
                var share = Ui.T($"{Js.S(JsMath.Round(onTime * 100))}% on time {Col($"(need {Js.S(JsMath.Round(need * 100))}%)", Ui.Faint)}", 11, Ui.ToneColor(onTimeOk ? Tone.good : Tone.bad), true);
                Ui.Kids(foot, Ui.Grow(share), Ui.T(rewardText, 11, Ui.Ink, true, false));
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
                () => Select(new EntityRef(EntityKind.tractor, id)), selected?.kind == EntityKind.tractor, Tone.good, null, Icon("tractor", 13, Ui.ToneColor(Tone.info)));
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
                var meta = Ui.Row(0);
                if (!string.IsNullOrEmpty(view.truckId))
                {
                    string tid = view.truckId;
                    var link = Ui.T(tid, 11, Ui.Ink, true, false);
                    Ui.Clickable(link, () => Select(new EntityRef(EntityKind.truck, tid)));
                    meta.Add(link);
                    meta.Add(Ui.T(" · ", 11, Ui.Faint, false, false));
                }
                meta.Add(Ui.T(view.carrier ?? "", 11, Ui.Faint, false, false));
                aside = meta;
            }
            var body = SectionWith(c, "Shipment tracking", aside);
            if (view == null)
            {
                var empty = Ui.T("No shipments yet.", 12, Ui.Muted);
                empty.style.paddingTop = 8;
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

            var card = Ui.Row(4);
            card.style.marginTop = 8;
            card.style.paddingTop = 6;
            card.style.paddingBottom = 6;
            card.style.paddingLeft = 6;
            card.style.paddingRight = 4;
            Ui.Round(card, 12);
            card.style.backgroundColor = Ui.Card;
            Border(card, 1, Ui.Line);
            var main = Ui.Row(9);
            Ui.Pad(main, 4, 4);
            Ui.Round(main, 10);
            var thumb = new VisualElement { pickingMode = PickingMode.Ignore };
            thumb.style.width = 40;
            thumb.style.height = 40;
            thumb.style.flexShrink = 0;
            thumb.style.alignItems = Align.Center;
            thumb.style.justifyContent = Justify.Center;
            Ui.Round(thumb, 10);
            var tint = view.type == ShipmentType.inbound ? Blue500 : Violet500;
            thumb.style.backgroundColor = Alpha(tint, 0.2f);
            thumb.Add(Icon("truck", 20, view.type == ShipmentType.inbound ? Blue300 : Palette.Hex("#a99bff")));
            var text = new VisualElement();
            var idRow = Ui.Row(6);
            idRow.style.flexWrap = Wrap.Wrap;
            idRow.Add(Ui.T($"#{view.id}", 13, Ui.Ink, true, false));
            if (view.priority != Priority.standard)
            {
                var prio = Ui.T(view.priority.ToString().ToUpperInvariant(), 9, Amber500, true, false);
                prio.style.backgroundColor = Alpha(Amber500, 0.18f);
                Ui.Round(prio, 4);
                Ui.Pad(prio, 1, 5);
                prio.style.letterSpacing = 0.6f;
                Ui.Kids(idRow, prio);
            }
            Ui.Kids(idRow, Ui.Chip(view.status, view.tone));
            text.Add(idRow);
            var route = Ui.T(view.route, 11, Ui.Muted, false, false);
            route.style.overflow = Overflow.Hidden;
            route.style.textOverflow = TextOverflow.Ellipsis;
            route.tooltip = view.route;
            route.style.marginTop = 2;
            text.Add(route);
            var detail = Ui.T($"{view.siteCode} · {view.detail} · {view.pallets}{(!string.IsNullOrEmpty(view.lostTotal) ? $" · lost {view.lostTotal}" : "")}", 11, view.late ? Ui.ToneColor(Tone.bad) : Ui.Muted, view.late);
            if (!string.IsNullOrEmpty(view.lost)) detail.tooltip = $"Time lost: {view.lost}";
            detail.style.marginTop = 2;
            text.Add(detail);
            Ui.Kids(main, thumb, Ui.Grow(text));
            string sid = view.id;
            Ui.Clickable(main, () => Select(new EntityRef(EntityKind.shipment, sid), false), "Show shipment details");
            var nav = new VisualElement();
            nav.style.alignItems = Align.Center;
            nav.style.flexShrink = 0;
            Button Arrow(string icon, string hint, int dir)
            {
                var b = Ui.Btn("", () => StepTo(dir), false, true, hint);
                b.style.width = 26;
                b.style.height = 22;
                Ui.Pad(b, 0, 0);
                b.style.alignItems = Align.Center;
                b.style.justifyContent = Justify.Center;
                b.style.backgroundColor = new Color(0, 0, 0, 0);
                b.Add(Icon(icon, 14, Ui.Muted));
                return b;
            }
            nav.Add(Arrow("chevron-left", "Previous shipment", -1));
            nav.Add(Ui.T($"{idx + 1}/{list.Count}", 11, Ui.Faint, true, false));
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
                    var label = Ui.T(st.label, 11, st.state == StepState.current ? Ui.ToneColor(Tone.info) : st.state == StepState.done ? Ui.Ink : Ui.Muted, true);
                    label.style.unityTextAlign = TextAnchor.UpperCenter;
                    label.pickingMode = PickingMode.Ignore;
                    t.Add(label);
                    string time = !string.IsNullOrEmpty(st.time) ? st.time : st.state == StepState.pending ? "—" : "";
                    if (time != "")
                    {
                        var tl = Ui.T(time, 11, Ui.Faint, false, false);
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
                    line.style.backgroundColor = new Color(1, 1, 1, 0.12f);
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
                Color iconColor;
                if (st.state == StepState.done)
                {
                    ring.style.backgroundColor = Blue600;
                    iconColor = Color.white;
                }
                else if (st.state == StepState.current)
                {
                    ring.style.backgroundColor = Ui.Panel;
                    Border(ring, 2, Blue600);
                    iconColor = Blue300;
                }
                else
                {
                    ring.style.backgroundColor = new Color(1, 1, 1, 0.08f);
                    iconColor = Ui.Faint;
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
            var m = new VisualElement();
            m.style.width = new Length(48.5f, LengthUnit.Percent);
            m.style.marginTop = 8;
            Ui.Pad(m, 9, 11);
            Ui.Round(m, 6);
            Border(m, 1, Ui.Line);
            m.style.backgroundColor = Ui.Card;
            m.Add(Ui.T(label, 11, Ui.Muted, false, false));
            var v = Ui.Row(4, false);
            v.style.alignItems = Align.FlexEnd;
            v.style.marginTop = 2;
            Ui.Kids(v, Ui.T(value, 20, Ui.Ink, true, false), unit != null ? Ui.T(unit, 11, Ui.Muted, false, false) : null);
            m.Add(v);
            if (series != null && series.Count > 1)
            {
                var sp = Sparkline(series, tone, 128, 22);
                sp.style.marginTop = 2;
                m.Add(sp);
            }
            if (!string.IsNullOrEmpty(sub))
            {
                var s = Ui.T(sub, 11, Ui.Faint);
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
            if (v.rows.Count == 0) Ui.Add(body, "No truck has waited for anything yet today.", 12, Ui.Muted);
            else
            {
                var bar = new VisualElement();
                bar.style.flexDirection = FlexDirection.Row;
                bar.style.height = 10;
                bar.style.overflow = Overflow.Hidden;
                Ui.Round(bar, 5);
                bar.style.backgroundColor = new Color(1, 1, 1, 0.08f);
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
                        seg.style.borderLeftColor = Ui.Panel;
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
                        var l = Ui.T(r.late > 0 ? $"{r.late} late" : "—", 11, r.late > 0 ? Ui.ToneColor(Tone.bad) : Alpha(Ui.Faint, 0.6f), false, false);
                        l.style.minWidth = 46;
                        l.style.unityTextAlign = TextAnchor.MiddleRight;
                        l.tooltip = "Late shipments today with this as the main cause";
                        late = l;
                    }
                    Ui.Kids(line, dot, Ui.Grow(Ui.T(r.label, 12, Ui.Ink)), Ui.T(DelayViews.LostText(r.minutes), 12, Ui.Ink, true, false), late);
                    rows.Add(line);
                }
                body.Add(rows);
            }
            if (v.advice != null)
            {
                var a = v.advice;
                var box = Ui.CardBox(Tone.warn);
                box.style.backgroundColor = Alpha(Ui.ToneColor(Tone.warn), 0.1f);
                box.style.marginTop = 10;
                var r = Ui.Row(8);
                var text = new VisualElement();
                text.Add(Ui.T(a.title, 13, Ui.Ink, true));
                text.Add(Ui.T(a.detail, 12, Ui.Muted));
                Button fix = null;
                if (a.upgrade != null || a.staff == true)
                {
                    bool staff = a.staff == true;
                    fix = Ui.Btn("Fix", () => ShowTab(staff ? HudTab.staff : HudTab.upgrades), false, true, staff ? "Open the Staff tab" : "Open upgrades");
                }
                Ui.Kids(r, Icon("triangle-alert", 16, Ui.ToneColor(Tone.warn)), Ui.Grow(text), fix);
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
            e.style.backgroundColor = Palette.Hex(TrafficViews.HEAT_COLOR[band]);
            Ui.Round(e, 3);
            Border(e, 1, new Color(1, 1, 1, 0.18f));
            e.style.overflow = Overflow.Hidden;
            if (band >= 3)
                e.generateVisualContent += mgc =>
                {
                    var r = e.contentRect;
                    if (!(r.width > 0 && r.height > 0)) return;
                    var p = mgc.painter2D;
                    p.strokeColor = new Color(0, 0, 0, 0.28f);
                    p.lineWidth = 3;
                    p.lineCap = LineCap.Butt;
                    p.BeginPath();
                    // 45° stripes, each cut to the swatch (a painter draws past its element's edges)
                    for (float x = -r.height; x < r.width; x += 7)
                    {
                        float t0 = Mathf.Max(0, -x / r.height), t1 = Mathf.Min(1, (r.width - x) / r.height);
                        if (t1 <= t0) continue;
                        p.MoveTo(new Vector2(x + t0 * r.height, r.height * (1 - t0)));
                        p.LineTo(new Vector2(x + t1 * r.height, r.height * (1 - t1)));
                    }
                    p.Stroke();
                };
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
            var legend = Ui.Row(10);
            legend.style.flexWrap = Wrap.Wrap;
            for (int b = 1; b <= 4; b++)
            {
                var key = Ui.Row(4);
                Ui.Kids(key, HeatSwatch(b, 12, 12), Ui.T(TrafficViews.HEAT_LABEL[b], 11, Ui.Muted, false, false));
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
                    var row = Ui.Row(8);
                    row.style.marginTop = 4;
                    Ui.Pad(row, 6, 8);
                    Ui.Round(row, 6);
                    Border(row, 1, trafficOpen == z.id ? Alpha(Blue300, 0.5f) : Ui.Line);
                    row.style.backgroundColor = Ui.Card;
                    var col = new VisualElement();
                    var top = Ui.Row(8);
                    var name = Ui.T(z.label, 12, Ui.Ink, true, false);
                    name.style.overflow = Overflow.Hidden;
                    name.style.textOverflow = TextOverflow.Ellipsis;
                    Ui.Kids(top, Ui.Grow(name), Ui.Chip(TrafficViews.HEAT_LABEL[z.band], z.tone));
                    col.Add(top);
                    string fig = $"held up {TrafficMinutes(z.queuedMin + z.jobsMin)} · in use {Js.S(JsMath.Round(z.heldPct * 100))}%{(z.kind == TrafficZoneKind.cross ? "" : $" · {Js.S(z.went)} in")}"
                        + (z.before != null ? $" · before: {TrafficViews.HEAT_LABEL[z.before.band].ToLowerInvariant()}, {TrafficMinutes(z.before.queuedMin + z.before.jobsMin)}" : "");
                    var figures = Ui.T(fig, 11, Ui.Muted);
                    figures.style.marginTop = 2;
                    col.Add(figures);
                    Ui.Kids(row, HeatSwatch(z.band, 12, 30), Ui.Grow(col));
                    list.Add(Ui.Clickable(row, () => FrameZone(zone), $"{z.why} Click to see it on the floor and why."));
                    if (trafficOpen == z.id) Cause(list, s, z.id);
                }
                body.Add(list);
            }
            else
            {
                string empty = minutes >= 20 ? "No lane held a forklift or a job up in this time."
                    : minutes != 0 ? $"Collecting: {Js.S(minutes)} min measured so far, too soon to call the lanes clear."
                    : "The lanes are measured from now: the first figures come in ten game minutes.";
                var e = Ui.T(empty, 11, Ui.Faint);
                e.style.marginTop = 8;
                body.Add(e);
            }
            var hint = Ui.T("Held up: forklifts queueing for a lane (or at a junction on the cross aisle) and jobs waiting for room in it. A lane takes one forklift at a time, so when the waiting is in the lanes another forklift adds to the queue rather than clearing it; spreading stock over more aisles, another dock or one forklift per door (Settings) can.", 11, Ui.Faint);
            hint.style.marginTop = 8;
            body.Add(hint);
        }

        /// <summary>Why a zone is hot, and the game's own controls that act on that kind of lane (TrafficCause).</summary>
        void Cause(VisualElement parent, GameState s, string id)
        {
            var c = TrafficCause.ZoneCause(s, id);
            if (c == null) return;
            var box = new VisualElement();
            box.style.marginTop = 2;
            box.style.marginBottom = 6;
            Ui.Pad(box, 8, 10);
            Ui.Round(box, 6);
            Border(box, 1, Ui.Line);
            box.style.backgroundColor = new Color(0, 0, 0, 0.18f);
            Label Line(string text, Color color, bool bold = false, int size = 11)
            {
                var l = Ui.T(text, size, color, bold);
                l.style.marginTop = 4;
                box.Add(l);
                return l;
            }
            Line(c.headline, Ui.Ink, true, 12).style.marginTop = 0;
            Line(c.figures, Ui.Muted);
            Line(c.trend, Ui.Muted);
            if (!string.IsNullOrEmpty(c.now)) Line(c.now, Ui.Muted);
            if (c.state == LaneState.blocked || c.state == LaneState.flowing)
            {
                var actions = new VisualElement();
                actions.style.marginTop = 4;
                foreach (var a in c.actions)
                {
                    var r = Ui.Row(6, false);
                    r.style.marginTop = 3;
                    var text = Ui.T(a.text, 11, Ui.Ink);
                    Button open = null;
                    if (a.tab != null)
                    {
                        var tab = (HudTab)Enum.Parse(typeof(HudTab), a.tab.Value.ToString());
                        open = Ui.Btn("Open", () => OpenTab(tab), false, true, null, 11);
                        open.style.color = Ui.ToneColor(Tone.info);
                        open.style.backgroundColor = new Color(0, 0, 0, 0);
                        Ui.Pad(open, 0, 2);
                    }
                    Ui.Kids(r, Ui.T("•", 11, Ui.Muted, false, false), Ui.Grow(text), open);
                    actions.Add(r);
                }
                box.Add(actions);
            }
            if (!string.IsNullOrEmpty(c.caution)) Line(c.caution, Amber500);
            Line("An observation of the last hours, not a promise: the heat map shows where forklifts waited; it changes no rule.", Ui.Muted);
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
            double net = p.revenueToday - p.costsToday - p.penaltiesToday;
            double cash = JsMath.Round(s.economy.cash);
            var cashSeries = Last30(s.metrics.series, x => JsMath.Round(x.cash));
            var body = Ui.Section(c, "Finances", "today");
            var money = Ui.Row(8);
            Ui.Pad(money, 11, 12);
            Ui.Round(money, 6);
            money.style.backgroundColor = Alpha(Blue500, 0.1f);
            Border(money, 1, Alpha(Blue500, 0.25f));
            var left = new VisualElement();
            left.Add(Ui.T("Cash", 11, Ui.Muted, false, false));
            left.Add(AnimatedNumber($"{s.siteId}:cash", cash, n => Format.FmtMoney(JsMath.Round(n)), 24));
            Ui.Kids(money, Ui.Grow(left), Sparkline(cashSeries, cash < 0 ? Tone.bad : Tone.info, 120, 34));
            body.Add(money);
            var kvs = new VisualElement();
            kvs.style.marginTop = 6;
            var pos = Ui.ToneColor(Tone.good);
            var neg = Ui.ToneColor(Tone.bad);
            KvRow(kvs, "Revenue", Format.FmtMoney(p.revenueToday, true), pos);
            KvRow(kvs, "Staff wages", Format.FmtMoney(-p.wagesToday), neg);
            KvRow(kvs, "Facility, equipment & energy", Format.FmtMoney(-Math.Max(0, p.costsToday - p.wagesToday - p.feesToday)), neg);
            KvRow(kvs, "Fees, repairs & training", Format.FmtMoney(-p.feesToday), p.feesToday != 0 ? neg : (Color?)null);
            KvRow(kvs, "Penalties, claims & detention", Format.FmtMoney(-p.penaltiesToday), p.penaltiesToday != 0 ? neg : (Color?)null);
            KvRow(kvs, "Net today", Format.FmtMoney(net, true), net >= 0 ? pos : neg, true);
            body.Add(kvs);

            var rep = new VisualElement();
            rep.style.marginTop = 10;
            var rh = Ui.Row();
            Ui.Kids(rh, Ui.Grow(Ui.T("Reputation", 12, Ui.Muted)), Ui.T($"{Js.S(p.reputation)}/100 · {RepLabel(p.reputation)}", 12, Ui.Ink, true, false));
            rep.Add(rh);
            var bar = Ui.Bar(p.reputation / 100, p.reputation >= 60 ? Tone.good : p.reputation >= 40 ? Tone.warn : Tone.bad, -1, 6);
            bar.style.marginTop = 4;
            bar.tooltip = "Reputation";
            rep.Add(bar);
            var why = Ui.T("It settles a little above your on-time share: each shipment on time adds less the higher it is, while late or short loads, trucks queued on the road and damaged goods cost it. Better reputation brings bigger, better-paid contracts and opens new sites.", 11, Ui.Faint);
            why.style.marginTop = 4;
            rep.Add(why);
            var moved = Views.ReputationToday(s);
            if (moved.Count > 0)
            {
                var list = new VisualElement();
                list.style.marginTop = 6;
                list.Add(Ui.T("What moved it today", 11, Ui.Muted, false, false));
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
            var pos = Ui.ToneColor(Tone.good);
            var body = Ui.Section(c, "Site office", "today");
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
                var l = Ui.T($"<b>{(r.count == 1 ? r.label : $"{r.count} {Office.RoleWords(r.plural)}")}:</b> {r.text}", 11, Ui.Faint);
                l.style.marginTop = 3;
                roles.Add(l);
            }
            body.Add(roles);
        }

        void TransactionsSection(VisualElement c, GameState s)
        {
            var body = Ui.Section(c, "Recent transactions");
            var rows = Views.LedgerRows(s, 7);
            if (rows.Count == 0) Ui.Add(body, "No transactions yet.", 11, Ui.Faint);
            foreach (var l in rows)
            {
                var r = Ui.Row();
                r.style.marginTop = 3;
                Ui.Kids(r, Ui.T(l.t, 11, Ui.Faint, false, false), Ui.Grow(Ui.T(l.label, 12, Ui.Ink)), Ui.T(Format.FmtMoney(l.amount, true), 12, Ui.ToneColor(l.amount >= 0 ? Tone.good : Tone.bad), true, false));
                body.Add(r);
            }
        }

        void PreviousDaysSection(VisualElement c, GameState s)
        {
            var all = s.economy.days;
            if (all.Count == 0) return;
            var body = Ui.Section(c, "Previous days", "net result per day");
            var chart = DaysChart(s, out var tip);
            if (chart != null) body.Add(chart);
            var table = new VisualElement();
            Label Cell(string text, float width, Color color, bool head = false, bool grow = false, string tip = null)
            {
                var l = Ui.T(text, head ? 11 : 12, color, head, false);
                if (grow) Ui.Grow(l);
                else l.style.width = width;
                l.style.unityTextAlign = grow ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
                if (tip != null) l.tooltip = tip;
                return l;
            }
            var hr = Ui.Row(4);
            hr.style.paddingBottom = 3;
            hr.style.borderBottomWidth = 1;
            hr.style.borderBottomColor = Ui.Line;
            Ui.Kids(hr, Cell("Day", 0, Ui.Faint, true, true), Cell("Revenue", 66, Ui.Faint, true), Cell("All costs", 66, Ui.Faint, true, false, "Costs plus penalties, claims and detention"), Cell("Net", 66, Ui.Faint, true), Cell("Shipped", 52, Ui.Faint, true), Cell("Late", 36, Ui.Faint, true));
            table.Add(hr);
            for (int i = all.Count - 1; i >= 0 && i >= all.Count - 7; i--)
            {
                var d = all[i];
                double dayNet = d.revenue - d.costs - d.penalties;
                var r = Ui.Row(4);
                r.style.marginTop = 3;
                Ui.Kids(r, Cell($"Day {d.day}", 0, Ui.Ink, false, true), Cell(Format.FmtMoney(d.revenue), 66, Ui.Ink), Cell(Format.FmtMoney(d.costs + d.penalties), 66, Ui.Ink),
                    Cell(Format.FmtMoney(dayNet, true), 66, Ui.ToneColor(dayNet >= 0 ? Tone.good : Tone.bad)), Cell(Js.S(d.shipments), 52, Ui.Ink), Cell(Js.S(d.late), 36, d.late > 0 ? Ui.ToneColor(Tone.bad) : Ui.Ink));
                table.Add(r);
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
            foreach (var v in ticks)
            {
                var l = Ui.T(AxisLabel(v), 10, Ui.Faint, true, false);
                l.pickingMode = PickingMode.Ignore;
                l.style.position = Position.Absolute;
                l.style.left = 0;
                l.style.width = LEFT - 6;
                l.style.top = Y(v) - 7;
                l.style.unityTextAlign = TextAnchor.MiddleRight;
                wrap.Add(l);
            }
            var firstLabel = Ui.T($"Day {days[0].day}", 10, Ui.Faint, true, false);
            var lastLabel = Ui.T($"Day {days[days.Count - 1].day}", 10, Ui.Faint, true, false);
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
            tip.style.position = Position.Absolute;
            tip.style.backgroundColor = new Color(0.03f, 0.04f, 0.06f, 0.97f);
            Border(tip, 1, new Color(1, 1, 1, 0.14f));
            Ui.Round(tip, 8);
            Ui.Pad(tip, 6, 9);
            tip.style.display = DisplayStyle.None;
            var tipDay = Ui.T("", 11, Color.white, true, false);
            var tipNet = Ui.T("", 11, Ui.Muted, true, false);
            var tipShip = Ui.T("", 11, Ui.Muted, true, false);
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
                    p.strokeColor = v == 0 ? new Color(1, 1, 1, 0.3f) : Ui.Line;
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
