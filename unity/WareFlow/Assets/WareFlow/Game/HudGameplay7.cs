using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>Round 7's yard orders (YardOrders.TruckActions: the truck panel's actions and its right-click menu).</summary>
    public static class Round7Orders
    {
        /// <summary>An outbound truck's order at risk of missing its time: ring its customer for the longest later time (Promises); null otherwise.</summary>
        public static YardOrder Call(GameState s, Shipment sh, Sim.Commands.GameCommands cmd)
        {
            var v = Gameplay7Views.Promise(s, sh);
            if (!v.show || v.buttons.Count == 0) return null;
            var b = v.buttons[v.buttons.Count - 1];
            string id = sh.id;
            int minutes = b.minutes;
            return new YardOrder { id = "later-time", label = $"Ask {sh.customer} {b.label}", hint = b.hint, disabled = v.refusal != null, run = () => cmd.AgreeLaterTime(id, minutes) };
        }
    }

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
            toggle.SetEnabled(v.can);
            Ui.Kids(row, Ui.Grow(text), toggle);
            sec.Add(row);
            FloorUi.Hint(sec, v.hint, 6);
        }

        /// <summary>A forklift panel's work role (Systems/ForkliftRoles): any work, goods in or goods out, and what it means.</summary>
        void ForkliftRoleBlock(VisualElement c, GameState s, Forklift f)
        {
            var v = Gameplay7Views.Role(s, f);
            var cmd = runner.Commands;
            string id = f.id;
            var sec = Ui.Section(c, "Work", Sim.Config.FORKLIFT_ROLE.names[(int)v.role]);
            var seg = Ui.Segmented(v.role, new[] { (ForkliftRole.any, "Any work"), (ForkliftRole.goodsIn, "Goods in"), (ForkliftRole.goodsOut, "Goods out") }, r =>
            {
                var res = cmd.SetForkliftRole(id, r);
                if (res != null && !res.ok) Toast("Not possible", res.message, NotificationSeverity.warning);
                else if (res != null) Sound(SoundId.click);
                panelDirty = true;
            });
            string[] titles = { "Deliveries and orders alike", "Unloading, put-away, stock moves and counts", "Picking and loading orders" };
            for (int i = 0; i < seg.childCount && i < titles.Length; i++) seg[i].tooltip = titles[i];
            seg.style.marginTop = 4;
            seg.style.alignSelf = Align.FlexStart;
            sec.Add(seg);
            FloorUi.Hint(sec, $"{v.text} Fleet: {v.counts[0]} on any work, {v.counts[1]} goods in, {v.counts[2]} goods out. A job you give it yourself it does whatever its role.", 6);
            if (v.warning != null) FloorUi.Note(sec, v.warning, Tone.warn);
        }

        /// <summary>The Stock tab's Reorder levels (Systems/ReorderLevels): a line per product, its free pallets and its level to choose.</summary>
        void ReorderLevelsSection(VisualElement c, GameState s)
        {
            var v = Gameplay7Views.Reorders(s);
            if (v.rows.Count == 0) return;
            var cmd = runner.Commands;
            var body = Ui.Section(c, "Reorder levels", v.aside);
            foreach (var r in v.rows)
            {
                var row = Ui.Row(9);
                StylePa.ListRow(row, body, 40);
                var name = new VisualElement();
                name.Add(StylePa.Text(r.name, Theme.FsMeta, Theme.Ink800, 600));
                name.Add(StylePa.Text(r.text, Theme.FsCaption, r.tone == Tone.warn ? Theme.Amber700 : r.tone == Tone.good ? Theme.Green700 : Theme.Ink500, 500));
                string sku = r.sku;
                var options = new (int, string)[Sim.Config.REORDER_LEVEL.levels.Length];
                for (int i = 0; i < options.Length; i++)
                {
                    int n = Sim.Config.REORDER_LEVEL.levels[i];
                    options[i] = (n, n == 0 ? "Off" : $"{n}");
                }
                var seg = Ui.Segmented(r.level, options, n => Ping(cmd.SetReorderLevel(sku, n)));
                seg.tooltip = "Book a delivery when fewer than this many pallets are free";
                Ui.Kids(row, Ui.Grow(name), seg);
                body.Add(row);
            }
            Hint(body, v.hint);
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
