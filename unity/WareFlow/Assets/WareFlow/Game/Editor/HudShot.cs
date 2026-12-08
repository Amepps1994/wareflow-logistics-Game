using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;

namespace WareFlow.Game.EditorTools
{
    /// <summary>
    /// A screenshot of the game as a player sees it, HUD and all, from the command line: the main scene in play mode, a
    /// new game run on for some ticks, a tab open (or a thing selected), the world camera and the HUD rendered to textures
    /// and laid one over the other into a PNG. Slot 1 is neither read nor written.
    ///   Unity.exe -batchmode -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.HudShot.Run
    ///     -shotOut hud.png [-shotTicks 27000] [-shotUnit] [-shotTab contracts] [-shotSelect truck:TRK-2481] [-shotWidth 1920 -shotHeight 1080]
    /// -shotSelect takes a comma-separated list; "run:N" in it runs the game on by N more ticks and takes a picture then
    /// (later hours of the same game, such as the evening or the night); "zoom:D" clears the selection and sets the
    /// camera's distance; "look:x:z:d" closes the panel and puts the camera on plan point (x, z) at distance d;
    /// "assign:TRK-2481:N1" gives a truck a door, as the truck panel's Assign button does; "savefail:on" (off) makes the
    /// slot's saves fail, "pickup:FL-01:first-in-truck:TRK-2481" and "breakdown:FL-01" give a pick-up order and break the
    /// forklift down, "report:next" runs on to the next midnight (unity/README.md has them all, with recipes).
    /// Run it without -nographics and without -quit (it quits when the picture is written).
    /// </summary>
    [InitializeOnLoad]
    public static class HudShot
    {
        const string KEY = "WareFlow.HudShot";

        static HudShot()
        {
            EditorApplication.playModeStateChanged += st =>
            {
                if (st == PlayModeStateChange.EnteredPlayMode && SessionState.GetString(KEY, "") != "")
                {
                    frame = 0;
                    EditorApplication.update += Step;
                }
            };
        }

