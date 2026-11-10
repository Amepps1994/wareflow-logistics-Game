using System;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Game
{
    /// <summary>
    /// Picture steps for the new elements (Editor/HudShot, round 3): a research project started as the Company tab starts
    /// it, finished at once, or projects marked finished; a challenge started as the title screen starts it; the title
    /// screen's Challenges list; a challenge result kept as if it had been played. Nothing reaches the player's saves: a
    /// challenge is only saved, and a result only written, in a run with its own saves folder.
    /// </summary>
    public sealed partial class Hud
    {
        bool ElementsShotStep(string what, string arg)
        {
            var net = runner.Net;
            switch (what)
            {
                case "research":
                {
                    // "research:start:scanners" (as Start, both presses), "research:finish" (the one in hand ready now),
                    // "research:done:wrap+maintenance" (marked finished, for a picture of a later programme)
                    var p = arg.Split(':');
                    if (p[0] == "start" && p.Length > 1)
                    {
                        var r = runner.Commands.StartResearch(p[1]);
                        Debug.Log($"WareFlow HUD shot: research:{arg} -> {(r.ok ? "ok" : "refused")}: {r.message}");
                    }
                    else if (p[0] == "finish")
                    {
                        var rs = net.progress.research;
                        if (rs?.readyAt != null) rs.readyAt = net.Active.state.time;
                        net.CheckResearch();
                        Debug.Log($"WareFlow HUD shot: research:finish -> {string.Join(", ", net.progress.research?.done ?? new System.Collections.Generic.List<string>())}");
                    }
                    else if (p[0] == "done" && p.Length > 1)
                    {
                        var rs = net.progress.research ??= new ResearchState();
                        foreach (var id in p[1].Split('+'))
                            if (Research.ById(id) != null && !rs.done.Contains(id)) rs.done.Add(id);
                        Debug.Log($"WareFlow HUD shot: research:{arg} -> {string.Join(", ", rs.done)}");
                    }
                    panelDirty = true;
                    return true;
                }
                case "challenge":
                {
                    // "challenge:turnaround" starts it as Play does (from seed 20481, so the pictures repeat)
                    var d = Challenges.ById(arg);
                    if (d != null) runner.StartChallenge(d, 20481);
                    Debug.Log($"WareFlow HUD shot: challenge:{arg} -> {(d == null ? "no such challenge" : $"on day {net.Active.state.day}, saved: {runner.CanSave}")}");
                    return true;
                }
                case "challenges":
                    // "challenges:open" shows the title screen's list, "challenges:off" the menu again
                    ShowTitle(false);
                    challengesOpen = arg != "off";
                    titleDirty = true;
                    return true;
                case "stars":
                {
                    // "stars:turnaround:3" keeps a result as if it had been played (in memory unless the run has its own folder)
                    var p = arg.Split(':');
                    var d = p.Length > 1 ? Challenges.ById(p[0]) : null;
                    if (d != null && int.TryParse(p[1], out int n)) ChallengeStore.Record(d.id, Math.Max(0, Math.Min(3, n)), n > 0 ? d.stars[Math.Max(0, Math.Min(2, n - 1))] : 0);
                    Debug.Log($"WareFlow HUD shot: stars:{arg} -> {ChallengeStore.TotalStars} stars in all");
                    titleDirty = true;
                    return true;
                }
                default:
                    return false;
            }
        }
    }
}
