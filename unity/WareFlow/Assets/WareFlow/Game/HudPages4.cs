using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The bigger sections of the tab pages: the Stock tab's Storage section and its rack map (the original
    /// StorageSection), the forklift service advice over the forklift list (FleetSection's ServiceAdviceBox), the upgrade
    /// purchase with the decision note the day report reads (UpgradesPanel's buy), and the small pieces the pages share:
    /// capacity bars with the 85 % mark, hints, notes, links, level pips, a lock, and the one-order-per-gesture guard.
    /// </summary>
    public sealed partial class Hud
    {
        // -------------------------------------------------------------------------------------------------------------
        // Shared pieces

        float lastOrderAt = -10;
        Vector2 lastOrderPos;

        /// <summary>The OS double-click time (Windows' default), for the guard below.</summary>
        const float DOUBLE_CLICK = 0.5f;

        /// <summary>
        /// Is this press the second click of a double-click (the original's `e.detail > 1`)? Then it is dropped: the panel
        /// is rebuilt after the first, and the second would land on the new button and buy, grow or train once more.
        /// </summary>
        bool SecondClick()
        {
            float now = Time.unscaledTime;
            var mouse = Mouse.current;
            var pos = mouse != null ? mouse.position.ReadValue() : Vector2.zero;
            bool second = now - lastOrderAt < DOUBLE_CLICK && (pos - lastOrderPos).sqrMagnitude < 36;
            lastOrderAt = now;
            lastOrderPos = pos;
            return second;
        }

        /// <summary>Run a command once per gesture (a double-click runs it once) and say what came of it.</summary>
        void Order(System.Func<CommandResult> run, string done = null)
        {
            if (SecondClick()) return;
            Run(run, done);
        }

        /// <summary>Run a command the original runs without a word (steppers, toggles, the slotting choice): only a refusal is shown.</summary>
        void Quiet(System.Func<CommandResult> run)
        {
            var r = run();
            if (r == null) return;
            if (r.ok) Sound(SoundId.click);
            else Toast("Not possible", r.message, NotificationSeverity.warning);
            panelDirty = true;
        }

        /// <summary>The result of a command as the original's ping shows it: its own message, good or not.</summary>
        void Ping(CommandResult r)
        {
            if (r == null) return;
            if (r.ok) Sound(SoundId.click);
            else Warned(r);
            Toast(r.message, "", r.ok ? NotificationSeverity.info : NotificationSeverity.warning);
            panelDirty = true;
        }

        static string HexColor(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
        static string Bold(string text) => $"<b>{text}</b>";
        /// <summary>Text in a tone's colour (the original's text-good, text-warn, text-bad in their -700 shades; the rest in
        /// blue-700).</summary>
        static string Toned(string text, Tone tone) => $"<color={HexColor(StylePb.TextTone(tone))}>{text}</color>";

        /// <summary>A hint under a section (the original panels' `hint`: 12 px in ink-500, 8 px under what it explains).</summary>
        static Label Hint(VisualElement parent, string text)
        {
            var l = Ui.T(text, Theme.FsCaption, Theme.Ink500);
            l.style.marginTop = 8;
            parent.Add(l);
            return l;
        }

        /// <summary>A note in a tone (the original panels' Note): blue-50 with blue-800 text, a warning in amber-100 and
        /// amber-700, a problem in red-100 and red-700; 13 px.</summary>
        static VisualElement NoteBox(VisualElement parent, Tone? tone, string text)
        {
            var box = new VisualElement();
            box.style.marginTop = 10;
            Ui.Pad(box, 9, 11);
            Ui.Round(box, Theme.RadiusMd);
            box.style.backgroundColor = StylePb.NoteBg(tone);
            box.Add(Ui.T(text, Theme.FsMeta, StylePb.NoteInk(tone)));
            parent.Add(box);
            return box;
        }

        /// <summary>A link in a line (the original panels' `link`): bold blue-600 text that does something, underlined
        /// under the pointer.</summary>
        static Button Link(string text, System.Action run, string tip = null, int size = 11)
        {
            var b = StylePb.Link(text, run, tip, size);
            b.style.alignSelf = Align.FlexStart;
            return b;
        }

        /// <summary>A page's head (the original PanelHead without its icon): an eyebrow, a title and lines under it.</summary>
        static List<Label> PageHead(VisualElement c, string eyebrow, string title, params string[] subs)
        {
            // Panel.module.css .eyebrow (bold 11 px blue-600 capitals, spaced 0.1em), .title (ExtraBold 17 px ink-900),
            // .subtitle (13 px ink-500), 2 px apart
            var head = new VisualElement();
            head.style.marginTop = 8;
            var eb = Ui.T(eyebrow.ToUpperInvariant(), Theme.FsXs, Theme.Blue600, true);
            eb.style.letterSpacing = 1.1f;
            head.Add(eb);
            var t = StylePb.Text(title, Theme.FsH2, Theme.Ink900, 800);
            t.style.marginTop = 2;
            head.Add(t);
            var lines = new List<Label>();
            foreach (var sub in subs)
            {
                var l = Ui.T(sub, Theme.FsMeta, Theme.Ink500);
                l.style.marginTop = 2;
                head.Add(l);
                lines.Add(l);
            }
            c.Add(head);
            return lines;
        }

        static double Clamp100(double n) => System.Math.Min(100, System.Math.Max(0, n));

        /// <summary>A bar's fill colour (ContractsPanel's .good, .warn, .bad; .info, .neutral and .accent in blue-500).</summary>
        static Color BarColor(Tone t) => t == Tone.good ? Theme.Green500 : t == Tone.warn ? Theme.Amber500 : t == Tone.bad ? Theme.Red500 : Theme.Blue500;

        static VisualElement Piece(double left, double width, Color color)
        {
            var e = new VisualElement();
            e.style.position = Position.Absolute;
            e.style.top = 0;
            e.style.bottom = 0;
            e.style.left = new Length((float)left, LengthUnit.Percent);
            e.style.width = new Length((float)width, LengthUnit.Percent);
            e.style.backgroundColor = color;
            return e;
        }

        /// <summary>
        /// A bar track (shares in whole percent): the fill now, the extra up to `to` in another tone (what an offer adds),
        /// the comfortable mark, and a target line (a client's agreed share).
        /// </summary>
        static VisualElement Track(double now, Tone tone, double? to = null, Tone toTone = Tone.neutral, double? mark = null, double? target = null, float height = 7)
        {
            // ContractsPanel .track: ink-150 with 4 px corners; the extra an offer adds at 75 % with white stripes; the
            // comfortable mark in ink at 35 %, a client's agreed share in ink-800
            var track = new VisualElement();
            track.style.height = height;
            track.style.backgroundColor = Theme.Ink150;
            Ui.Round(track, height / 2);
            track.style.overflow = Overflow.Hidden;
            double a = Clamp100(now);
            var fill = Piece(0, a, BarColor(tone));
            Ui.Round(fill, height / 2);
            track.Add(fill);
            if (to != null && to.Value > now)
            {
                var extra = Piece(a, Clamp100(to.Value) - a, BarColor(toTone));
                extra.style.opacity = 0.75f;
                extra.style.borderTopRightRadius = extra.style.borderBottomRightRadius = height / 2;
                StylePb.Stripes(extra, StylePb.A(Theme.Paper, 0.45f), 3, 6 * 1.41f, true);
                track.Add(extra);
            }
            if (mark != null)
            {
                var m = Piece(mark.Value, 0, StylePb.Mark);
                m.style.width = 2;
                track.Add(m);
            }
            if (target != null)
            {
                var t = Piece(target.Value, 0, Theme.Ink800);
                t.style.width = 2;
                t.style.marginLeft = -1;
                track.Add(t);
            }
            return track;
        }

        /// <summary>
        /// A capacity bar (the original LoadBar): the load now, and for an offer what it would become; the mark (85 %) on
        /// its track, "· likely bottleneck" beside the tightest, and a limit the site does not have read as such.
        /// </summary>
        static void LoadBar(VisualElement parent, CapacityRow row)
        {
            // ContractsPanel .bar: 12 px; the label in ink-600 (the likely bottleneck bold in ink-800, a limit the site does
            // not have in ink-400), the note in ink-500, the figure bold in ink-800
            var r = Ui.Row(8);
            r.style.marginTop = 6;
            bool top = row.bottleneck && row.tone != Tone.good;
            var label = Ui.T(row.label, Theme.FsCaption, row.pct == null ? Theme.Ink400 : top ? Theme.Ink800 : Theme.Ink600, top, false);
            label.style.width = 76;
            label.style.flexShrink = 0;
            if (row.pct == null)
            {
                var none = Ui.T("—", Theme.FsCaption, Theme.Ink800, true, false);
                none.style.minWidth = 34;
                none.style.unityTextAlign = TextAnchor.MiddleRight;
                none.tooltip = $"{row.label}: {row.note}";
                Ui.Kids(r, label, Ui.Grow(Ui.T(row.note, Theme.FsCaption, Theme.Ink500)), none);
                parent.Add(r);
                return;
            }
            double now = row.pct.Value;
            double? after = row.hasAfter ? row.after : null;
            string flag = top ? " · likely bottleneck" : "";
            var toneNow = !row.hasAfter ? row.tone : now >= 100 ? Tone.bad : now >= Capacity.LOAD_MARK * 100 ? Tone.warn : Tone.good;
            var mid = new VisualElement();
            mid.Add(Track(now, toneNow, after, row.tone, Capacity.LOAD_MARK * 100));
            if (!string.IsNullOrEmpty(row.note) || flag != "")
            {
                var n = Ui.T((row.note ?? "") + (flag != "" ? Bold(Toned(flag, row.tone)) : ""), Theme.FsCaption, Theme.Ink500);
                n.style.marginTop = 1;
                mid.Add(n);
            }
            string value = after == null ? $"{Js.S(now)}%" : $"{Js.S(now)}% → {Bold(Toned($"{Js.S(after.Value)}%", row.tone))}";
            var v = Ui.T(value, Theme.FsCaption, Theme.Ink800, true, false);
            v.style.minWidth = 34;
            v.style.unityTextAlign = TextAnchor.MiddleRight;
            mid.tooltip = $"{row.label} {Js.S(now)}%{(after == null ? "" : $" now, {Js.S(after.Value)}% after")}{(!string.IsNullOrEmpty(row.note) ? $", {row.note}" : "")}{flag}";
            Ui.Kids(r, label, Ui.Grow(mid), v);
            parent.Add(r);
        }

        /// <summary>Level pips: `on` of `count` filled (the upgrade cards' pips, the staff's skill pips).</summary>
        static VisualElement Pips(int count, int on, Color fill, float w = 14, float h = 5, string tip = null)
        {
            var r = Ui.Row(3);
            r.style.flexShrink = 0;
            for (int i = 0; i < count; i++)
            {
                var p = new VisualElement();
                p.style.width = w;
                p.style.height = h;
                Ui.Round(p, h / 2);
                // Panel.module.css .pip: an empty level in ink-150
                p.style.backgroundColor = i < on ? fill : Theme.Ink150;
                Ui.Kids(r, p);
            }
            if (tip != null) r.tooltip = tip;
            return r;
        }

        /// <summary>A small padlock drawn in boxes (the original's lock icon).</summary>
        static VisualElement LockIcon(Color c)
        {
            var e = new VisualElement();
            e.style.width = 9;
            e.style.height = 11;
            e.style.flexShrink = 0;
            var shackle = new VisualElement();
            shackle.style.position = Position.Absolute;
            shackle.style.left = 2;
            shackle.style.top = 0;
            shackle.style.width = 5;
            shackle.style.height = 6;
            shackle.style.borderTopWidth = shackle.style.borderLeftWidth = shackle.style.borderRightWidth = 1.5f;
            shackle.style.borderTopColor = shackle.style.borderLeftColor = shackle.style.borderRightColor = c;
            shackle.style.borderTopLeftRadius = shackle.style.borderTopRightRadius = 3;
            var body = new VisualElement();
            body.style.position = Position.Absolute;
            body.style.left = 0;
            body.style.bottom = 0;
            body.style.width = 9;
            body.style.height = 6;
            body.style.backgroundColor = c;
            Ui.Round(body, 1.5f);
            e.Add(shackle);
            e.Add(body);
            return e;
        }

        /// <summary>A small coloured badge or swatch.</summary>
        static VisualElement Swatch(Color c, float w, float h, float radius = 2)
        {
            var e = new VisualElement();
            e.style.width = w;
            e.style.height = h;
            e.style.flexShrink = 0;
            e.style.backgroundColor = c;
            Ui.Round(e, radius);
            return e;
        }

        /// <summary>A pill in a tone, smaller than a chip (the staff rows' trait and agency badges).</summary>
        static Label Badge(string text, Tone tone)
        {
            // StaffPanel .trait / .agency: bold 11 px, the tone's -700 ink (a trait violet-700) on its -100 shade
            var b = Ui.Chip(text, tone);
            b.style.fontSize = Theme.FsXs;
            Theme.Weight(b, 700);
            b.style.color = StylePb.PillInk(tone);
            Ui.Pad(b, 1, 6);
            return b;
        }


        // -------------------------------------------------------------------------------------------------------------
        // Stock tab: Storage (StorageSection; its words, the classic building's or a hub's, are StockViews.Words)

        static readonly Dictionary<DemandClass, string> CLASS_TEXT = new Dictionary<DemandClass, string>
        {
            [DemandClass.A] = "A · fast movers (half of all picks)",
            [DemandClass.B] = "B · steady (the next 30%)",
            [DemandClass.C] = "C · slow movers",
        };

        // the class colours, darker = faster (StorageSection .clsA blue-700, .clsB blue-300, .clsC ink-150 with an ink-300
        // line); an empty slot white with an ink-200 line
        static Color CLS_A => Theme.Blue700;
        static Color CLS_B => Theme.Blue300;
        static Color CLS_C => Theme.Ink150;
        static Color CLS_C_EDGE => Theme.Ink300;
        static Color CLS_EMPTY => Theme.Paper;
        static Color CLS_EMPTY_EDGE => Theme.Ink200;

        static Color ClassColor(DemandClass c) => c == DemandClass.A ? CLS_A : c == DemandClass.B ? CLS_B : CLS_C;
        // (under high contrast the B fill darkens more than Blue800 does, so B takes Ink900: 5.1 to 1 instead of 3.8)
        static Color ClassInk(DemandClass c) => c == DemandClass.A ? Theme.Paper : c == DemandClass.B ? (Theme.HighContrast ? Theme.Ink900 : Theme.Blue800) : Theme.Ink600;

        /// <summary>"Rack 2 · level 3" as the moving line writes it: "R2 L3" (each replaced once, as the original's string replace).</summary>
        static string ShortSlot(string label) => ReplaceOnce(ReplaceOnce(label ?? "", " · level", " L"), "Rack ", "R");

        /// <summary>The first `a` in `s` replaced by `b` (JavaScript's string `replace` with a string pattern).</summary>
        static string ReplaceOnce(string s, string a, string b)
        {
            if (s == null) return null;
            int i = s.IndexOf(a, System.StringComparison.Ordinal);
            return i < 0 ? s : s.Substring(0, i) + b + s.Substring(i + a.Length);
        }

        static string FmtM(double? m) => m == null ? "—" : $"{Js.S(JsMath.Round(m.Value))} m";

        /// <summary>
        /// Storage strategy, demand classes and a map of the racks (the Stock tab's last section). At a parcel hub the map
        /// is of the holding rows, and a line before the choice says it steers the forklifts, not the sorters' pushes.
        /// </summary>
        void StorageSection(VisualElement c, GameState s)
        {
            var v = StorageViews.View(s);
            var words = StockViews.Words(s);
            var cmd = runner.Commands;
            var body = Ui.Section(c, "Storage", words.aside);

            if (words.lead != null)
            {
                // the same quiet ink as the strategy's line under the choice
                var lead = Ui.T(words.lead, Theme.FsMeta, Theme.Ink500);
                lead.style.marginBottom = 7;
                body.Add(lead);
            }
            var seg = Ui.Segmented(v.strategy, new[] { (SlottingStrategy.nearest, "Nearest"), (SlottingStrategy.demand, "By demand"), (SlottingStrategy.grouped, "Grouped") }, m =>
            {
                if (m != v.strategy) Quiet(() => cmd.SetSlotting(m));
            });
            string[] titles = words.titles;
            for (int i = 0; i < seg.childCount && i < titles.Length; i++) seg[i].tooltip = titles[i];
            seg.style.marginTop = 4;
            body.Add(seg);
            // StorageSection .explain: 13 px in ink-500
            var explain = Ui.T(words.chosen, Theme.FsMeta, Theme.Ink500);
            explain.style.marginTop = 7;
            explain.style.marginBottom = 9;
            body.Add(explain);

            // products by demand, two to a line
            var products = new VisualElement();
            products.style.flexDirection = FlexDirection.Row;
            products.style.flexWrap = Wrap.Wrap;
            products.style.justifyContent = Justify.SpaceBetween;
            products.style.marginBottom = 10;
            foreach (var p in v.products)
            {
                var item = Ui.Row(6);
                item.style.width = new Length(48.5f, LengthUnit.Percent);
                item.style.marginTop = 3;
                item.tooltip = $"{p.name}: about {Js.Fixed(p.perHour, 1)} pallet picks per hour, class {p.cls}";
                // .product: 12 px in ink-800, the rate in ink-400; .badge ExtraBold 11 px in the class's colours
                var badge = StylePb.Text(p.cls.ToString(), Theme.FsXs, ClassInk(p.cls), 800, false);
                badge.style.width = 17;
                badge.style.height = 17;
                badge.style.flexShrink = 0;
                badge.style.unityTextAlign = TextAnchor.MiddleCenter;
                badge.style.backgroundColor = ClassColor(p.cls);
                Ui.Round(badge, 5);
                if (p.cls == DemandClass.C) Border(badge, 1, CLS_C_EDGE);
                var name = Ui.T(p.name, Theme.FsCaption, Theme.Ink800, false, false);
                name.style.overflow = Overflow.Hidden;
                name.style.textOverflow = TextOverflow.Ellipsis;
                var rate = Ui.T(p.perHour >= 0.05 ? $"{Js.Fixed(p.perHour, 1)}/h" : "—", Theme.FsCaption, Theme.Ink400, false, false);
                Ui.Kids(item, badge, Ui.Grow(name), rate);
                products.Add(item);
            }
            body.Add(products);

            RackMap(body, v, words);

            // the legend, with counts (.legend: SemiBold 12 px in ink-700, the counts Medium in ink-400)
            var legend = Ui.Row(12);
            legend.style.flexWrap = Wrap.Wrap;
            legend.style.marginTop = 8;
            legend.style.marginBottom = 2;
            foreach (var cls in new[] { DemandClass.A, DemandClass.B, DemandClass.C })
            {
                int n = cls == DemandClass.A ? v.counts.A : cls == DemandClass.B ? v.counts.B : v.counts.C;
                var item = Ui.Row(5);
                item.tooltip = CLASS_TEXT[cls];
                var sw = Swatch(ClassColor(cls), 12, 9);
                if (cls == DemandClass.C) Border(sw, 1, CLS_C_EDGE);
                Ui.Kids(item, sw, StylePb.Text(cls.ToString(), Theme.FsCaption, Theme.Ink700, 600, false), StylePb.Text(Js.S(n), 10, Theme.Ink400, 500, false));
                Ui.Kids(legend, item);
            }
            var empty = Ui.Row(5);
            empty.tooltip = words.emptyTip;
            var esw = Swatch(CLS_EMPTY, 12, 9);
            Border(esw, 1, CLS_EMPTY_EDGE);
            Ui.Kids(empty, esw, StylePb.Text("Empty", Theme.FsCaption, Theme.Ink700, 600, false), StylePb.Text(Js.S(v.counts.empty), 10, Theme.Ink400, 500, false));
            Ui.Kids(legend, empty);
            body.Add(legend);

            // travel per move, and the re-slotting done in idle time
            var travel = Ui.Row(8, false);
            travel.style.marginTop = 10;
            VisualElement Figure(string label, string value, string sub)
            {
                // .travel > div: an ink-100 line, the label in ink-500, the figure ExtraBold 17 px, the line under it in ink-400
                var box = new VisualElement();
                Ui.Pad(box, 8, 10);
                Ui.Round(box, 10);
                Border(box, 1, Theme.Ink100);
                box.style.flexGrow = 1;
                box.style.flexBasis = 0;
                box.Add(Ui.T(label, Theme.FsCaption, Theme.Ink500));
                var fig = StylePb.Text(value, Theme.FsH2, Theme.Ink900, 800, false);
                fig.style.marginTop = 1;
                box.Add(fig);
                var under = Ui.T(sub, Theme.FsCaption, Theme.Ink400);
                under.style.marginTop = 1;
                box.Add(under);
                return box;
            }
            Ui.Kids(travel, Figure("Travel per pallet move today", FmtM(v.travelToday), $"{Js.S(v.movesToday)} moves{(v.travelYesterday != null ? $" · yesterday {FmtM(v.travelYesterday)}" : "")}"));
            if (v.strategy == SlottingStrategy.demand || v.reslotsToday > 0)
                Ui.Kids(travel, Figure("Re-slotted today", Js.S(v.reslotsToday), $"{Js.S(v.reslotMetres)} m in idle time"));
            body.Add(travel);

            if (v.move != null)
            {
                // .moving: 12 px in amber-700, the pallet a bold blue link
                var line = Ui.Row(4);
                line.style.flexWrap = Wrap.Wrap;
                line.style.marginTop = 8;
                var amber = Theme.Amber700;
                string palletId = v.move.palletId;
                var link = Link(palletId, () => Select(new EntityRef(EntityKind.pallet, palletId)), null, Theme.FsCaption);
                link.style.alignSelf = Align.Center;
                Ui.Kids(line, Ui.T($"{(v.move.kind == ReslotKind.forward ? "Bringing a fast mover forward" : "Moving a slow mover back")}:", Theme.FsCaption, amber, false, false), link, Ui.T($"{ShortSlot(v.move.from)} → {ShortSlot(v.move.to)}", Theme.FsCaption, amber, false, false));
                body.Add(line);
            }
        }

        /// <summary>
        /// The rack map: a row per rack face (then the cold room and the hazard cage), its bays from the front (near the
        /// docks) to the back, levels stacked with the top one up; every slot coloured by the class of its pallet, a slot a
        /// pallet is on its way to striped, the re-slot move's two ends ringed, and under By demand the empty slots edged
        /// by the class zone they belong to. A slot selects its pallet, or the slot when it is empty. At a hub a row is a
        /// holding row (StockViews.RowName).
        /// </summary>
        void RackMap(VisualElement body, StorageView v, StockWords words)
        {
            // StorageSection .map: ink-50 with 10 px corners; the rows' labels bold 12 px in ink-500, the axis 11 px in ink-400
            var map = new VisualElement();
            map.style.backgroundColor = Theme.Ink50;
            Ui.Round(map, 10);
            map.style.paddingTop = 8;
            map.style.paddingBottom = 6;
            map.style.paddingLeft = 8;
            map.style.paddingRight = 8;
            bool showZone = v.strategy == SlottingStrategy.demand;
            foreach (var row in v.rows)
            {
                var r = Ui.Row(6);
                r.style.marginTop = map.childCount > 0 ? 3 : 0;
                var (rowLabel, rowTitle) = StockViews.RowName(words.hub, row);
                var label = Ui.T(rowLabel, Theme.FsCaption, Theme.Ink500, true, false);
                label.style.width = 30;
                label.style.flexShrink = 0;
                label.tooltip = rowTitle;
                var cols = Ui.Row(2, false);
                cols.style.alignItems = Align.FlexStart;
                foreach (var col in row.cols)
                {
                    var stack = new VisualElement();
                    stack.style.flexGrow = 1;
                    stack.style.flexBasis = 0;
                    stack.style.minWidth = 0;
                    // the top level first, level 1 at the bottom
                    for (int i = col.Count - 1; i >= 0; i--) stack.Add(Cell(col[i], showZone, i > 0));
                    Ui.Kids(cols, stack);
                }
                Ui.Kids(r, label, Ui.Grow(cols));
                map.Add(r);
            }
            var axis = Ui.Row();
            axis.style.marginTop = 3;
            axis.style.marginLeft = 36;
            Ui.Kids(axis, Ui.T(words.front, Theme.FsXs, Theme.Ink400, false, false), Ui.Spacer(), Ui.T("back", Theme.FsXs, Theme.Ink400, false, false));
            map.Add(axis);
            body.Add(map);
        }

        VisualElement Cell(StorageCell c, bool showZone, bool gapBelow)
        {
            var e = new VisualElement();
            e.style.height = 16;
            e.style.minWidth = 0;
            if (gapBelow) e.style.marginBottom = 1;
            Ui.Round(e, 2);
            // StorageSection .cell: the class's colour (C with an ink-300 line); an empty slot white with an ink-200 line,
            // under By demand edged blue-300 or blue-200 by the zone it belongs to; a re-slot end ringed in amber-500; an
            // ink-800 ring under the pointer
            Color edge;
            float edgeWidth = 1;
            if (c.cls != null)
            {
                e.style.backgroundColor = ClassColor(c.cls.Value);
                edge = c.cls == DemandClass.C ? CLS_C_EDGE : ClassColor(c.cls.Value);
            }
            else
            {
                e.style.backgroundColor = CLS_EMPTY;
                // a pallet on its way: .incoming's blue-100 stripes on white
                if (c.incoming) StylePb.Stripes(e, Theme.Blue100, 2, 4 * 1.41f, true);
                edge = showZone && c.zone == DemandClass.A ? Theme.Blue300 : showZone && c.zone == DemandClass.B ? Theme.Blue200 : CLS_EMPTY_EDGE;
            }
            if (c.reslot != null)
            {
                edge = Theme.Amber500;
                edgeWidth = 2;
            }
            Border(e, edgeWidth, edge);
            e.tooltip = c.label;
            var target = c.palletId != null ? new EntityRef(EntityKind.pallet, c.palletId) : new EntityRef(EntityKind.slot, c.id);
            var restEdge = edge;
            float restWidth = edgeWidth;
            e.RegisterCallback<PointerEnterEvent>(_ => Border(e, 1.5f, Theme.Ink800));
            e.RegisterCallback<PointerLeaveEvent>(_ => Border(e, restWidth, restEdge));
            e.RegisterCallback<ClickEvent>(_ => Select(target));
            return e;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Overview, forklifts list: service advice (FleetSection's ServiceAdviceBox)

        /// <summary>
        /// Whether a service tonight is worth it, for which forklift and why, with the night booking a click away (the
        /// forklift's own command, which checks again first), and what the estimate leaves out as the reason's hint. One
        /// block for the fleet, not a warning a forklift.
        /// </summary>
        void ServiceAdviceBox(VisualElement c, GameState s)
        {
            var v = ServiceAdviceViews.ServiceAdvice(s);
            var cmd = runner.Commands;
            double? firstNight = v.picks.Count > 0 ? v.picks[0].night : (double?)null;
            // the chip already says "No service needed": the line goes on from there
            string headline = v.headline ?? "";
            if (v.verdict == ServiceVerdict.none)
                headline = Regex.Replace(headline, "^No service needed: (.)", m => m.Groups[1].Value.ToUpperInvariant());
            // FleetSection .advice: ink-50 with an ink-100 line (advised: amber-100 with an amber-500 line); the headline bold
            // 13 px in ink, the reason 12 px in ink-700
            bool advise = v.verdict == ServiceVerdict.advise;
            var box = new VisualElement();
            box.style.marginTop = 8;
            box.style.marginBottom = 2;
            Ui.Pad(box, 8, 10);
            StylePb.Box(box, advise ? Theme.Amber100 : Theme.Ink50, advise ? Theme.Amber500 : Theme.Ink100, Theme.RadiusMd);
            var head = Ui.Row(6);
            head.style.flexWrap = Wrap.Wrap;
            var chip = Ui.Chip(v.verdict == ServiceVerdict.advise ? "Service advised" : v.verdict == ServiceVerdict.weigh ? "Worth weighing" : "No service needed", v.verdict == ServiceVerdict.advise ? Tone.warn : v.verdict == ServiceVerdict.weigh ? Tone.info : Tone.good);
            Ui.Kids(head, chip, Ui.Grow(Ui.T(headline, Theme.FsMeta, Theme.Ink900, true)));
            box.Add(head);
            var reason = Ui.T(v.reason, Theme.FsCaption, Theme.Ink700);
            reason.style.marginTop = 4;
            reason.tooltip = string.Join(" ", v.caveats);
            box.Add(reason);
            if (v.verdict != ServiceVerdict.none && v.picks.Count > 0)
            {
                var a = Actions(box);
                foreach (var p in v.picks)
                {
                    if (p.night != firstNight) continue;
                    string id = p.id;
                    ActionButton(a, $"Book {p.id} for {Format.ClockString(p.night)} · ${Js.S(SERVICE.feeNight)}", () =>
                    {
                        if (SecondClick()) return;
                        Ping(cmd.ForkliftService(id, true));
                    }, v.verdict == ServiceVerdict.advise);
                }
            }
            c.Add(box);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Upgrades: buying one (UpgradeCard's buy)

        static readonly Regex BUSIEST = new Regex(@"^At the busiest hour: (.+?) \(estimate\)\.");

        /// <summary>
        /// Buy the next level of an upgrade: once per gesture, the confirmation saying what changed where the capacity
        /// forecast covers it ("Forklifts 72% → about 63%"), and a note of what the forecast expected it to ease (the
        /// limits it moves, and the door wait it should shorten) for the next day report's look at the day that follows.
        /// </summary>
        void BuyUpgrade(GameState s, UpgradeDef def)
        {
            if (SecondClick()) return;
            string before = GoalViews.Impact(s, def.id).load ?? "";
            var now = CapacityForecast.UpgradeModelled(def.id) ? CapacityForecast.Forecast(s) : null;
            var then = now != null ? CapacityForecast.Forecast(s, new ForecastChange { upgrade = def.id }) : null;
            var expects = now != null && then != null ? GoalViews.UpgradeChanges(now, then) : new List<GoalViews.LimitChange>();
            // and the door wait it should shorten (another dock), which is not a share of capacity
            string waits = now != null && then != null ? GoalViews.QueueEase(now, then) : "";
            var r = runner.Commands.PurchaseUpgrade(def.id);
            if (r.ok && expects.Count > 0)
                runner.Decisions.Note(new DecisionNote { session = runner.Session, siteId = s.siteId, upgrade = def.id, name = def.name, day = s.day, expects = expects, waits = !string.IsNullOrEmpty(waits) ? waits : null });
            var match = BUSIEST.Match(before);
            string moved = match.Success ? match.Groups[1].Value : "";
            string change = r.ok && moved.Contains("→") ? $": {moved}" : "";
            Run(() => r.ok ? CommandResult.Ok($"{def.name} purchased{change}") : Warned(r));
        }
    }
}
