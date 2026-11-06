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
            Toast(r.message, "", r.ok ? NotificationSeverity.info : NotificationSeverity.warning);
            panelDirty = true;
        }

        static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
        static string Bold(string text) => $"<b>{text}</b>";
        /// <summary>Text in a tone's colour (the original's text-good, text-warn… classes).</summary>
        static string Toned(string text, Tone tone) => $"<color={Hex(Ui.ToneColor(tone == Tone.neutral || tone == Tone.accent ? Tone.info : tone))}>{text}</color>";

        /// <summary>A hint under a section (the original panels' `hint`).</summary>
        static Label Hint(VisualElement parent, string text)
        {
            var l = Ui.T(text, 11, Ui.Faint);
            l.style.marginTop = 6;
            parent.Add(l);
            return l;
        }

        /// <summary>A note in a tone (the original panels' Note): a card with a coloured edge.</summary>
        static VisualElement NoteBox(VisualElement parent, Tone? tone, string text)
        {
            var box = Ui.CardBox(tone ?? Tone.info);
            box.Add(Ui.T(text, 12, Ui.Ink));
            parent.Add(box);
            return box;
        }

        /// <summary>A link in a line (the original panels' `link`): blue text that does something.</summary>
        static Button Link(string text, System.Action run, string tip = null, int size = 11)
        {
            var b = Ui.Btn(text, run, false, true, tip, size);
            b.style.backgroundColor = Color.clear;
            b.style.color = Ui.ToneColor(Tone.info);
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            Ui.Pad(b, 1, 0);
            b.style.alignSelf = Align.FlexStart;
            return b;
        }

        /// <summary>A page's head (the original PanelHead without its icon): an eyebrow, a title and lines under it.</summary>
        static List<Label> PageHead(VisualElement c, string eyebrow, string title, params string[] subs)
        {
            var head = new VisualElement();
            head.style.marginTop = 8;
            head.Add(Ui.T(eyebrow.ToUpperInvariant(), 11, Ui.Muted, true));
            head.Add(Ui.T(title, 18, Ui.Ink, true));
            var lines = new List<Label>();
            foreach (var sub in subs)
            {
                var l = Ui.T(sub, 12, Ui.Muted);
                head.Add(l);
                lines.Add(l);
            }
            c.Add(head);
            return lines;
        }

        static double Clamp100(double n) => System.Math.Min(100, System.Math.Max(0, n));

        /// <summary>A bar's fill colour: good, warn and bad in theirs, the rest blue (the original's .info, .neutral, .accent).</summary>
        static Color BarColor(Tone t) => Ui.ToneColor(t == Tone.good || t == Tone.warn || t == Tone.bad ? t : Tone.info);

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
            var track = new VisualElement();
            track.style.height = height;
            track.style.backgroundColor = new Color(1, 1, 1, 0.1f);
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
                track.Add(extra);
            }
            if (mark != null)
            {
                var m = Piece(mark.Value, 0, new Color(1, 1, 1, 0.45f));
                m.style.width = 2;
                track.Add(m);
            }
            if (target != null)
            {
                var t = Piece(target.Value, 0, Ui.Ink);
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
            var r = Ui.Row(8);
            r.style.marginTop = 6;
            bool top = row.bottleneck && row.tone != Tone.good;
            var label = Ui.T(row.label, 11, row.pct == null ? Ui.Faint : top ? Ui.Ink : Ui.Muted, top, false);
            label.style.width = 76;
            label.style.flexShrink = 0;
            if (row.pct == null)
            {
                var none = Ui.T("—", 11, Ui.Faint, true, false);
                none.style.minWidth = 34;
                none.style.unityTextAlign = TextAnchor.MiddleRight;
                none.tooltip = $"{row.label}: {row.note}";
                Ui.Kids(r, label, Ui.Grow(Ui.T(row.note, 11, Ui.Faint)), none);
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
                var n = Ui.T((row.note ?? "") + (flag != "" ? Bold(Toned(flag, row.tone)) : ""), 11, Ui.Faint);
                n.style.marginTop = 1;
                mid.Add(n);
            }
            string value = after == null ? $"{Js.S(now)}%" : $"{Js.S(now)}% → {Bold(Toned($"{Js.S(after.Value)}%", row.tone))}";
            var v = Ui.T(value, 11, Ui.Ink, true, false);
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
                p.style.backgroundColor = i < on ? fill : new Color(1, 1, 1, 0.14f);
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
            var b = Ui.Chip(text, tone);
            b.style.fontSize = 10;
            Ui.Pad(b, 1, 6);
            return b;
        }

        static void Border(VisualElement e, float width, Color c)
        {
            e.style.borderTopWidth = e.style.borderBottomWidth = e.style.borderLeftWidth = e.style.borderRightWidth = width;
            e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = c;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Stock tab: Storage (StorageSection)

        static readonly Dictionary<SlottingStrategy, string> SLOTTING_EXPLAIN = new Dictionary<SlottingStrategy, string>
        {
            [SlottingStrategy.nearest] = "Each pallet goes to the nearest free rack slot. Shortest put-away trips.",
            [SlottingStrategy.demand] = "Fast movers are kept near the docks and low in the racks, slow movers further in. Idle forklifts tidy up one pallet at a time.",
            [SlottingStrategy.grouped] = "Pallets go next to others of the same product, so stock is easy to find and count (fewer stock discrepancies).",
        };

        static readonly Dictionary<DemandClass, string> CLASS_TEXT = new Dictionary<DemandClass, string>
        {
            [DemandClass.A] = "A · fast movers (half of all picks)",
            [DemandClass.B] = "B · steady (the next 30%)",
            [DemandClass.C] = "C · slow movers",
        };

        // the class colours, darker = faster (blue-700, blue-300, ink-150 in the original's light panel)
        static readonly Color CLS_A = Palette.Hex("#3a6ee8");
        static readonly Color CLS_B = Palette.Hex("#8fb2f0");
        static readonly Color CLS_C = new Color(1, 1, 1, 0.2f);
        static readonly Color CLS_EMPTY = new Color(1, 1, 1, 0.035f);
        static readonly Color CLS_EMPTY_EDGE = new Color(1, 1, 1, 0.16f);

        static Color ClassColor(DemandClass c) => c == DemandClass.A ? CLS_A : c == DemandClass.B ? CLS_B : CLS_C;
        static Color ClassInk(DemandClass c) => c == DemandClass.A ? Color.white : c == DemandClass.B ? Palette.Hex("#13285a") : Ui.Ink;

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

        /// <summary>Storage strategy, demand classes and a map of the racks (the Stock tab's last section).</summary>
        void StorageSection(VisualElement c, GameState s)
        {
            var v = StorageViews.View(s);
            var cmd = runner.Commands;
            var body = Ui.Section(c, "Storage", v.strategy == SlottingStrategy.nearest ? "nearest slot" : v.strategy == SlottingStrategy.demand ? "by demand" : "grouped");

            var seg = Ui.Segmented(v.strategy, new[] { (SlottingStrategy.nearest, "Nearest"), (SlottingStrategy.demand, "By demand"), (SlottingStrategy.grouped, "Grouped") }, m =>
            {
                if (m != v.strategy) Quiet(() => cmd.SetSlotting(m));
            });
            string[] titles = { "The nearest free rack slot", "Fast movers near the docks, slow movers further in", "Next to pallets of the same product" };
            for (int i = 0; i < seg.childCount && i < titles.Length; i++) seg[i].tooltip = titles[i];
            seg.style.marginTop = 4;
            body.Add(seg);
            var explain = Ui.T(SLOTTING_EXPLAIN[v.strategy], 11, Ui.Muted);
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
                var badge = Ui.T(p.cls.ToString(), 10, ClassInk(p.cls), true, false);
                badge.style.width = 17;
                badge.style.height = 17;
                badge.style.flexShrink = 0;
                badge.style.unityTextAlign = TextAnchor.MiddleCenter;
                badge.style.backgroundColor = ClassColor(p.cls);
                Ui.Round(badge, 5);
                if (p.cls == DemandClass.C) Border(badge, 1, new Color(1, 1, 1, 0.3f));
                var name = Ui.T(p.name, 11, Ui.Ink, false, false);
                name.style.overflow = Overflow.Hidden;
                name.style.textOverflow = TextOverflow.Ellipsis;
                var rate = Ui.T(p.perHour >= 0.05 ? $"{Js.Fixed(p.perHour, 1)}/h" : "—", 11, Ui.Faint, false, false);
                Ui.Kids(item, badge, Ui.Grow(name), rate);
                products.Add(item);
            }
            body.Add(products);

            RackMap(body, v);

            // the legend, with counts
            var legend = Ui.Row(12);
            legend.style.flexWrap = Wrap.Wrap;
            legend.style.marginTop = 8;
            foreach (var cls in new[] { DemandClass.A, DemandClass.B, DemandClass.C })
            {
                int n = cls == DemandClass.A ? v.counts.A : cls == DemandClass.B ? v.counts.B : v.counts.C;
                var item = Ui.Row(5);
                item.tooltip = CLASS_TEXT[cls];
                var sw = Swatch(ClassColor(cls), 12, 9);
                if (cls == DemandClass.C) Border(sw, 1, new Color(1, 1, 1, 0.3f));
                Ui.Kids(item, sw, Ui.T(cls.ToString(), 11, Ui.Ink, true, false), Ui.T(Js.S(n), 10, Ui.Faint, false, false));
                Ui.Kids(legend, item);
            }
            var empty = Ui.Row(5);
            empty.tooltip = "Empty slot";
            var esw = Swatch(CLS_EMPTY, 12, 9);
            Border(esw, 1, CLS_EMPTY_EDGE);
            Ui.Kids(empty, esw, Ui.T("Empty", 11, Ui.Ink, true, false), Ui.T(Js.S(v.counts.empty), 10, Ui.Faint, false, false));
            Ui.Kids(legend, empty);
            body.Add(legend);

            // travel per move, and the re-slotting done in idle time
            var travel = Ui.Row(8, false);
            travel.style.marginTop = 10;
            VisualElement Figure(string label, string value, string sub)
            {
                var box = new VisualElement();
                Ui.Pad(box, 8, 10);
                Ui.Round(box, 10);
                Border(box, 1, Ui.Line);
                box.style.flexGrow = 1;
                box.style.flexBasis = 0;
                box.Add(Ui.T(label, 11, Ui.Muted));
                box.Add(Ui.T(value, 18, Ui.Ink, true, false));
                box.Add(Ui.T(sub, 11, Ui.Faint));
                return box;
            }
            Ui.Kids(travel, Figure("Travel per pallet move today", FmtM(v.travelToday), $"{Js.S(v.movesToday)} moves{(v.travelYesterday != null ? $" · yesterday {FmtM(v.travelYesterday)}" : "")}"));
            if (v.strategy == SlottingStrategy.demand || v.reslotsToday > 0)
                Ui.Kids(travel, Figure("Re-slotted today", Js.S(v.reslotsToday), $"{Js.S(v.reslotMetres)} m in idle time"));
            body.Add(travel);

            if (v.move != null)
            {
                var line = Ui.Row(4);
                line.style.flexWrap = Wrap.Wrap;
                line.style.marginTop = 8;
                var amber = Ui.ToneColor(Tone.warn);
                string palletId = v.move.palletId;
                var link = Link(palletId, () => Select(new EntityRef(EntityKind.pallet, palletId)));
                link.style.alignSelf = Align.Center;
                Ui.Kids(line, Ui.T($"{(v.move.kind == ReslotKind.forward ? "Bringing a fast mover forward" : "Moving a slow mover back")}:", 11, amber, false, false), link, Ui.T($"{ShortSlot(v.move.from)} → {ShortSlot(v.move.to)}", 11, amber, false, false));
                body.Add(line);
            }
        }

        /// <summary>
        /// The rack map: a row per rack face (then the cold room and the hazard cage), its bays from the front (near the
        /// docks) to the back, levels stacked with the top one up; every slot coloured by the class of its pallet, a slot a
        /// pallet is on its way to striped, the re-slot move's two ends ringed, and under By demand the empty slots edged
        /// by the class zone they belong to. A slot selects its pallet, or the slot when it is empty.
        /// </summary>
        void RackMap(VisualElement body, StorageView v)
        {
            var map = new VisualElement();
            map.style.backgroundColor = new Color(1, 1, 1, 0.03f);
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
                var label = Ui.T(row.label, 11, Ui.Muted, true, false);
                label.style.width = 30;
                label.style.flexShrink = 0;
                label.tooltip = row.title;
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
            Ui.Kids(axis, Ui.T("front (near the docks)", 10, Ui.Faint, false, false), Ui.Spacer(), Ui.T("back", 10, Ui.Faint, false, false));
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
            Color edge;
            float edgeWidth = 1;
            if (c.cls != null)
            {
                e.style.backgroundColor = ClassColor(c.cls.Value);
                edge = c.cls == DemandClass.C ? new Color(1, 1, 1, 0.3f) : ClassColor(c.cls.Value);
            }
            else
            {
                // a pallet on its way: tinted in place of the original's stripes
                e.style.backgroundColor = c.incoming ? new Color(0.36f, 0.61f, 0.94f, 0.3f) : CLS_EMPTY;
                edge = showZone && c.zone == DemandClass.A ? new Color(CLS_B.r, CLS_B.g, CLS_B.b, 0.75f) : showZone && c.zone == DemandClass.B ? new Color(CLS_B.r, CLS_B.g, CLS_B.b, 0.4f) : CLS_EMPTY_EDGE;
            }
            if (c.reslot != null)
            {
                edge = Ui.ToneColor(Tone.warn);
                edgeWidth = 2;
            }
            Border(e, edgeWidth, edge);
            e.tooltip = c.label;
            var target = c.palletId != null ? new EntityRef(EntityKind.pallet, c.palletId) : new EntityRef(EntityKind.slot, c.id);
            var restEdge = edge;
            float restWidth = edgeWidth;
            e.RegisterCallback<PointerEnterEvent>(_ => Border(e, 1.5f, Ui.Ink));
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
            var box = Ui.CardBox(v.verdict == ServiceVerdict.advise ? Tone.warn : (Tone?)null);
            var head = Ui.Row(8, false);
            var chip = Ui.Chip(v.verdict == ServiceVerdict.advise ? "Service advised" : v.verdict == ServiceVerdict.weigh ? "Worth weighing" : "No service needed", v.verdict == ServiceVerdict.advise ? Tone.warn : v.verdict == ServiceVerdict.weigh ? Tone.info : Tone.good);
            Ui.Kids(head, chip, Ui.Grow(Ui.T(headline, 12, Ui.Ink, true)));
            box.Add(head);
            var reason = Ui.T(v.reason, 11, Ui.Muted);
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
            Run(() => r.ok ? CommandResult.Ok($"{def.name} purchased{change}") : r);
        }
    }
}
