using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The Handbook and the advisor (round 5, new features). The Handbook is a second page of the help dialog: a list of
    /// topics and the page picked, from Sim/UiModel/Handbook. The advisor is a card in the left column that explains a part
    /// of the game the first time it matters (Sim/UiModel/Advisor), once each on this computer; "Got it" puts it away,
    /// "Read more" opens its Handbook page, and "No more tips" turns the advisor off (the Handbook turns it back on).
    /// </summary>
    public sealed partial class Hud
    {
        const string HELP_CONTROLS = "controls", HELP_HANDBOOK = "handbook";

        /// <summary>The help dialog's page, and the Handbook's page within it.</summary>
        string helpPage = HELP_CONTROLS;
        string handbookTopic = "start";

        /// <summary>Open the help on a Handbook page.</summary>
        public void OpenHandbook(string topic)
        {
            helpPage = HELP_HANDBOOK;
            handbookTopic = Handbook.ById(topic).id;
            helpOpen = true;
        }

        /// <summary>What the help shows that the Handbook adds: the page, and the topic.</summary>
        string HandbookSig() => $"{helpPage}|{handbookTopic}|{AdvisorOn}";

        /// <summary>The help's two pages, as a pair of segment buttons for its head.</summary>
        VisualElement HelpPages()
        {
            var row = Ui.Row(0);
            row.style.marginRight = 8;
            var controls = StyleOv.Btn("Controls", () => helpPage = HELP_CONTROLS, helpPage == HELP_CONTROLS ? StyleOv.Kind.segmentOn : StyleOv.Kind.segment, true, true, "Mouse, touch and keyboard");
            var book = StyleOv.Btn("Handbook", () => helpPage = HELP_HANDBOOK, helpPage == HELP_HANDBOOK ? StyleOv.Kind.segmentOn : StyleOv.Kind.segment, true, true, "How each part of the business works");
            Ui.Kids(row, controls, book);
            return row;
        }

        /// <summary>The Handbook page of the help: the topics at the left, the page picked at the right.</summary>
        void BuildHandbook(VisualElement c)
        {
            OvDialogWidth(860);
            var head = Ui.Row(8);
            head.style.marginBottom = 12;
            var close = StyleOv.IconBtn(StyleOv.Glyph.x, () => helpOpen = false, "Close help", 32, 16, 9, true);
            Ui.Kids(head, Ui.Grow(StyleOv.T("Handbook", Theme.FsH1, Theme.Ink900, 800, false)), HelpPages(), close);
            c.Add(head);
            var cols = Ui.Row(20, false);
            var list = new VisualElement();
            list.style.width = 220;
            list.style.flexShrink = 0;
            var page = new VisualElement();
            page.style.flexGrow = 1;
            page.style.flexShrink = 1;
            page.style.minWidth = 0;
            Ui.Kids(cols, list, page);
            c.Add(cols);
            var topic = Handbook.ById(handbookTopic);
            foreach (var t in Handbook.Topics)
            {
                bool on = t.id == topic.id;
                string id = t.id;
                var b = StyleOv.Link(t.title, () => handbookTopic = id, t.blurb, on ? Theme.Blue700 : Theme.Ink700, Theme.FsMeta, on ? 800 : 600, Theme.Blue600);
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                b.style.paddingTop = 5;
                b.style.paddingBottom = 5;
                b.style.paddingLeft = 8;
                b.style.marginBottom = 1;
                if (on)
                {
                    b.style.backgroundColor = Theme.Blue50;
                    Ui.Round(b, 6);
                }
                list.Add(b);
            }
            page.Add(StyleOv.T(topic.title, Theme.FsSub, Theme.Ink900, 800, false));
            var blurb = StyleOv.T(topic.blurb, Theme.FsMeta, Theme.Ink500);
            blurb.style.marginTop = 2;
            blurb.style.marginBottom = 6;
            page.Add(blurb);
            foreach (var para in topic.body)
            {
                if (para.StartsWith("## "))
                {
                    var h = StyleOv.T(para.Substring(3).ToUpperInvariant(), Theme.FsCaption, Theme.Blue600, 700, false);
                    h.style.letterSpacing = Theme.FsCaption * 0.08f;
                    h.style.marginTop = 10;
                    page.Add(h);
                    continue;
                }
                var p = StyleOv.T(para, Theme.FsBody, Theme.Ink700);
                p.style.marginTop = 8;
                page.Add(p);
            }
            // the advisor's switch, under the pages
            var tips = Ui.Row(8);
            tips.style.marginTop = 16;
            var line = StyleOv.T(AdvisorOn ? "The advisor explains each new part of the game the first time it matters." : "The advisor's tips are off.", Theme.FsCaption, Theme.Ink500);
            var sw = StyleOv.Btn(AdvisorOn ? "Turn tips off" : "Turn tips on", () => { GameSettings.Set("advisorTips", !AdvisorOn); advisorOnAt = float.NegativeInfinity; }, StyleOv.Kind.ghost, true, true, null);
            var reset = StyleOv.Btn("Show tips again", ResetAdvisor, StyleOv.Kind.ghost, true, true, "Every tip shows again when its moment comes");
            Ui.Kids(tips, Ui.Grow(line), sw, reset);
            page.Add(tips);
        }

        // ------------------------------------------------------------------------------------------------- the advisor

        VisualElement advisorBox;
        string advisorShown;
        float advisorLookAt, advisorQuietUntil;
        HashSet<string> advisorSeen;

        /// <summary>A picture step showed a tip (batch runs show none by themselves).</summary>
        bool advisorForced;
        bool advisorOnCache = true;
        float advisorOnAt = float.NegativeInfinity;

        /// <summary>The advisor is on (Settings: advisorTips, on unless turned off), read at most twice a second.</summary>
        bool AdvisorOn
        {
            get
            {
                float now = Time.unscaledTime;
                if (now - advisorOnAt < 0.5f && now >= advisorOnAt) return advisorOnCache;
                advisorOnAt = now;
                var all = GameSettings.All;
                advisorOnCache = !(all.TryGetValue("advisorTips", out var v) && v.Type == JTokenType.Boolean && !(bool)v);
                return advisorOnCache;
            }
        }

        HashSet<string> AdvisorSeen
        {
            get
            {
                if (advisorSeen != null) return advisorSeen;
                advisorSeen = new HashSet<string>();
                if (GameSettings.All.TryGetValue("advisorSeen", out var v) && v is JArray a)
                    foreach (var x in a)
                        if (x.Type == JTokenType.String) advisorSeen.Add((string)x);
                return advisorSeen;
            }
        }

        void MarkSeen(string id)
        {
            if (id == null || !AdvisorSeen.Add(id)) return;
            GameSettings.Set("advisorSeen", new JArray(advisorSeen));
        }

        void ResetAdvisor()
        {
            advisorSeen = new HashSet<string>();
            GameSettings.Set("advisorSeen", new JArray());
            GameSettings.Set("advisorTips", true);
            advisorOnAt = float.NegativeInfinity;
        }

        /// <summary>The advisor's card joins the left column after a milestone (HudOverlays.BuildOverlays).</summary>
        void BuildAdvisor(VisualElement stack)
        {
            advisorBox = new VisualElement { name = "Advisor", pickingMode = PickingMode.Ignore };
            int at = milestoneBox != null && milestoneBox.parent == stack ? stack.IndexOf(milestoneBox) + 1 : stack.childCount;
            stack.Insert(at, advisorBox);
            // not in the first moments of a session: the game has its own things to say first
            advisorQuietUntil = Time.unscaledTime + 45f;
        }

        /// <summary>Once a second: the next tip whose moment has come, shown until it is put away (HudOverlays.UpdateOverlays).</summary>
        void UpdateAdvisor(GameState s, Network net, bool playing)
        {
            if (advisorBox == null) return;
            float now = Time.unscaledTime;
            if (now < advisorLookAt) return;
            advisorLookAt = now + 1f;
            if (!playing || net == null || !AdvisorOn || (Application.isBatchMode && !advisorForced))
            {
                if (advisorShown != null) HideAdvisor();
                return;
            }
            if (advisorShown != null || now < advisorQuietUntil) return;
            var tip = Advisor.Next(net.States, net.progress, s, AdvisorSeen);
            if (tip != null) ShowAdvisor(tip);
        }

        void HideAdvisor()
        {
            advisorShown = null;
            advisorBox.Clear();
        }

        /// <summary>Put the card away for good, and keep the next one back a while.</summary>
        void DoneAdvisor(string id)
        {
            MarkSeen(id);
            HideAdvisor();
            advisorQuietUntil = Time.unscaledTime + 90f;
        }

        void ShowAdvisor(AdvisorTip tip)
        {
            advisorShown = tip.id;
            advisorBox.Clear();
            var card = OvCard(Theme.Violet500);
            card.pickingMode = PickingMode.Position;
            var badge = new VisualElement();
            badge.style.width = 22;
            badge.style.height = 22;
            badge.style.backgroundColor = Theme.Violet100;
            Ui.Round(badge, 6);
            badge.style.alignItems = Align.Center;
            badge.style.justifyContent = Justify.Center;
            badge.Add(StyleOv.T("i", Theme.FsMeta, Theme.Violet700, 800, false));
            var x = StyleOv.IconBtn(StyleOv.Glyph.x, () => DoneAdvisor(tip.id), "Got it", 22, 12, 6);
            var head = OvHead(badge, "ADVISOR", Theme.FsCaption, Theme.Violet700, 7, Ui.Grow(new VisualElement()), x);
            card.Add(head);
            var title = StyleOv.T(tip.title, Theme.FsBody, Theme.Ink900, 700);
            title.style.marginTop = 6;
            card.Add(title);
            var text = StyleOv.T(tip.text, Theme.FsMeta, Theme.Ink600);
            text.style.marginTop = 3;
            card.Add(text);
            var foot = Ui.Row(10);
            foot.style.marginTop = 8;
            string topic = tip.topic, tab = tip.tab, id = tip.id;
            var read = OvLink("Read more", () =>
            {
                DoneAdvisor(id);
                OpenHandbook(topic);
            }, "Open the Handbook's page on it");
            var open = tab == null ? null : OvLink(tab == "company" ? "Company tab" : tab == "contracts" ? "Contracts tab" : tab == "staff" ? "Staff tab" : "Open", () =>
            {
                DoneAdvisor(id);
                OpenTabByName(tab);
            }, null);
            var off = OvLink("No more tips", () =>
            {
                DoneAdvisor(id);
                GameSettings.Set("advisorTips", false);
                advisorOnAt = float.NegativeInfinity;
            }, "Turn the advisor off (the Handbook turns it back on)", Theme.Ink500);
            Ui.Kids(foot, read, open, Ui.Grow(new VisualElement()), off);
            card.Add(foot);
            advisorBox.Add(card);
        }

        /// <summary>The tab a tip names, opened as its tab button would open it.</summary>
        void OpenTabByName(string tab)
        {
            if (tab == "company") ShowTab(HudTab.company);
            else if (tab == "contracts") ShowTab(HudTab.contracts);
            else if (tab == "staff") ShowTab(HudTab.staff);
        }
    }
}
