using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The guided shift's express order after it has left (OrderViews.FirstOrder): a card in the left column, under the
    /// guided shift's card, that says when the order should arrive while it is on its way and, once it is delivered, what it
    /// paid, on time or how late, and the XP it earned, with a link to the order. It shows once per career session: an
    /// order already paid when the career came on screen is not news, and once the paid card is closed it stays closed.
    /// </summary>
    public sealed partial class Hud
    {
        VisualElement firstOrderBox;
        /// <summary>The career (network) the card last looked at: another career on screen starts it afresh.</summary>
        Network firstOrderNet;
        /// <summary>The player closed the card while the order was on its way (its payday still shows, once).</summary>
        bool firstOrderWaitClosed;
        /// <summary>The payday has been closed, or was already in when this career came on screen.</summary>
        bool firstOrderDone;
        string firstOrderSig = "";

        void UpdateFirstOrder(GameState s, bool playing)
        {
            if (leftStack == null) return;
            if (firstOrderBox == null)
            {
                // under the guided shift's card, over the day report and the notices
                firstOrderBox = new VisualElement { name = "First order", pickingMode = PickingMode.Ignore };
                leftStack.Insert(leftStack.IndexOf(tutorialCard) + 1, firstOrderBox);
            }
            if (!ReferenceEquals(firstOrderNet, watchedNet))
            {
                firstOrderNet = watchedNet;
                firstOrderWaitClosed = false;
                var then = OrderViews.FirstOrder(s);
                firstOrderDone = then != null && then.paid;
            }
            // (once it is done, nothing to read for the rest of the session)
            var news = playing && !firstOrderDone ? OrderViews.FirstOrder(s) : null;
            bool show = news != null && (news.paid || !firstOrderWaitClosed);
            string sig = show ? $"{news.shipmentId}|{news.title}|{news.detail}" : "";
            if (sig == firstOrderSig) return;
            firstOrderSig = sig;
            firstOrderBox.Clear();
            if (!show) return;
            bool paid = news.paid;
            string id = news.shipmentId;
            // the left column's card: a calendar while it is on its way, a check once paid on time, a warning once paid late
            var c = StyleOv.Card();
            Theme.Border(c, Theme.Blue200);
            var badge = !paid
                ? StyleOv.Badge(StyleOv.Glyph.calendarClock, Theme.Blue100, Theme.Blue600, 24, 15, 7)
                : news.onTime
                    ? StyleOv.Badge(StyleOv.Glyph.circleCheck, Theme.Green100, Theme.Green600, 24, 15, 7)
                    : StyleOv.Badge(StyleOv.Glyph.triangleAlert, Theme.Amber100, Theme.Amber600, 24, 15, 7);
            var close = StyleOv.IconBtn(StyleOv.Glyph.x, () =>
            {
                if (paid) firstOrderDone = true;
                else firstOrderWaitClosed = true;
            }, "Close");
            var head = Ui.Row(8);
            head.style.alignItems = Align.Center;
            Ui.Kids(head, badge, StyleOv.Eyebrow(paid ? "First order · paid" : "First order · on its way", Theme.FsXs, Theme.Ink500), close);
            c.Add(head);
            var title = StyleOv.T(news.title, Theme.FsSub, Theme.Ink900, 800);
            title.style.marginTop = 9;
            title.style.marginBottom = 3;
            c.Add(title);
            c.Add(StyleOv.T(news.detail, Theme.FsMeta, Theme.Ink600));
            var actions = Ui.Row(6);
            actions.style.marginTop = 11;
            Ui.Kids(actions, StyleOv.Btn("Show the order", () => ViewTruckShipment(id), StyleOv.Kind.secondary));
            if (paid) Ui.Kids(actions, StyleOv.Btn("Continue", () => firstOrderDone = true, StyleOv.Kind.ghost));
            c.Add(actions);
            firstOrderBox.Add(c);
        }
    }
}
