using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD for round 7's gameplay feature enhancements (Config/Gameplay7). Each block is drawn from a Sim/UiModel view
    /// (Gameplay7Views) and called from its panel or page with one line, so the panels themselves barely change.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>
        /// The order panel's call to its customer (Systems/Promises): while the order is at risk of missing its time, a note
        /// and a button per later time it could ask for (off, with the reason, when the customer would refuse); once agreed,
        /// what was agreed.
        /// </summary>
        void PromiseBlock(VisualElement c, GameState s, Shipment sh)
        {
            var v = Gameplay7Views.Promise(s, sh);
            if (!v.show) return;
            TruckUi.Note(c, v.text, v.tone);
            if (v.buttons.Count == 0) return;
            var row = Ui.Row(8);
            row.style.marginTop = 6;
            string id = sh.id;
            foreach (var b in v.buttons)
            {
                int minutes = b.minutes;
                var btn = StyleRp.Act(b.label, null, StyleRp.Variant.secondary, v.refusal == null, b.hint);
                // the second click of a double-click is dropped (YardOrderButtons)
                btn.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.clickCount > 1 || v.refusal != null) return;
                    Run(() => runner.Commands.AgreeLaterTime(id, minutes));
                });
                row.Add(btn);
            }
            c.Add(row);
        }

        /// <summary>A dock panel's express door switch (Systems/ExpressDoor), for a door that loads orders.</summary>
        void ExpressDoorBlock(VisualElement c, GameState s, Dock d)
        {
            var v = Gameplay7Views.Express(s, d);
            if (v == null) return;
            var cmd = runner.Commands;
            string id = d.id;
            var sec = Ui.Section(c, "Express door", v.on ? (v.due ? "kept clear" : "on") : "off");
            var row = Ui.Row(8);
            row.style.marginTop = 4;
            var text = StylePa.Text(v.text, Theme.FsCaption, v.on ? Theme.Blue700 : Theme.Ink500, v.on ? 700 : 500, false);
            bool on = v.on;
            var toggle = StylePa.Switch(on, () => Ping(cmd.SetExpressDoor(id, !on)), "Keep for express and rush orders");
            Ui.Kids(row, Ui.Grow(text), toggle);
            sec.Add(row);
            FloorUi.Hint(sec, v.hint, 6);
        }

        /// <summary>A client card's back orders switch (Systems/BackOrders), under its key account line.</summary>
        void BackOrderLine(VisualElement box, string contractId)
        {
            var v = Gameplay7Views.BackOrder(runner.Net.Active.state, contractId);
            if (v == null) return;
            var cmd = runner.Commands;
            var row = Ui.Row(8);
            row.style.marginTop = 6;
            row.tooltip = v.hint;
            var text = StylePa.Text(v.text, Theme.FsCaption, v.on ? Theme.Blue700 : Theme.Ink500, v.on ? 700 : 500, false);
            bool on = v.on;
            var toggle = StylePa.Switch(on, () => Ping(cmd.SetBackOrders(contractId, !on)), "Back orders");
            Ui.Kids(row, Ui.Grow(text), toggle);
            box.Add(row);
        }

        /// <summary>The order panel's line to its back order, or to the order it follows (Systems/BackOrders).</summary>
        void BackOrderKv(VisualElement kvs, GameState s, Shipment sh)
        {
            var v = Gameplay7Views.BackOrderOf(s, sh);
            if (v == null) return;
            string id = v.id;
            if (v.listed) TruckUi.KvLink(kvs, v.label, $"#{id} · {v.text}", () => FollowYardLink(new EntityRef(EntityKind.shipment, id)));
            else TruckUi.Kv(kvs, v.label, $"#{id} · {v.text}");
        }
    }
}