        static string Arg(string name, string fallback = null)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
                if (args[i] == name) return i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal) ? args[i + 1] : "";
            return fallback;
        }

        public static void Run()
        {
            try
            {
                SceneTools.EnsurePanelSettings();
                EditorSceneManager.OpenScene("Assets/WareFlow/Scenes/WareFlow.unity", OpenSceneMode.Single);
                var runner = UnityEngine.Object.FindAnyObjectByType<GameRunner>();
                if (runner == null) throw new InvalidOperationException("the scene has no GameRunner (WareFlow > Create main scene)");
                runner.loadSaved = false;
                runner.noSave = true;
                runner.showTitle = false;
                // saving only into a folder of the check's own (-wareflowSaveDir), never the player's saves
                if (Arg("-shotSaves") != null && GameRunner.SaveDirOverridden) runner.noSave = false;
                runner.unit = Arg("-shotUnit") != null;
                runner.speed = 0;
                string args = string.Join("\u0001", new[]
                {
                    Arg("-shotOut", "wareflow-hud.png"), Arg("-shotTicks", "27000"), Arg("-shotTab", "overview"), Arg("-shotSelect", ""),
                    Arg("-shotWidth", "1920"), Arg("-shotHeight", "1080"),
                });
                SessionState.SetString(KEY, args);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        static int frame;
        static RenderTexture uiTarget;

        static void Step()
        {
            try
            {
                frame++;
                var a = SessionState.GetString(KEY, "").Split('\u0001');
                string outPath = a[0];
                int ticks = int.Parse(a[1], CultureInfo.InvariantCulture);
                string tab = a[2];
                string select = a[3];
                int width = int.Parse(a[4], CultureInfo.InvariantCulture);
                int height = int.Parse(a[5], CultureInfo.InvariantCulture);
                var runner = UnityEngine.Object.FindAnyObjectByType<GameRunner>();
                var hud = runner != null ? runner.GetComponent<Hud>() : null;
                if (runner == null || hud == null || runner.Net == null || hud.Document == null) return;
                if (frame == 3)
                {
                    runner.speed = 0;
                    runner.FastForward(ticks);
                    // the shadows fitted to the camera as a player's are (the editor's URP asset, put back before the run quits)
                    GraphicsQuality.BeginShotShadows();
                    // the camera sees the picture's shape from the start, so labels land where the world is drawn
                    if (Camera.main != null) Camera.main.aspect = (float)width / height;
                    // the HUD into a texture of the picture's size, at one pixel to a point
                    uiTarget = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                    var ps = UnityEngine.Object.Instantiate(hud.Document.panelSettings);
                    ps.targetTexture = uiTarget;
                    ps.scaleMode = PanelScaleMode.ConstantPixelSize;
                    ps.scale = 1;
                    ps.clearColor = true;
                    ps.colorClearValue = new Color(0, 0, 0, 0);
                    hud.Document.panelSettings = ps;
                    // the pictures to take: each tab named (comma separated), then each thing to select
                    shots = new System.Collections.Generic.List<string>();
                    foreach (var x in tab.Split(',')) if (x != "") shots.Add("tab:" + x);
                    foreach (var x in select.Split(',')) if (x != "") shots.Add(x);
                    next = 0;
                    nextAt = frame + 1;
                    nextAtTime = EditorApplication.timeSinceStartup;
                }
                if (frame < 3 || shots == null) return;
                // a film step under way ("film:90"): a picture every frame, the game's clock stepped a 30th of a second each
                if (filmLeft > 0)
                {
                    if (frame < filmFrom) return;
                    Capture(runner, Path.Combine(Path.GetDirectoryName(outPath) ?? ".", $"{Path.GetFileNameWithoutExtension(outPath)}-{filmName}-{filmShot:0000}.png"), width, height);
                    filmShot++;
                    if (--filmLeft > 0) return;
                    Time.captureDeltaTime = 0;
                    Debug.Log($"WareFlow HUD shot: film {filmName} done ({filmShot} frames)");
                    next++;
                    nextAt = frame + 1;
                    nextAtTime = EditorApplication.timeSinceStartup;
                    if (next < shots.Count) return;
                    EditorApplication.update -= Step;
                    SessionState.EraseString(KEY);
                    UnblockSave();
                    GraphicsQuality.EndShotShadows();
                    EditorApplication.Exit(0);
                    return;
                }
                if (frame == nextAt)
                {
                    string what = shots[next];
                    var kv = what.Split(new[] { ':' }, 2);
                    if (kv[0] == "tab" && Enum.TryParse<HudTab>(kv[1], out var t)) hud.ShowTab(t);
                    else if (kv[0] == "run") runner.FastForward(int.Parse(kv[1], CultureInfo.InvariantCulture));
                    // the game running for the pictures that follow ("speed:1", 0 pauses it again), and a step held for
                    // as many real seconds before its picture ("wait:20"), so what moves and sounds gets to happen
                    else if (kv[0] == "speed") runner.speed = int.Parse(kv[1], CultureInfo.InvariantCulture);
                    else if (kv[0] == "wait") holdFor = double.Parse(kv[1], CultureInfo.InvariantCulture);
                    // a short film from here ("film:90": 90 frames, one picture each, the game's clock stepped a 30th of a
                    // second a frame whatever the picture takes, so what moves moves smoothly), named after the step and
                    // numbered (graphics round 7: the wind, the exhaust and the spray only show moving)
                    else if (kv[0] == "film")
                    {
                        var p = kv[1].Split(':');
                        filmLeft = Math.Max(1, int.Parse(p[0], CultureInfo.InvariantCulture));
                        filmName = p.Length > 1 ? p[1] : $"film{next}";
                        filmShot = 0;
                        filmFrom = frame + 2;
                        Time.captureDeltaTime = 1f / 30;
                        return;
                    }
                    else if (kv[0] == "look")
                    {
                        // the panel closed, nothing selected, the camera on a plan point (x:z:distance)
                        var p = kv[1].Split(':');
                        hud.Select(null);
                        hud.ClosePanel();
                        var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
                        if (rig != null && p.Length >= 3)
                        {
                            rig.target = new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), 0, -float.Parse(p[1], CultureInfo.InvariantCulture));
                            rig.distance = float.Parse(p[2], CultureInfo.InvariantCulture);
                            // and, if given, the way it faces and how steeply it looks down (x:z:distance:yaw:pitch)
                            if (p.Length >= 4) rig.yaw = float.Parse(p[3], CultureInfo.InvariantCulture);
                            if (p.Length >= 5) rig.pitch = float.Parse(p[4], CultureInfo.InvariantCulture);
                        }
                    }
                    else if (kv[0] == "cash" || kv[0] == "level" || kv[0] == "upgrade" || kv[0] == "conveyor")
                    {
                        // set the game up for a picture: cash, levels, an upgrade bought, a conveyor fitted
                        var c = runner.Commands;
                        WareFlow.Sim.Commands.CommandResult r = kv[0] == "cash" ? c.Debug.AddCash(double.Parse(kv[1], CultureInfo.InvariantCulture))
                            : kv[0] == "level" ? c.Debug.LevelUp()
                            : kv[0] == "upgrade" ? (Enum.TryParse<UpgradeId>(kv[1], out var u) ? c.PurchaseUpgrade(u) : null)
                            : c.FitConveyor(kv[1]);
                        Debug.Log($"WareFlow HUD shot: {what} -> {(r == null ? "unknown" : (r.ok ? "ok" : "refused"))}: {r?.message}");
                    }
                    else if (kv[0] == "assign")
                    {
                        // give a truck a door as the player's Assign button does ("assign:TRK-2481:N1")
                        var p = kv[1].Split(':');
                        var r = p.Length >= 2 ? runner.Commands.AssignDock(p[0], p[1]) : null;
                        Debug.Log($"WareFlow HUD shot: {what} -> {(r == null ? "unknown" : (r.ok ? "ok" : "refused"))}: {r?.message}");
                    }
                    else if (kv[0] == "title") hud.ShowTitle(kv[1] == "settings");
                    else if (kv[0] == "tut") Debug.Log($"WareFlow HUD shot: tutorial to {kv[1]} -> {runner.Commands.TutorialAdvance(int.Parse(kv[1], CultureInfo.InvariantCulture))?.ok}");
                    else if (kv[0] == "new") runner.StartNew(kv[1] == "guided", Math.Max(1, runner.FreeSlot()));
                    else if (kv[0] == "save") Debug.Log($"WareFlow HUD shot: save -> {runner.Save()} (slot {runner.Slot})");
                    else if (kv[0] == "load") Debug.Log($"WareFlow HUD shot: load {kv[1]} -> {runner.LoadSlot(int.Parse(kv[1], CultureInfo.InvariantCulture))}");
                    else if (kv[0] == "import") Debug.Log($"WareFlow HUD shot: import -> {runner.ImportFile(kv[1], Math.Max(1, runner.FreeSlot())) ?? "ok"}");
                    else if (kv[0] == "weather")
                    {
                        // draw this weather at once and in full ("weather:rain"; "weather:site" goes back to the site's)
                        var view = runner.GetComponent<WorldView>();
                        if (view != null) view.debugWeather = Enum.TryParse<WeatherKind>(kv[1], out var wk) ? wk : (WeatherKind?)null;
                    }
                    // the ground as wet as given under the debug weather ("wet:0.4": a yard half dried after a shower; "wet:off")
                    else if (kv[0] == "wet")
                    {
                        var view = runner.GetComponent<WorldView>();
                        if (view != null) view.debugWet = kv[1] == "off" ? (float?)null : float.Parse(kv[1], CultureInfo.InvariantCulture);
                    }
                    else if (kv[0] == "heat") hud.SetHeatmap(kv[1] == "on");
                    // the trees without their leaf cards ("leaves:off", on), the rain and snow as before ("precip:off", on, and
                    // the headlights in the air with them):
                    // graphics round 8's before and after in one run (the world is built again for the leaves)
                    else if (kv[0] == "leaves") WorldView.NoLeafCards = kv[1] == "off";
                    else if (kv[0] == "precip") WorldView.BenchNoPrecip = kv[1] == "off";
                    // the wheels' and people's tracks shown or not ("tracks:off", on; kept either way)
                    else if (kv[0] == "tracks") WorldView.HideTracks = kv[1] == "off";
                    // a test plume of puffs at a plan point ("puffs:x:z": WorldEffects.TestPuffs)
                    else if (kv[0] == "puffs")
                    {
                        var p = kv[1].Split(':');
                        runner.GetComponent<WorldView>()?.TestPuffs(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture));
                    }
                    // the Graphics setting for the pictures that follow ("graphics:ultra", high, balanced, low), as Settings
                    // changes it (only the camera's and the scene's parts: the editor keeps its own render pipeline asset)
                    else if (kv[0] == "graphics") GameSettings.Set("graphics", kv[1]);
                    else if (kv[0] == "savefail") SaveFail(runner, kv.Length > 1 && kv[1] == "on");
                    else if (kv[0] == "pickup") PickUp(runner, kv.Length > 1 ? kv[1] : "");
                    else if (kv[0] == "breakdown")
                    {
                        // the forklift breaks down now, as the breakdown event breaks down the one it picks ("breakdown:FL-01";
                        // "breakdown:picked" is the forklift the last pickup step gave its order)
                        string id = kv.Length > 1 ? (kv[1] == "picked" ? picked : kv[1]) : null;
                        Said($"{what} ({id ?? "no forklift"})", runner.Commands.Debug.BreakDownForklift(id));
                    }
                    else if (kv[0] == "report") NextDay(runner);
                    else if (kv[0] == "cutaway")
                    {
                        // the walls and roof for a picture: on, off or auto ("cutaway:setting" goes back to the player's)
                        var view = runner.GetComponent<WorldView>();
                        if (view != null) view.debugCutaway = kv[1] == "setting" ? null : kv[1];
                    }
                    else if (kv[0] == "hud") hudOff = kv[1] == "off";
                    // the sound's state in the log ("audio:now": what is loaded, the loops' and voices' levels, the life and traffic layers)
                    else if (kv[0] == "audio")
                    {
                        var ga = runner.GetComponent<GameAudio>();
                        Debug.Log($"WareFlow HUD shot audio:\n{(ga != null ? ga.DebugState() : "no GameAudio")}");
                    }
                    // the road's traffic in the log ("traffic:now": lane by lane, and the trucks blocking it)
                    else if (kv[0] == "traffic") Debug.Log($"WareFlow HUD shot traffic:\n{runner.GetComponent<WorldView>()?.TrafficDebug()}");
                    else if (kv[0] == "stats")
                    {
                        // triangles by part of the world (each renderer's mesh, grouped by its own or its top object's name), largest first
                        var view = runner.GetComponent<WorldView>();
                        var sums = new System.Collections.Generic.Dictionary<string, (long tris, int count)>();
                        long total = 0;
                        foreach (var r in view.GetComponentsInChildren<Renderer>(false))
                        {
                            var mfl = r.GetComponent<MeshFilter>();
                            Mesh m = r is SkinnedMeshRenderer sk ? sk.sharedMesh : mfl != null ? mfl.sharedMesh : null;
                            if (m == null || !r.enabled) continue;
                            long tc = 0;
                            for (int i = 0; i < m.subMeshCount; i++) tc += (long)m.GetIndexCount(i) / 3;
                            var top = r.transform;
                            while (top.parent != null && top.parent != view.transform && top.parent.parent != view.transform) top = top.parent;
                            string key = (r is SkinnedMeshRenderer ? "person/" + r.name : top.name.StartsWith("TRK") ? "truck/" + r.name : top.name.StartsWith("FL") ? "forklift/" + r.name : top.name + "/" + r.name);
                            sums.TryGetValue(key, out var v);
                            sums[key] = (v.tris + tc, v.count + 1);
                            total += tc;
                        }
                        var list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, (long tris, int count)>>(sums);
                        list.Sort((a, b) => b.Value.tris.CompareTo(a.Value.tris));
                        Debug.Log($"WareFlow HUD shot stats: {total} triangles in {list.Count} groups (all LODs, before culling)");
                        for (int i = 0; i < Math.Min(40, list.Count); i++) Debug.Log($"WareFlow HUD shot stats: {list[i].Value.tris,9} tris  {list[i].Value.count,4} x  {list[i].Key}");
                    }
                    else if (kv[0] == "showroom")
                    {
                        // every vehicle and a few people lined up on a plan point ("showroom:x:z[:heading]"), for model pictures
                        var p = kv[1].Split(':');
                        var view = runner.GetComponent<WorldView>();
                        if (view != null && p.Length >= 2) view.Showroom(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), p.Length >= 3 ? float.Parse(p[2], CultureInfo.InvariantCulture) : 0);
                    }
                    else if (kv[0] == "near")
                    {
                        // the camera on a thing without selecting it (no marker, panel closed), for model pictures:
                        // "near:truck:first:14:200:35" = kind:id(first):distance[:yaw[:pitch]]
                        var p = kv[1].Split(':');
                        hud.Select(null);
                        hud.ClosePanel();
                        var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
                        if (p.Length >= 3 && rig != null && Enum.TryParse<EntityKind>(p[0], out var nk))
                        {
                            var st = runner.Net.Active.state;
                            // staff can be picked by what they do: checker, sorter, walking, break, office, driver
                            string id = p[1] == "first" ? First(st, nk) : nk == EntityKind.staff ? StaffDoing(st, p[1]) ?? p[1] : nk == EntityKind.truck && Enum.TryParse<TruckKind>(p[1], out var tk) ? st.trucks.Find(t => t.kind == tk && t.spawned && t.status != TruckStatus.inTransit && t.status != TruckStatus.completed)?.id ?? p[1] : p[1];
                            var at = WareFlow.Sim.UiModel.Describe.EntityWorldPos(st, WareFlow.Sim.Layout.Site.GetLayout(st), new EntityRef(nk, id));
                            if (at != null)
                            {
                                rig.follow = null;
                                rig.target = new Vector3((float)at.Value.x, (float)at.Value.y + (nk == EntityKind.staff ? 0.9f : 0.6f), -(float)at.Value.z);
                                rig.distance = float.Parse(p[2], CultureInfo.InvariantCulture);
                                if (p.Length >= 4) rig.yaw = float.Parse(p[3], CultureInfo.InvariantCulture);
                                if (p.Length >= 5) rig.pitch = float.Parse(p[4], CultureInfo.InvariantCulture);
                            }
                            Debug.Log($"WareFlow HUD shot: {what} -> {(at == null ? "not found" : $"{id} at {at.Value.x:0.0}, {at.Value.z:0.0}")}");
                        }
                    }
                    else if (kv[0] == "zoom")
                    {
                        // nothing selected and the camera back out to a distance (85 is the opening view)
                        hud.Select(null);
                        var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
                        if (rig != null) rig.distance = float.Parse(kv[1], CultureInfo.InvariantCulture);
                    }
                    // the HUD's own states: account:menu, settings:game, search:TRK, debug:on, help:on, hidehud:on (quiet, off),
                    // profile:Name|Title|badge, rebind:focus:k, buy:extraDock, books:broken (the debug panel's bookkeeping row on
                    // a broken copy of the site; books:now checks the game), problem:crash (stopped, off, settings, withsave, save)
                    else if (hud.ShotStep(kv[0], kv.Length > 1 ? kv[1] : "")) { }
                    else if (Enum.TryParse<EntityKind>(kv[0], out var kind)) hud.Select(new EntityRef(kind, kv[1] == "first" ? First(runner.Net.Active.state, kind) : kv[1] == "picked" ? picked ?? "" : kv[1]));
                    return;
                }
                if (frame < nextAt + 45 || EditorApplication.timeSinceStartup < nextAtTime + holdFor) return;
                // the picture is named after its step, made safe for a file name (a step can hold a path)
                string name = shots[next];
                foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '-');
                name = name.Replace(':', '-');
                if (name.Length > 48) name = name.Substring(0, 24) + "-" + name.Substring(name.Length - 20);
                string file = shots.Count == 1 ? outPath : Path.Combine(Path.GetDirectoryName(outPath) ?? ".", $"{Path.GetFileNameWithoutExtension(outPath)}-{name}.png");
                Capture(runner, file, width, height);
                holdFor = 1.5;
                next++;
                nextAt = frame + 1;
                nextAtTime = EditorApplication.timeSinceStartup;
                if (next < shots.Count) return;
                EditorApplication.update -= Step;
                SessionState.EraseString(KEY);
                UnblockSave();
                GraphicsQuality.EndShotShadows();
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.update -= Step;
                SessionState.EraseString(KEY);
                UnblockSave();
                GraphicsQuality.EndShotShadows();
                EditorApplication.Exit(1);
            }
        }

        static void Said(string what, WareFlow.Sim.Commands.CommandResult r) =>
            Debug.Log($"WareFlow HUD shot: {what} -> {(r == null ? "unknown" : (r.ok ? "ok" : "refused"))}: {r?.message}");

        /// <summary>The folder savefail:on put where the slot's next save writes first (null while there is none).</summary>
        static string saveBlock;

        /// <summary>
        /// Saving the career on screen made to fail for real, and saved, so the "Saving failed" card comes up
        /// ("savefail:on"); "savefail:off" takes away only what "on" made and saves again, and the card goes. SafeFile writes
        /// the slot's text to slotN.json.tmp before it takes the slot's place: a folder of that name stops the write. Only
        /// in a saves folder of the run's own (-shotSaves -wareflowSaveDir), never the player's; the folder goes when the
        /// run ends too.
        /// </summary>
        static void SaveFail(GameRunner runner, bool on)
        {
            if (Arg("-shotSaves") == null || !GameRunner.SaveDirOverridden || !runner.CanSave)
            {
                Debug.LogWarning("WareFlow HUD shot: savefail needs -shotSaves -wareflowSaveDir and a career in a slot, to keep the player's saves.");
                return;
            }
            if (on && saveBlock == null)
            {
                string tmp = GameRunner.SlotPath(runner.Slot) + ".tmp";
                if (File.Exists(tmp) || Directory.Exists(tmp)) Debug.LogWarning($"WareFlow HUD shot: {tmp} is there already; left as it is.");
                else
                {
                    Directory.CreateDirectory(tmp);
                    saveBlock = tmp;
                }
            }
            else if (!on) UnblockSave();
            bool saved = runner.Save();
            Debug.Log($"WareFlow HUD shot: savefail:{(on ? "on" : "off")} -> slot {runner.Slot} {(saved ? "saved" : $"not saved: {runner.SaveError}")}");
        }

        /// <summary>The folder savefail:on made taken away (only that one, and only while it is empty).</summary>
        static void UnblockSave()
        {
            if (saveBlock == null) return;
            try
            {
                Directory.Delete(saveBlock, false);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow HUD shot: {saveBlock} could not be taken away ({e.Message}).");
            }
            saveBlock = null;
        }

        /// <summary>The forklift the last pickup step gave its order ("breakdown:picked").</summary>
        static string picked;

        /// <summary>
        /// A pick-up order as the forklift's orders give it ("pickup:FL-01:P-1042"; "pickup:FL-01:first-in-truck:TRK-2481" for
        /// a pallet still aboard that truck that no forklift is on its way to). Either id may be "first": the first forklift
        /// free to take an order, and the first inbound truck at a door the forklifts unload.
        /// </summary>
        static void PickUp(GameRunner runner, string arg)
        {
            const string IN_TRUCK = "first-in-truck:";
            var s = runner.Net.Active.state;
            var p = arg.Split(new[] { ':' }, 2);
            string fl = p[0] == "first" ? s.forklifts.Find(f => FreeForOrders(s, f))?.id : p[0];
            string pallet = p.Length < 2 ? null : p[1].StartsWith(IN_TRUCK, StringComparison.Ordinal) ? Aboard(s, p[1].Substring(IN_TRUCK.Length)) : p[1];
            var r = !string.IsNullOrEmpty(fl) && !string.IsNullOrEmpty(pallet) ? runner.Commands.ForkliftPickUp(fl, pallet) : null;
            if (r != null && r.ok) picked = fl;
            Said($"pickup:{arg} ({fl ?? "no forklift"}, {pallet ?? "no pallet"})", r);
        }

        /// <summary>A forklift that takes an order now and that the breakdown can come to: running, crewed, charged, forks empty, off the chargers.</summary>
        static bool FreeForOrders(GameState s, Forklift f) =>
            Sim.Systems.EventSystem.CanBreakDown(s, f) && !Sim.Systems.Maintenance.InService(s, f) && Sim.Systems.StaffSystem.Crewed(s, f) && f.battery > Sim.Config.FORKLIFT.criticalBattery;

        /// <summary>A pallet aboard the truck (or "first": the first inbound truck at a door without a conveyor) that no forklift is on its way to.</summary>
        static string Aboard(GameState s, string truckId)
        {
            foreach (var t in s.trucks.Values)
            {
                bool fits = truckId == "first"
                    ? t.direction == TruckDirection.inbound && Sim.Helpers.IsDockedStatus(t) && !string.IsNullOrEmpty(t.assignedDock) && s.docks[t.assignedDock]?.conveyor == null
                    : t.id == truckId;
                if (!fits) continue;
                foreach (var id in t.cargo)
                {
                    var p = s.pallets[id];
                    if (p != null && (string.IsNullOrEmpty(p.taskId) || s.tasks[p.taskId]?.status == TaskStatus.pending)) return p.id;
                }
            }
            return null;
        }

        /// <summary>
        /// Run on until the day on screen closes at midnight ("report:next"): its day report opens, if Settings has them on.
        /// A second of sim time at a go, for at most a day.
        /// </summary>
        static void NextDay(GameRunner runner)
        {
            int day = runner.Net.Active.state.day;
            int most = (int)Math.Ceiling(Sim.Config.Balance.DAY_SIM_SECONDS / Sim.Config.Balance.TICK);
            for (int n = 0; n < most && runner.Net.Active.state.day == day; n += 30) runner.FastForward(30);
            var s = runner.Net.Active.state;
            Debug.Log($"WareFlow HUD shot: report:next -> day {day} {(s.day != day ? "closed" : "still open")} at tick {s.tick} ({Format.ClockString(s.time)} day {s.day}).");
        }

        /// <summary>The first thing of a kind on site ("truck:first"): a truck at a door or in the yard, a forklift, a door, someone on duty.</summary>
        static string First(GameState s, EntityKind kind)
        {
            switch (kind)
            {
                case EntityKind.truck:
                    return s.trucks.Find(t => Sim.Helpers.IsDockedStatus(t))?.id ?? s.trucks.Find(t => t.spawned && t.status != TruckStatus.inTransit)?.id ?? "";
                case EntityKind.forklift:
                    return s.forklifts.Find(f => !string.IsNullOrEmpty(f.taskId))?.id ?? s.forklifts.Find(f => true)?.id ?? "";
                case EntityKind.dock:
                    return s.docks.Find(d => !string.IsNullOrEmpty(d.truckId))?.id ?? s.docks.Find(d => true)?.id ?? "";
                case EntityKind.staff:
                    return s.staff.Find(m => m.status == StaffStatus.working)?.id ?? "";
                case EntityKind.shipment:
                    // the most urgent open order, as the Overview's Orders list has it first
                    var board = Sim.UiModel.OrderViews.Board(s);
                    return board.rows.Count > 0 ? board.rows[0].id : "";
                default:
                    return "";
            }
        }

        /// <summary>The first member of staff doing something (for "near:staff:checker" and the like), or null.</summary>
        static string StaffDoing(GameState s, string what)
        {
            foreach (var m in s.staff.ValuesInPlace)
            {
                if (m.status == StaffStatus.offsite) continue;
                bool hit = what switch
                {
                    "checker" => m.role == StaffRole.checker && m.status == StaffStatus.working && m.speed <= 0.05,
                    "sorter" => m.role == StaffRole.sorter && m.status == StaffStatus.working,
                    "walking" => m.speed > 0.3 && m.status != StaffStatus.offsite,
                    "break" => m.post is PostBreak && m.speed <= 0.05,
                    "office" => m.post is PostOffice && m.status == StaffStatus.working,
                    "driver" => m.post is PostForklift && m.status == StaffStatus.working,
                    _ => false,
                };
                if (hit) return m.id;
            }
            return null;
        }

        static System.Collections.Generic.List<string> shots;
        /// <summary>A film step's frames still to take, the next one's number, the frame it starts on and its name.</summary>
        static int filmLeft, filmShot, filmFrom;
        static string filmName;
        /// <summary>The HUD left out of the pictures from a "hud:off" step on (the world alone, for model pictures).</summary>
        static bool hudOff;
        static int next, nextAt;
        static double nextAtTime;
        /// <summary>How long (real seconds) a step is held before its picture: 1.5, or a wait step's own.</summary>
        static double holdFor = 1.5;

        /// <summary>The world camera and the HUD's texture laid one over the other into a PNG.</summary>
        static void Capture(GameRunner runner, string outPath, int width, int height)
        {
            {
                var cam = Camera.main;
                var world = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = world;
                bool batching = UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching;
                UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching = false;
                cam.Render();
                cam.Render();
                UnityEngine.Rendering.GraphicsSettings.useScriptableRenderPipelineBatching = batching;
                cam.targetTexture = null;
                var baseTex = Read(world, width, height);
                var px = baseTex.GetPixels();
                if (!hudOff)
                {
                    var uiTex = Read(uiTarget, width, height);
                    var ui = uiTex.GetPixels();
                    for (int i = 0; i < px.Length; i++)
                    {
                        // the panel is drawn over a clear texture: its colours come premultiplied by their cover
                        var u = ui[i];
                        px[i] = new Color(u.r + px[i].r * (1 - u.a), u.g + px[i].g * (1 - u.a), u.b + px[i].b * (1 - u.a), 1);
                    }
                }
                else for (int i = 0; i < px.Length; i++) px[i].a = 1;
                baseTex.SetPixels(px);
                baseTex.Apply();
                File.WriteAllBytes(outPath, baseTex.EncodeToPNG());
                var s = runner.Net.Active.state;
                var wv = runner.GetComponent<WorldView>();
                Debug.Log($"WareFlow HUD shot: {outPath} at tick {s.tick} ({Format.ClockString(s.time)} day {s.day}){(wv != null ? $", {wv.PuffCount} puffs, wind {wv.WindSway:0.00}" : "")}.");
            }
        }

        static Texture2D Read(RenderTexture rt, int width, int height)
        {
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            return tex;
        }
    }
}
