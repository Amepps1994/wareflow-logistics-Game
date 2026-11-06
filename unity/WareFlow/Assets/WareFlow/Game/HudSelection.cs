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

        static void Gone(VisualElement c, string text) => Ui.Add(c, text, 13, Ui.Muted).style.marginTop = 10;

        /// <summary>The title block: a name, a line under it and a status chip.</summary>
        static void Head(VisualElement c, string title, string sub, string chip, Tone tone)
        {
            var r = Ui.Row();
            r.style.marginTop = 8;
            var col = new VisualElement();
            col.Add(Ui.T(title, 17, Ui.Ink, true));
            if (!string.IsNullOrEmpty(sub)) col.Add(Ui.T(sub, 12, Ui.Muted));
            Ui.Kids(r, Ui.Grow(col), chip != null ? Ui.Chip(chip, tone) : null);
            c.Add(r);
        }

        /// <summary>A note in a tone: why something waits, and what can be done.</summary>
        void Reason(VisualElement c, WaitReason w)
        {
            if (w == null) return;
            var box = Ui.CardBox(w.tone);
            box.Add(Ui.T(w.title, 13, Ui.Ink, true));
            if (!string.IsNullOrEmpty(w.detail)) box.Add(Ui.T(w.detail, 12, Ui.Muted));
            if (!string.IsNullOrEmpty(w.action)) box.Add(Ui.T(w.action, 12, Ui.ToneColor(Tone.info)));
            if (w.cause != null)
            {
                var cause = w.cause;
                var b = Ui.Btn($"Show {cause.id}", () => Select(cause));
                b.style.alignSelf = Align.FlexStart;
                b.style.marginTop = 4;
                box.Add(b);
            }
            c.Add(box);
        }

        static VisualElement Actions(VisualElement c)
        {
            var a = new VisualElement();
            a.style.flexDirection = FlexDirection.Row;
            a.style.flexWrap = Wrap.Wrap;
            a.style.marginTop = 4;
            c.Add(a);
            return a;
        }

        static Button ActionButton(VisualElement row, string label, System.Action run, bool primary = false, bool enabled = true, string tip = null)
        {
            var b = Ui.Btn(label, run, primary, enabled, tip);
            b.style.marginRight = 4;
            b.style.marginTop = 4;
            row.Add(b);
            return b;
        }

        void TrackingBlock(VisualElement c, GameState s, TrackingView v)
        {
            var body = Ui.Section(c, $"Shipment {v.id}", v.pallets);
            var box = Ui.CardBox(v.tone);
            var r = Ui.Row();
            Ui.Kids(r, Ui.Grow(Ui.T(v.route, 13, Ui.Ink, true)), Ui.Chip(v.status, v.tone));
            box.Add(r);
            if (!string.IsNullOrEmpty(v.detail)) box.Add(Ui.T(v.detail, 12, Ui.Muted));
            foreach (var st in v.steps)
            {
                var line = Ui.Row(8);
                line.style.marginTop = 4;
                var dot = new VisualElement();
                dot.style.width = 9;
                dot.style.height = 9;
                Ui.Round(dot, 4.5f);
                dot.style.backgroundColor = st.state == StepState.done ? Ui.ToneColor(Tone.good) : st.state == StepState.current ? Ui.ToneColor(Tone.info) : new Color(1, 1, 1, 0.15f);
                var label = Ui.T(st.label, 12, st.state == StepState.pending ? Ui.Faint : Ui.Ink, st.state == StepState.current);
                label.tooltip = st.hint;
                Ui.Kids(line, dot, Ui.Grow(label), Ui.T(st.time, 11, Ui.Muted, false, false));
                box.Add(line);
            }
            if (!string.IsNullOrEmpty(v.lost)) box.Add(Ui.T($"Time lost: {v.lost}", 11, Ui.ToneColor(Tone.warn)));
            if (!string.IsNullOrEmpty(v.truckId) && (selected == null || selected.kind != EntityKind.truck))
            {
                string id = v.truckId;
                var b = Ui.Btn($"Show {id}", () => Select(new EntityRef(EntityKind.truck, id)));
                b.style.alignSelf = Align.FlexStart;
                b.style.marginTop = 6;
                box.Add(b);
            }
            body.Add(box);
        }

    }
}
