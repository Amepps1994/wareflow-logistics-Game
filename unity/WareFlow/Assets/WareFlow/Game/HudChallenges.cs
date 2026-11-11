using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// Challenges on the title screen and over the game (round 3, new game elements): the title card's Challenges entry
    /// with the stars earned, the list (each challenge's best, Play, or what it needs to open), the challenge in its own
    /// save to carry on with, and the Overview's card while a challenge runs. The results are kept by ChallengeStore.
    /// </summary>
    public sealed partial class Hud
    {
        bool challengesOpen;
        /// <summary>A challenge waiting for the second press of its Play, which would replace the one in progress.</summary>
        string confirmChallenge;

        /// <summary>The simulation tells the game each new star and each challenge's end; the best is kept on this computer.</summary>
        // (UNITY_5_3_OR_NEWER, as in WindowState: a plain .NET compile of these sources has no scripting module for the attribute)
#if UNITY_5_3_OR_NEWER
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
#endif
        static void WatchChallenges() => Network.onChallenge = (id, stars, best) => ChallengeStore.Record(id, stars, best);

        /// <summary>The challenge in its own save: which, its stars, whether it is over and its day; null when there is none.</summary>
        sealed class SavedChallenge
        {
            public string id;
            public int stars;
            public bool over;
            public int day;
        }

        DateTime savedChallengeAt;
        SavedChallenge savedChallenge;

        SavedChallenge ChallengeInSave()
        {
            string path = GameRunner.SlotPath(GameRunner.CHALLENGE_SLOT);
            try
            {
                if (!File.Exists(path)) return savedChallenge = null;
                var at = File.GetLastWriteTimeUtc(path);
                if (at == savedChallengeAt) return savedChallenge;
                savedChallengeAt = at;
                var state = JObject.Parse(File.ReadAllText(path))["state"] as JObject;
                var ch = state?["progress"]?["challenge"] as JObject;
                savedChallenge = ch == null ? null : new SavedChallenge { id = (string)ch["id"], stars = (int?)ch["stars"] ?? 0, over = (bool?)ch["over"] ?? false, day = (int?)state["day"] ?? 1 };
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: the challenge save could not be read ({e.Message}).");
                savedChallenge = null;
            }
            return savedChallenge;
        }

        static string Stars(int n, int of = 3) => new string('★', Math.Max(0, n)) + new string('☆', Math.Max(0, of - n));

        /// <summary>The title card's way in: a white row with the trophy, the stars earned and what is new.</summary>
        VisualElement ChallengesEntry()
        {
            var o = Ui.Row(12);
            o.style.marginTop = 10;
            o.style.paddingTop = 12;
            o.style.paddingBottom = 12;
            o.style.paddingLeft = 14;
            o.style.paddingRight = 14;
            Round(o, 14);
            var icon = new FloorGlyph("trophy", Theme.Amber600, 22);
            var text = new VisualElement();
            Ui.Grow(text);
            var t = Ui.T("Challenges", Theme.FsBody, Theme.Ink900, false, false);
            Theme.Weight(t, 700);
            text.Add(t);
            var saved = ChallengeInSave();
            string sub = saved != null && Challenges.ById(saved.id) != null
                ? $"{Challenges.ById(saved.id).title} in progress, day {saved.day} · {ChallengeStore.TotalStars} of {ChallengeStore.MaxStars} stars"
                : $"Six set starts with three stars to earn · {ChallengeStore.TotalStars} of {ChallengeStore.MaxStars} stars";
            var s = Ui.T(sub, Theme.FsMeta, Theme.Ink500);
            s.style.marginTop = 3;
            text.Add(s);
            var go = Ui.T("›", Theme.FsH2, Theme.Ink400, false, false);
            Ui.Kids(o, icon, text, go);
            return StyleTs.Press(o, () =>
            {
                challengesOpen = true;
                confirmChallenge = null;
                Refresh();
            }, hover =>
            {
                o.style.backgroundColor = hover ? Theme.Amber50 : Theme.Paper;
                Theme.Border(o, hover ? Theme.Amber100 : Theme.Ink150);
                o.style.translate = new Translate(0, hover ? -1 : 0);
            });
        }

        void BuildChallenges(VisualElement c)
        {
            var head = Ui.Row(10);
            head.style.alignItems = Align.Center;
            var title = Ui.T("Challenges", Theme.FsH1, Theme.Ink900, false, false);
            Theme.Weight(title, 800);
            var total = Ui.T($"{ChallengeStore.TotalStars} of {ChallengeStore.MaxStars} ★", Theme.FsBody, Theme.Amber700, false, false);
            Theme.Weight(total, 700);
            Ui.Kids(head, StyleTs.Btn("‹ Back", () =>
            {
                challengesOpen = false;
                confirmChallenge = null;
                Refresh();
            }, StyleTs.Kind.Ghost), Ui.Grow(title), total);
            c.Add(head);
            var intro = Ui.T("Short careers that start in a set situation, against the clock: earn up to three stars, and stars open the harder ones. A challenge plays in a save of its own, so your careers stay as they are. It earns no goals, daily targets, achievements, league places or perks.", Theme.FsMeta, Theme.Ink600);
            intro.style.marginTop = 10;
            c.Add(intro);
            var saved = ChallengeInSave();
            var savedDef = saved != null ? Challenges.ById(saved.id) : null;
            if (savedDef != null)
            {
                var row = Ui.Row(10);
                row.style.marginTop = 12;
                Pad(row, 10, 12);
                Round(row, 12);
                row.style.backgroundColor = Theme.Blue50;
                Theme.Border(row, Theme.Blue200);
                var info = new VisualElement();
                Ui.Grow(info);
                var name = Ui.T($"{savedDef.title}{(saved.over ? " (over)" : "")}", Theme.FsBody, Theme.Ink900, false, false);
                Theme.Weight(name, 700);
                info.Add(name);
                var line = Ui.T($"Day {saved.day} · {Stars(saved.stars)}{(saved.over ? " · play on freely" : "")}", Theme.FsCaption, Theme.Ink500, false, false);
                line.style.marginTop = 2;
                info.Add(line);
                Ui.Kids(row, info, StyleTs.Btn(runner.InChallenge && !runner.InTitle ? "Back to it" : "Continue", () =>
                {
                    if (!runner.LoadSlot(GameRunner.CHALLENGE_SLOT)) Refresh(null, "The challenge's save could not be read.");
                    else
                    {
                        challengesOpen = false;
                        Refresh();
                    }
                }, StyleTs.Kind.Primary));
                c.Add(row);
            }
            int earned = ChallengeStore.TotalStars;
            foreach (var d in Challenges.ALL)
            {
                var best = ChallengeStore.Of(d.id);
                bool open = earned >= d.unlock;
                var row = Ui.Row(10, false);
                row.style.marginTop = 8;
                Pad(row, 10, 12);
                Round(row, 12);
                row.style.backgroundColor = Theme.Paper;
                Theme.Border(row, Theme.Ink100);
                if (!open) row.style.opacity = 0.7f;
                var info = new VisualElement();
                Ui.Grow(info);
                var top = Ui.Row(8);
                var name = Ui.T(d.title, Theme.FsBody, Theme.Ink900, false, false);
                Theme.Weight(name, 700);
                var stars = Ui.T(Stars(best?.stars ?? 0), Theme.FsBody, (best?.stars ?? 0) > 0 ? Theme.Amber600 : Theme.Ink300, false, false);
                Ui.Kids(top, name, stars);
                info.Add(top);
                var blurb = Ui.T(d.blurb, Theme.FsMeta, Theme.Ink600);
                blurb.style.marginTop = 2;
                info.Add(blurb);
                var site = Sites.SiteDef(d.site);
                var facts = Ui.T($"{site.@short} · {d.days} days{(d.difficulty == Difficulty.demanding ? " · demanding clients" : "")} · stars at {Challenges.StarsText(d)}", Theme.FsCaption, Theme.Ink500);
                facts.style.marginTop = 3;
                info.Add(facts);
                if (best != null)
                {
                    var b = Ui.T($"Your best: {Challenges.Value(d, best.best)}", Theme.FsCaption, Theme.Green700);
                    b.style.marginTop = 2;
                    info.Add(b);
                }
                row.Add(info);
                if (!open)
                {
                    var need = Ui.T($"Needs {d.unlock} ★ ({earned} so far)", Theme.FsCaption, Theme.Ink500, false, false);
                    need.style.alignSelf = Align.Center;
                    row.Add(need);
                }
                else
                {
                    string id = d.id;
                    bool replaces = savedDef != null && !saved.over;
                    bool armed = confirmChallenge == id;
                    var play = StyleTs.Btn(armed ? "Replace it?" : "Play", () => PlayChallenge(id, replaces), armed ? StyleTs.Kind.Danger : StyleTs.Kind.Secondary, null,
                        replaces ? $"Starts {d.title} in place of the {savedDef.title} challenge in progress" : $"Starts {d.title}: {d.days} days from 08:00");
                    play.style.alignSelf = Align.Center;
                    row.Add(play);
                }
                c.Add(row);
            }
            if (!string.IsNullOrEmpty(titleError))
            {
                var err = Ui.T(titleError, Theme.FsMeta, Theme.Red700);
                err.style.marginTop = 10;
                c.Add(err);
            }
        }

        void PlayChallenge(string id, bool replaces)
        {
            var d = Challenges.ById(id);
            if (d == null) return;
            // a challenge in progress is replaced only on a second press
            if (replaces && confirmChallenge != id)
            {
                confirmChallenge = id;
                Refresh();
                return;
            }
            confirmChallenge = null;
            challengesOpen = false;
            runner.StartChallenge(d);
            Refresh();
        }

        /// <summary>The Overview's challenge card while one runs: its stars, the measure now and the time left, and the way to the Company tab.</summary>
        void ChallengeCard(VisualElement c, GameState s)
        {
            var net = runner.Net;
            if (net.progress.challenge == null) return;
            var v = ElementsViews.Challenge(net.States, net.progress, s);
            if (v == null) return;
            var body = Ui.Section(c, "Challenge");
            var box = StylePa.Box(Theme.Amber50, Theme.Amber100);
            StylePa.Pad(box, 9, 12, 9, 12);
            var head = Ui.Row(8);
            Ui.Kids(head, Ui.Grow(StylePa.Text(v.title, Theme.FsBody, Theme.Ink900, 700)), StylePa.Text(Stars(v.stars, v.targets.Count), Theme.FsSub, Theme.Amber600, 700, false));
            box.Add(head);
            string next = v.stars < v.targets.Count ? $" Next: {v.targets[v.stars].text}." : "";
            var now = StylePa.Text($"{Challenges.Cap(v.now)}.{next}", Theme.FsCaption, Theme.Ink700, 600);
            now.style.marginTop = 3;
            box.Add(now);
            var left = StylePa.Text(v.left, Theme.FsCaption, Theme.Ink500);
            left.style.marginTop = 2;
            box.Add(left);
            var all = OvLink("The challenge on the Company tab", () => OpenTab(HudTab.company));
            all.style.marginTop = 4;
            box.Add(all);
            body.Add(box);
        }
    }
}
