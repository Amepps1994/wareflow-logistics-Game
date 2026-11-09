using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Labels over the world (the original `render/worldLabels.ts` and `render/labels.ts`): a chip over the selected and
    /// the hovered thing always, and, with the Labels setting on smart (the default), small status chips over docked,
    /// docking and waiting trucks, the yard tractor while it guides a truck in and, with the roof lifted, broken or stuck
    /// forklifts (everything with "all"); and the floating money and stock texts the simulation raises, drifting up as
    /// they fade. Pooled UI Toolkit elements placed each frame where the camera sees their point.
    /// </summary>
    public sealed partial class Hud
    {
        enum LabelTone { select, hover, good, info, warn, bad, neutral }

        sealed class LabelSpec
        {
            public string key, title, sub;
            public LabelTone tone;
            public Vector3 pos;
            public double? progress;
            public bool compact;
        }

        sealed class LabelEl
        {
            public VisualElement el, dot, arrow, bar, fill;
            public Label title, sub;
            public string last = "";
            public int seen;
        }

        sealed class FloatEl
        {
            public Label el;
            public Vector3 pos;
            public float age;
            /// <summary>Raised inside the building (a putaway, a pallet sorted or repacked): shown only with the roof lifted.</summary>
            public bool interior;
        }

        VisualElement labelLayer;
        readonly Dictionary<string, LabelEl> labelEls = new Dictionary<string, LabelEl>();
        readonly List<FloatEl> floats = new List<FloatEl>();
        int labelFrame;

        // global.css .wf-wl: white chips in ink, the selected one blue, a hovered one ringed in light blue; the dots and bars in the status fills
        static Color PaperC => Theme.Paper;
        static Color InkC => Theme.Ink900;
        static Color SubC => Theme.Ink500;
        static Color SelectC => Theme.Blue600;
        static Color HoverEdge => Theme.Blue300;
        static Color GreenC => Theme.Green500;
        static Color AmberC => Theme.Amber500;
        static Color RedC => Theme.Red500;
        static Color GreyDot => Theme.Ink300;

        /// <summary>The layer the labels live in, under everything else of the HUD.</summary>
        void BuildLabels(VisualElement root)
        {
            labelLayer = new VisualElement { name = "World labels", pickingMode = PickingMode.Ignore };
            labelLayer.style.position = Position.Absolute;
            labelLayer.style.left = 0;
            labelLayer.style.top = 0;
            labelLayer.style.right = 0;
            labelLayer.style.bottom = 0;
            root.Insert(0, labelLayer);
        }

        static LabelTone ToneOf(Tone t) => t switch
        {
            Tone.good => LabelTone.good,
            Tone.info => LabelTone.info,
            Tone.accent => LabelTone.info,
            Tone.warn => LabelTone.warn,
            Tone.bad => LabelTone.bad,
            _ => LabelTone.neutral,
        };

        static bool IsDocked(Truck t) => t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting;

        static LabelSpec TruckLabel(GameState s, Truck t, LabelTone tone, bool compact, WorldView view)
        {
            var pos = view.VehicleAnchor(EntityKind.truck, t.id);
            if (pos == null) return null;
            string status = Describe.TRUCK_STATUS_LABEL[t.status];
            bool docked = IsDocked(t);
            return new LabelSpec
            {
                key = $"truck:{t.id}",
                title = t.id,
                sub = docked ? $"{status} {Describe.TruckCargoText(s, t)}" : status,
                tone = tone,
                pos = pos.Value,
                progress = docked ? TruckSystem.TruckProgress(s, t) : (double?)null,
                compact = compact,
            };
        }

        static Vector3 V(double x, double y, double z) => WorldView.W(x, y, z);

        /// <summary>The label for one thing, or null when it has none or is out of sight.</summary>
        static LabelSpec LabelFor(GameState s, SiteLayout L, EntityRef r, LabelTone tone, bool interior, WorldView view, bool compact = false)
        {
            switch (r.kind)
            {
                case EntityKind.truck:
                {
                    var t = s.trucks[r.id];
                    return t != null && t.spawned ? TruckLabel(s, t, tone, compact, view) : null;
                }
                case EntityKind.staff:
                {
                    var m = s.staff[r.id];
                    if (m == null || m.status == StaffStatus.offsite) return null;
                    bool onForklift = m.post is PostForklift pf && s.forklifts[pf.id]?.driverId == m.id;
                    var pos = onForklift ? view.VehicleAnchor(EntityKind.forklift, ((PostForklift)m.post).id) : view.PersonAnchor(m.id);
                    if (pos == null) return null;
                    if (m.indoor && !interior && !onForklift) return null;
                    return new LabelSpec { key = $"st:{m.id}", title = m.name, sub = StaffSystem.StaffActivity(s, m), tone = tone, pos = pos.Value, compact = compact };
                }
                case EntityKind.tractor:
                {
                    var y = s.yard.tractor;
                    var pos = view.VehicleAnchor(EntityKind.tractor, r.id);
                    if (y == null || pos == null) return null;
                    string sub = y.status == TractorStatus.assisting && !string.IsNullOrEmpty(y.dockId) ? $"Guiding in at Dock {y.dockId.Substring(1)}" : Describe.TRACTOR_STATUS_LABEL[y.status];
                    return new LabelSpec { key = "yt", title = y.id, sub = sub, tone = tone, pos = pos.Value, compact = compact };
                }
                case EntityKind.forklift:
                {
                    var f = s.forklifts[r.id];
                    var pos = view.VehicleAnchor(EntityKind.forklift, r.id);
                    if (f == null || pos == null) return null;
                    return new LabelSpec { key = $"fl:{f.id}", title = f.id, sub = $"{Describe.ForkliftStatusLabel(s, f)} · {Js.S(JsMath.Round(f.battery))}%", tone = tone, pos = pos.Value, compact = compact };
                }
                case EntityKind.pallet:
                {
                    var p = s.pallets[r.id];
                    if (p == null) return null;
                    var wp = Helpers.PalletWorldPos(s, L, p);
                    if (!wp.visible) return null;
                    return new LabelSpec { key = $"pal:{p.id}", title = p.id, sub = Products.Product(p.sku).name, tone = tone, pos = V(wp.x, wp.y + 1.7, wp.z), compact = compact };
                }
                case EntityKind.dock:
                {
                    var d = s.docks[r.id];
                    if (d == null) return null;
                    return new LabelSpec { key = $"dock:{d.id}", title = DockName(d), sub = Describe.DOCK_STATUS_LABEL[d.status], tone = tone, pos = V(DockX(d.id), 6.6, DockWallZ(d.id) + DockDir(d.id) * 1.2), compact = compact };
                }
                case EntityKind.slot:
                {
                    var def = L.slots[r.id];
                    if (def == null) return null;
                    var occ = s.slots[r.id]?.palletId;
                    var occupant = !string.IsNullOrEmpty(occ) ? s.pallets[occ] : null;
                    return new LabelSpec { key = $"slot:{r.id}", title = def.label, sub = occupant != null ? Products.Product(occupant.sku).name : "Empty", tone = tone, pos = V(def.x, def.y + 1.8, def.z), compact = compact };
                }
                case EntityKind.stall:
                {
                    var p = Describe.EntityWorldPos(s, L, r);
                    int i = int.TryParse(r.id, out var n) ? n : -1;
                    string occ = i >= 0 && i < s.stalls.Count ? s.stalls[i] : null;
                    return p != null ? new LabelSpec { key = $"stall:{r.id}", title = $"Staging bay {i + 1}", sub = occ ?? "Free", tone = tone, pos = V(p.Value.x, 1.2, p.Value.z), compact = compact } : null;
                }
                case EntityKind.charger:
                {
                    var c = L.chargers.Find(k => k.id == r.id);
                    var st = s.chargers[r.id];
                    return c != null ? new LabelSpec { key = $"ch:{r.id}", title = $"Charger {r.id}", sub = !string.IsNullOrEmpty(st?.forkliftId) ? $"{st.forkliftId} charging" : "Free", tone = tone, pos = V(c.x + 1.4, FLOOR_Y + 2.2, c.z), compact = compact } : null;
                }
                case EntityKind.warehouse:
                    return new LabelSpec
                    {
                        key = "wh",
                        title = s.siteName,
                        sub = $"{(L.hub ? "Parcel hub" : "Warehouse")} {Sites.SiteDef(s.siteId).code}",
                        tone = tone,
                        pos = V(L.hub ? (L.building.x0 + L.building.x1) / 2 : -16, L.building.height + 2.5, L.hub ? (L.building.z0 + L.building.z1) / 2 : -30),
                        compact = compact,
                    };
                case EntityKind.gate:
                    return new LabelSpec { key = "gate", title = "Site gate", sub = !string.IsNullOrEmpty(s.gate.entryTruck) ? $"{s.gate.entryTruck} at barrier" : "Clear", tone = tone, pos = V(LANES.spine.x, 4, LANES.gateZ), compact = compact };
                default:
                    return null;
            }
        }

        /// <summary>Every label to show this frame, selection first, without duplicates.</summary>
        static List<LabelSpec> LabelSpecs(GameState s, SiteLayout L, string mode, EntityRef sel, EntityRef hov, bool interior, WorldView view)
        {
            var specs = new List<LabelSpec>();
            var seenKeys = new HashSet<string>();
            void Push(LabelSpec spec)
            {
                if (spec == null || !seenKeys.Add(spec.key)) return;
                specs.Add(spec);
            }
            if (sel != null) Push(LabelFor(s, L, sel, LabelTone.select, interior, view));
            if (hov != null) Push(LabelFor(s, L, hov, LabelTone.hover, interior, view));
            if (mode == "off") return specs;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned) continue;
                bool alert = t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.waiting;
                if (mode == "all" || IsDocked(t) || alert || t.status == TruckStatus.docking) Push(TruckLabel(s, t, ToneOf(Describe.TRUCK_STATUS_TONE[t.status]), true, view));
            }
            var yt = s.yard.tractor;
            if (yt != null && (mode == "all" || yt.status == TractorStatus.assisting))
                Push(LabelFor(s, L, new EntityRef(EntityKind.tractor, yt.id), ToneOf(Describe.TRACTOR_STATUS_TONE[yt.status]), interior, view, true));
            // the heat map's busy zones, by name and band (HudPages3)
            foreach (var heat in HeatLabels(view)) Push(heat);
            if (interior)
                foreach (var f in s.forklifts.ValuesInPlace)
                {
                    bool show = mode == "all" || f.status == ForkliftStatus.broken || Describe.ForkliftHeldUp(f);
                    if (show) Push(LabelFor(s, L, new EntityRef(EntityKind.forklift, f.id), ToneOf(Describe.FORKLIFT_STATUS_TONE[f.status]), interior, view, true));
                }
            return specs;
        }

        LabelEl MakeLabel(string key)
        {
            var l = new LabelEl { el = new VisualElement { pickingMode = PickingMode.Ignore } };
            l.el.style.position = Position.Absolute;
            l.el.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
            l.arrow = new VisualElement { pickingMode = PickingMode.Ignore };
            l.arrow.style.position = Position.Absolute;
            l.arrow.style.left = Length.Percent(50);
            l.arrow.style.rotate = new Rotate(45);
            l.el.Add(l.arrow);
            l.dot = new VisualElement { pickingMode = PickingMode.Ignore };
            l.dot.style.width = 7;
            l.dot.style.height = 7;
            Ui.Round(l.dot, 4);
            l.dot.style.marginRight = 6;
            l.el.Add(l.dot);
            // .wf-wl__t bold at the meta size; .wf-wl__s medium at the caption size
            l.title = Ui.T("", Theme.FsMeta, InkC, true, false);
            l.title.style.letterSpacing = 0.13f;
            l.title.pickingMode = PickingMode.Ignore;
            l.el.Add(l.title);
            l.sub = StyleOv.T("", Theme.FsCaption, SubC, 500, false);
            l.sub.pickingMode = PickingMode.Ignore;
            l.el.Add(l.sub);
            l.bar = new VisualElement { pickingMode = PickingMode.Ignore };
            l.bar.style.height = 3;
            Ui.Round(l.bar, 2);
            l.bar.style.overflow = Overflow.Hidden;
            l.fill = new VisualElement { pickingMode = PickingMode.Ignore };
            l.fill.style.height = Length.Percent(100);
            Ui.Round(l.fill, 2);
            l.bar.Add(l.fill);
            l.el.Add(l.bar);
            labelLayer.Add(l.el);
            labelEls[key] = l;
            return l;
        }

        /// <summary>Restyle a label for its tone and size (the original's wf-wl classes).</summary>
        static void StyleLabel(LabelEl l, LabelSpec s)
        {
            bool sel = s.tone == LabelTone.select;
            var bg = sel ? SelectC : s.tone == LabelTone.warn ? StyleOv.LabelWarnBg : s.tone == LabelTone.bad ? StyleOv.LabelBadBg : PaperC;
            var e = l.el.style;
            e.backgroundColor = bg;
            l.arrow.style.backgroundColor = bg;
            // the chip's shadow (--shadow-chip) as the hairline, round the chip and down the arrow's two lower sides; a
            // hovered chip's ring (1.5 px, blue 300) the same way; the selected one's edge is its own blue
            var edge = s.tone == LabelTone.hover ? HoverEdge : sel ? SelectC : Theme.Hairline;
            float ew = s.tone == LabelTone.hover ? 1.5f : 1;
            e.borderTopColor = e.borderBottomColor = e.borderLeftColor = e.borderRightColor = edge;
            e.borderTopWidth = e.borderBottomWidth = e.borderLeftWidth = e.borderRightWidth = ew;
            l.arrow.style.borderRightColor = l.arrow.style.borderBottomColor = edge;
            l.arrow.style.borderRightWidth = l.arrow.style.borderBottomWidth = ew;
            l.arrow.style.borderBottomRightRadius = 2;
            e.flexDirection = s.compact ? FlexDirection.Row : FlexDirection.Column;
            e.alignItems = s.compact ? Align.Center : Align.FlexStart;
            e.minWidth = s.compact ? 0 : 64;
            e.paddingTop = s.compact ? 3 : 5;
            e.paddingBottom = s.compact ? 3 : 6;
            e.paddingLeft = s.compact ? 7 : 9;
            e.paddingRight = s.compact ? 8 : 9;
            // .wf-wl radius 9; .wf-wl--compact a full pill
            float radius = s.compact ? 12 : 9;
            e.borderTopLeftRadius = e.borderTopRightRadius = e.borderBottomLeftRadius = e.borderBottomRightRadius = radius;
            e.marginTop = -9;
            float a = s.compact ? 7 : 10;
            l.arrow.style.width = a;
            l.arrow.style.height = a;
            l.arrow.style.marginLeft = -a / 2;
            l.arrow.style.bottom = s.compact ? -3 : -5;
            l.dot.style.display = s.compact ? DisplayStyle.Flex : DisplayStyle.None;
            l.dot.style.backgroundColor = s.tone switch
            {
                LabelTone.good => GreenC,
                LabelTone.info => SelectC,
                LabelTone.warn => AmberC,
                LabelTone.bad => RedC,
                _ => GreyDot,
            };
            l.title.text = s.title;
            l.title.style.color = sel ? PaperC : InkC;
            l.title.style.fontSize = s.compact ? Theme.FsCaption : Theme.FsMeta;
            l.sub.text = s.sub ?? "";
            l.sub.style.display = string.IsNullOrEmpty(s.sub) ? DisplayStyle.None : DisplayStyle.Flex;
            l.sub.style.color = sel ? StyleOv.LabelSelSub : SubC;
            l.sub.style.marginLeft = s.compact ? 6 : 0;
            l.sub.style.marginTop = s.compact ? 0 : 1;
            bool bar = s.progress != null;
            l.bar.style.display = bar ? DisplayStyle.Flex : DisplayStyle.None;
            l.bar.style.width = s.compact ? 28 : Length.Percent(100);
            l.bar.style.marginTop = s.compact ? 0 : 4;
            l.bar.style.marginLeft = s.compact ? 6 : 0;
            l.bar.style.backgroundColor = sel ? StyleOv.LabelSelTrack : StyleOv.LabelTrack;
            l.fill.style.backgroundColor = sel ? PaperC : GreenC;
            if (bar) l.fill.style.width = Length.Percent((float)Math.Round(Math.Max(0, Math.Min(1, s.progress.Value)) * 100));
        }

        /// <summary>Where a point in the world is on the HUD (panel coordinates), or null behind the camera or well off screen.</summary>
        Vector2? ToPanel(Camera cam, Vector3 world)
        {
            var vp = cam.WorldToViewportPoint(world);
            if (vp.z <= 0 || vp.x < -0.1f || vp.x > 1.1f || vp.y < -0.1f || vp.y > 1.1f) return null;
            float w = labelLayer.resolvedStyle.width, h = labelLayer.resolvedStyle.height;
            if (float.IsNaN(w) || float.IsNaN(h) || w <= 0 || h <= 0) return null;
            return new Vector2(vp.x * w, (1 - vp.y) * h);
        }

        /// <summary>This frame's labels and floating texts.</summary>
        void UpdateLabels(GameState s, IReadOnlyList<SimEffect> effects)
        {
            if (labelLayer == null) return;
            // none behind the title screen or with the HUD hidden for a screenshot (the labels set their own visibility, so
            // the layer goes as a whole)
            bool off = runner.InTitle || hudHide.Hidden;
            labelLayer.style.display = off ? DisplayStyle.None : DisplayStyle.Flex;
            if (off) return;
            var view = runner.GetComponent<WorldView>();
            var cam = Camera.main;
            if (view == null || cam == null) return;
            var L = GetLayout(s);
            labelFrame++;
            foreach (var spec in LabelSpecs(s, L, runner.LabelsMode, view.selection, view.hover, view.RoofOff, view))
            {
                if (!labelEls.TryGetValue(spec.key, out var l)) l = MakeLabel(spec.key);
                l.seen = labelFrame;
                string sig = $"{spec.title}|{spec.sub}|{spec.tone}|{(spec.compact ? 1 : 0)}|{(spec.progress == null ? "" : Math.Round(spec.progress.Value * 100).ToString())}";
                if (sig != l.last)
                {
                    l.last = sig;
                    StyleLabel(l, spec);
                }
                var at = ToPanel(cam, spec.pos);
                l.el.style.visibility = at == null ? Visibility.Hidden : Visibility.Visible;
                if (at == null) continue;
                l.el.style.left = Mathf.Round(at.Value.x);
                l.el.style.top = Mathf.Round(at.Value.y);
            }
            List<string> gone = null;
            foreach (var kv in labelEls) if (kv.Value.seen != labelFrame) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null)
                foreach (var k in gone)
                {
                    labelEls[k].el.RemoveFromHierarchy();
                    labelEls.Remove(k);
                }
            // floating money and stock texts; one raised inside the building (a putaway, a pallet sorted or repacked) shows
            // only with the roof lifted, as the labels and pins of the people and things in there do
            bool roofOff = view.RoofOff;
            foreach (var e in effects)
                if (e is FloatEffect fe)
                {
                    bool inside = UnderRoof(L, fe.x, fe.z);
                    if (inside && !roofOff) continue;
                    AddFloat(V(fe.x, fe.y, fe.z), fe.text, fe.tone, inside);
                }
            const float LIFE = 2.2f;
            float dt = Time.unscaledDeltaTime;
            for (int i = floats.Count - 1; i >= 0; i--)
            {
                var f = floats[i];
                f.age += dt;
                if (f.age > LIFE)
                {
                    f.el.RemoveFromHierarchy();
                    floats.RemoveAt(i);
                    continue;
                }
                // (and hidden while it lives if the roof comes back on)
                var at = f.interior && !roofOff ? null : ToPanel(cam, f.pos);
                f.el.style.visibility = at == null ? Visibility.Hidden : Visibility.Visible;
                if (at == null) continue;
                // with reduced motion (Settings) they only fade
                float rise = GameSettings.Calm ? 0 : f.age * 26;
                f.el.style.opacity = f.age < 0.2f ? f.age / 0.2f : 1 - Mathf.Max(0, (f.age - 1.3f) / (LIFE - 1.3f));
                f.el.style.left = Mathf.Round(at.Value.x);
                f.el.style.top = Mathf.Round(at.Value.y - rise);
            }
        }

        /// <summary>A point within the building's walls (the footprint picking takes for the building), under its roof.</summary>
        static bool UnderRoof(SiteLayout L, double x, double z)
        {
            var b = L.building;
            return x >= b.x0 && x <= b.x1 && z >= b.z0 && z <= b.z1;
        }

        void AddFloat(Vector3 pos, string text, FloatTone tone, bool interior)
        {
            if (floats.Count > 24)
            {
                floats[0].el.RemoveFromHierarchy();
                floats.RemoveAt(0);
            }
            // global.css .wf-float: semi-condensed bold at the body size (stock at the meta size, blue 700 on white), white on
            // green or red for money; a full pill, its chip shadow as the hairline
            var bg = tone == FloatTone.good ? GreenC : tone == FloatTone.bad ? RedC : PaperC;
            var el = Ui.T(text, tone == FloatTone.info ? Theme.FsMeta : Theme.FsBody, tone == FloatTone.info ? Theme.Blue700 : PaperC, false, false);
            Theme.Weight(el, 700, true);
            el.style.letterSpacing = 0.14f;
            el.pickingMode = PickingMode.Ignore;
            el.style.position = Position.Absolute;
            el.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
            el.style.backgroundColor = bg;
            Theme.Border(el, Theme.Hairline);
            el.style.paddingTop = 3;
            el.style.paddingBottom = 3;
            el.style.paddingLeft = 9;
            el.style.paddingRight = 9;
            Theme.Pill(el);
            el.style.opacity = 0;
            labelLayer.Add(el);
            floats.Add(new FloatEl { el = el, pos = pos, age = 0, interior = interior });
        }
    }
}
