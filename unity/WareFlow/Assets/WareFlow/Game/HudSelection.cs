using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// What the panel shows for a thing picked in the world or from a list (the original TruckPanel, ForkliftPanel,
    /// DockPanel, PersonPanel and ShipmentPanel): its state in the original HUD's words (Sim/UiModel), why it is held up
    /// when it is, and its orders.
    /// </summary>
    public sealed partial class Hud
    {
        void Detail(VisualElement c, GameState s)
        {
            var cmd = runner.Commands;
            // the warehouse floor's pages (HudSelectionFloor): pallet, forklift, dock, charger, slot, staging bay, gate, person
            if (FloorDetail(c, s, cmd)) return;
            switch (selected.kind)
            {
                case EntityKind.truck: TruckPanel(c, s, cmd); break;
                case EntityKind.shipment: ShipmentPanel(c, s); break;
                case EntityKind.tractor: TractorPanel(c, s, cmd); break;
                // the warehouse's own details are the Overview page (the original RightPanel's Detail default)
                case EntityKind.warehouse:
                case EntityKind.site:
                    Overview(c, s);
                    break;
                default:
                    Head(c, Describe.EntityLabel(s, selected), "", null, Tone.neutral);
                    break;
            }
        }

        static void Gone(VisualElement c, string text) => Ui.Add(c, text, Theme.FsMeta, Theme.Ink500).style.marginTop = 10;

        /// <summary>The title block (Panel .title and .subtitle): a name in 17 px extra bold, a line under it in Ink500, and a status chip.</summary>
        static void Head(VisualElement c, string title, string sub, string chip, Tone tone)
        {
            var r = Ui.Row(11);
            r.style.alignItems = Align.FlexStart;
            var col = new VisualElement();
            var t = Ui.T(title, Theme.FsH2, Theme.Ink900);
            Theme.Weight(t, 800);
            t.style.letterSpacing = -0.17f;
            col.Add(t);
            if (!string.IsNullOrEmpty(sub))
            {
                var st = Ui.T(sub, Theme.FsMeta, Theme.Ink500);
                st.style.marginTop = 2;
                col.Add(st);
            }
            Ui.Kids(r, Ui.Grow(col), chip != null ? Ui.Chip(chip, tone) : null);
            c.Add(r);
        }

        /// <summary>A note in a tone (Panel .note): why something waits, and what can be done.</summary>
        void Reason(VisualElement c, WaitReason w)
        {
            if (w == null) return;
            var tone = w.tone == Tone.bad ? Tone.bad : w.tone == Tone.warn ? Tone.warn : Tone.info;
            var ink = StyleRp.NoteInk(tone);
            var box = StyleRp.NoteBox(tone);
            box.Add(Ui.T(w.title, Theme.FsMeta, ink, true));
            if (!string.IsNullOrEmpty(w.detail)) box.Add(Ui.T(w.detail, Theme.FsMeta, ink));
            if (!string.IsNullOrEmpty(w.action)) box.Add(Ui.T(w.action, Theme.FsMeta, ink));
            if (w.cause != null)
            {
                var cause = w.cause;
                var b = StyleRp.Act($"Show {cause.id}", () => Select(cause), StyleRp.Variant.secondary);
                b.style.alignSelf = Align.FlexStart;
                b.style.marginTop = 6;
                box.Add(b);
            }
            c.Add(box);
        }

        static VisualElement Actions(VisualElement c)
        {
            var a = new VisualElement();
            a.style.flexDirection = FlexDirection.Row;
            a.style.flexWrap = Wrap.Wrap;
            // (with each button's 6 above it: Panel .actions sits 8 below what comes before)
            a.style.marginTop = 2;
            c.Add(a);
            return a;
        }

        /// <summary>An order button in a row of them (common.tsx ActionButtons: small, primary or secondary, 6 apart).</summary>
        static Button ActionButton(VisualElement row, string label, System.Action run, bool primary = false, bool enabled = true, string tip = null)
        {
            var b = StyleRp.Act(label, run, primary ? StyleRp.Variant.primary : StyleRp.Variant.secondary, enabled, tip);
            b.style.marginRight = 6;
            b.style.marginTop = 6;
            row.Add(b);
            return b;
        }

        void TrackingBlock(VisualElement c, GameState s, TrackingView v)
        {
            var body = Ui.Section(c, $"Shipment {v.id}", v.pallets);
            var box = Ui.CardBox(v.tone);
            var r = Ui.Row();
            Ui.Kids(r, Ui.Grow(Ui.T(v.route, Theme.FsMeta, Theme.Ink900, true)), Ui.Chip(v.status, v.tone));
            box.Add(r);
            if (!string.IsNullOrEmpty(v.detail)) box.Add(Ui.T(v.detail, Theme.FsCaption, Theme.Ink500));
            foreach (var st in v.steps)
            {
                var line = Ui.Row(8);
                line.style.marginTop = 4;
                // primitives .dot: done green, the current step blue, the rest Ink300
                var dot = new VisualElement();
                dot.style.width = 9;
                dot.style.height = 9;
                Ui.Round(dot, 4.5f);
                dot.style.backgroundColor = st.state == StepState.done ? Theme.ToneFill(Tone.good) : st.state == StepState.current ? Theme.ToneFill(Tone.info) : Theme.Ink300;
                var label = Ui.T(st.label, Theme.FsCaption, st.state == StepState.pending ? Theme.Ink400 : Theme.Ink900, st.state == StepState.current);
                label.tooltip = st.hint;
                Ui.Kids(line, dot, Ui.Grow(label), Ui.T(st.time, Theme.FsXs, Theme.Ink500, false, false));
                box.Add(line);
            }
            if (!string.IsNullOrEmpty(v.lost)) box.Add(Ui.T($"Time lost: {v.lost}", Theme.FsXs, Theme.ToneInk(Tone.warn)));
            if (!string.IsNullOrEmpty(v.truckId) && (selected == null || selected.kind != EntityKind.truck))
            {
                string id = v.truckId;
                var b = StyleRp.Act($"Show {id}", () => Select(new EntityRef(EntityKind.truck, id)), StyleRp.Variant.secondary);
                b.style.alignSelf = Align.FlexStart;
                b.style.marginTop = 6;
                box.Add(b);
            }
            body.Add(box);
        }

    }
}
