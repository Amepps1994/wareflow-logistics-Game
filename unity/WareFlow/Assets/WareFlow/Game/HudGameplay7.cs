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
    }
}
