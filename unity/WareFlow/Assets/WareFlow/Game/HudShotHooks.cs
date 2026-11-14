using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD's own states for the batch pictures (Editor/HudShot): the account menu, Settings over the game, the search
    /// box with a query, the debug panel, the controls help, a player profile, a shortcut moved in Settings → Controls and
    /// an upgrade bought as the Upgrades tab buys it, the HUD hidden as its key hides it, and the debug panel's bookkeeping
    /// row on a broken copy of the site. A profile and a moved shortcut are only written when the run was given its own
    /// save folder (-wareflowSaveDir), so a picture never touches the player's.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>One picture step the HUD itself understands ("account:menu", "search:TRK", "rebind:focus:k", "buy:extraDock"); false when it is not one.</summary>
        public bool ShotStep(string what, string arg)
        {
            switch (what)
            {
                case "depth":
                    // gameplay depth, round 3 (HudDepth3.ShotDepth3): "depth:pay:above", "depth:hire", "depth:ask", ...
                    ShotDepth3(arg);
                    return true;
                case "biz":
                    // the real business, round 4 (HudFinance.ShotBusiness): "biz:on", "biz:last", "biz:this"
                    ShotBusiness(arg);
                    return true;
                case "ops":
                    // realistic operations, round 4 (HudOps4.ShotOps4): "ops:securing", "ops:check", "ops:break", ...
                    ShotOps4(arg);
                    return true;
                case "sim5":
                    // stock control and the racking, round 5 (HudSim5.ShotSim5): "sim5:count", "sim5:red", "sim5:short", ...
                    ShotSim5(arg);
                    return true;
                case "p7":
                    // levels and progression, round 7 (HudCareer.ShotProgression7): "p7:xp:200000", "p7:perk:dock-drill", "p7:arm:sales-team", ...
                    ShotProgression7(arg);
                    return true;
                case "p8":
                    // levels and progression, round 8 (HudProgression8.ShotProgression8): "p8:month:15", "p8:board", "p8:ship:40", ...
                    ShotProgression8(arg);
                    return true;
                case "o7":
                    // the office and the staff, round 7 (HudOffice7.ShotOffice7): "o7:office:3", "o7:clock:8.6", "o7:lead:day", ...
                    ShotOffice7(arg);
                    return true;
                case "o8":
                    // the office and the staff, round 8 (HudOffice8.ShotOffice8): "o8:brief:on", "o8:until:brief", "o8:board:7", "o8:until:courier", ...
                    ShotOffice8(arg);
                    return true;
                case "f5":
                    // new features, round 5 (HudFeaturesShot.ShotFeatures5): "f5:certify:iso9001:AA", "f5:auditing:brcgs", "f5:offer", ...
                    ShotFeatures5(arg);
                    return true;
                case "g7":
                    // gameplay feature enhancements, round 7 (HudGameplay7Shot.ShotGameplay7): "g7:atrisk", "g7:agree", "g7:express", ...
                    ShotGameplay7(arg);
                    return true;
                case "g8":
                    // gameplay feature enhancements, round 8 (HudGameplay8Shot.ShotGameplay8): "g8:offer:through", "g8:take", "g8:fill:0.93", ...
                    ShotGameplay8(arg);
                    return true;
                case "account":
                    if (arg == "off") CloseAccount();
                    else OpenAccount(arg == "editor" ? AccountView.editor : AccountView.menu);
                    return true;
                case "settings":
                    if (arg == "off") CloseSettingsOverGame();
                    else
                    {
                        OpenSettingsOverGame();
                        // settings:GAME (a group's heading as drawn, in capitals) also scrolls Settings to that group;
                        // settings:game and the rest open it as before
                        if (arg.Length > 0 && arg == arg.ToUpperInvariant()) ShotScrollTo(arg);
                    }
                    return true;
                case "search":
                    if (arg == "off")
                    {
                        SearchClear();
                        return true;
                    }
                    FocusSearch();
                    searchField?.SetValueWithoutNotify(arg);
                    searchQ = arg;
                    searchActive = 0;
                    SearchRefresh(true);
                    return true;
                case "debug":
                    // (turning the developer tools on opens the panel by itself)
                    if (!DevToolsOn && arg == "on") GameSettings.Set("devTools", true);
                    if ((arg == "on") != debugOpen) ToggleDebug();
                    return true;
                case "help":
                    if ((arg == "on") != HelpOpen) ToggleHelp();
                    return true;
                case "hidehud":
                    // the HUD hidden as its key hides it, its note held for the picture ("hidehud:on": its three seconds can pass
                    // before the editor takes it), or without the note ("hidehud:quiet": the world alone), or shown again ("hidehud:off")
                    if (arg == "off") ShowHud();
                    else HideHud(arg == "quiet" ? 0 : 60);
                    string hid = hudHide.Hidden ? (hudHide.NoteShown(Time.unscaledTime) ? "hidden, note up" : "hidden") : arg == "off" ? "shown" : "shown (refused while something needs the HUD)";
                    Debug.Log($"WareFlow HUD shot: hidehud:{arg} -> {hid}");
                    return true;
                case "profile":
                    if (!GameRunner.SaveDirOverridden)
                    {
                        Debug.LogWarning("WareFlow HUD shot: a profile is only made with -wareflowSaveDir, to keep the player's own.");
                        return true;
                    }
                    if (arg == "skip") ProfileStore.Skip();
                    else
                    {
                        var p = arg.Split('|');
                        ProfileStore.Save(p[0], p.Length > 1 ? p[1] : null, p.Length > 2 ? p[2] : null);
                    }
                    return true;
                case "rebind":
                    ShotRebind(arg);
                    return true;
                case "real7":
                    // real-world pass 7 (HudReal7Shot.ShotReal7): "real7:season:10.4", "real7:truck:curtain:door", "real7:winter:1"
                    ShotReal7(arg);
                    return true;
                case "real8":
                    // real-world pass 8 (HudReal8Shot.ShotReal8): "real8:cab:bay:6:18:45", "real8:tractor:7:20:60"
                    ShotReal8(arg);
                    return true;
                case "drawcost":
                    ShotDrawCost(int.TryParse(arg, out int n) && n > 0 ? n : 20);
                    return true;
                case "quicksave":
                    // as F5 saves the career and says so ("quicksave:now"); saves only into a run's own folder (-shotSaves)
                    QuickSave();
                    Debug.Log($"WareFlow HUD shot: quicksave -> slot {runner.Slot}{(runner.SaveError != null ? $", failed: {runner.SaveError}" : runner.CanSave ? ", saved" : ", not saved (no slot)")}");
                    return true;
                case "site":
                {
                    // "site:open:riverside" leases and opens a site as the site menu does (with the level and cash it
                    // needs given first); "site:go:<id>" switches to an open site as the menu's row does; "site:go:first"
                    // is the career's first site. The camera log line says where it was put.
                    var p = arg.Split(':');
                    var net = runner.Net;
                    string id = p.Length > 1 ? (p[1] == "first" ? net.States[0].siteId : p[1]) : "";
                    if (p[0] == "open")
                    {
                        var c = runner.Commands;
                        while (net.progress.level < 2 && c.Debug.LevelUp().ok) runner.FastForward(30);
                        if (net.Active.state.economy.cash < 60000) c.Debug.AddCash(60000);
                        OpenSiteFromMenu(id);
                    }
                    else if (p[0] == "go") BarGoToSite(id);
                    var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
                    Debug.Log($"WareFlow HUD shot: site:{arg} -> on {net.activeId}{(siteMessage != null ? $" ({siteMessage.Value.text})" : "")}; camera at ({rig?.target.x:0.0}, {-(rig?.target.z ?? 0):0.0}) distance {rig?.distance:0.0} yaw {rig?.yaw:0.0}");
                    return true;
                }
                case "rowpoint":
                    // as the pointer resting on the Nth row (from 0) of the panel's lists marks its thing in the world
                    // ("rowpoint:2"); "rowpoint:off" lets the pointer decide again
                    shotRowPoint = null;
                    if (int.TryParse(arg, out int nth) && nth >= 0)
                    {
                        int k = 0;
                        foreach (var kv in rowPoints)
                            if (k++ == nth) shotRowPoint = kv.Value;
                    }
                    Debug.Log($"WareFlow HUD shot: rowpoint:{arg} -> {(shotRowPoint != null ? $"{shotRowPoint.kind} {shotRowPoint.id}" : "none")} of {rowPoints.Count} rows");
                    return true;
                case "fleet":
                    // the Overview's list of docks, forklifts, trucks or orders ("fleet:orders"), as its options pick it
                    fleetTab = arg;
                    panelDirty = true;
                    return true;
                case "buy":
                    ShotBuy(arg);
                    return true;
                case "menu":
                    ShotMenu(arg);
                    return true;
                case "menurun":
                    ShotMenuRun(arg);
                    return true;
                case "scroll":
                    ShotScrollPanel(arg);
                    return true;
                case "dayreport":
                    ShotDayReport(arg);
                    return true;
                case "order":
                    ShotPanelOrder(arg);
                    return true;
                case "problem":
                    // the title screen's notice after a run that did not close, and Settings → Advanced's problem report (HudProblemReport)
                    ShotProblem(arg);
                    return true;
                case "books":
                    ShotBooks(arg);
                    return true;
                case "warn":
                {
                    // a warned incident told now, its card up (WarningSystem): "warn:sickCall", "warn:dockWorks", "warn:powerLimit"
                    var r = System.Enum.TryParse<EventKind>(arg, out var kind) ? runner.Commands.Debug.WarnNow(kind) : null;
                    Debug.Log($"WareFlow HUD shot: warn:{arg} -> {(r == null ? "no such kind" : (r.ok ? "ok" : "refused"))}: {r?.message}");
                    return true;
                }
                case "strain":
                {
                    // someone on the floor an Expert at the end of their strain, their notice card up (MoraleSystem): "strain:first" or "strain:ST-004"
                    var r = runner.Commands.Debug.StrainExpert(arg == "first" ? null : arg);
                    Debug.Log($"WareFlow HUD shot: strain:{arg} -> {(r.ok ? "ok" : "refused")}: {r.message}");
                    return true;
                }
                case "sellback":
                    ShotSellBack(arg);
                    return true;
                case "decide":
                {
                    // the open decision card answered as its button answers it ("decide:later", "decide:allow")
                    var s = runner.Net.Active.state;
                    var ev = s.events.Find(e => !e.resolved);
                    var r = ev != null ? runner.Commands.ResolveEvent(ev.id, arg) : null;
                    Debug.Log($"WareFlow HUD shot: decide:{arg} -> {(r == null ? "no card open" : (r.ok ? "ok" : "refused"))}: {r?.message}");
                    return true;
                }
                default:
                    // the new elements' own steps (HudElementsShot): research, the league, challenges
                    return ElementsShotStep(what, arg);
            }
        }

        /// <summary>
        /// The debug panel's bookkeeping row for a picture (after debug:on): "books:broken" checks a copy of the site on screen
        /// with a lane lock held by a forklift that does not exist and a racked pallet put on a truck that is not there (three
        /// problems; the game itself is left as it is) and holds that result on show for a minute; "books:now" checks the
        /// game at once. What came of it to the log.
        /// </summary>
        void ShotBooks(string arg)
        {
            var net = runner.Net;
            if (net == null)
            {
                Debug.LogWarning($"WareFlow HUD shot: books:{arg} needs a game on screen.");
                return;
            }
            double now = Time.unscaledTimeAsDouble;
            if (!ReferenceEquals(net, invariantNet))
            {
                invariantNet = net;
                invariantWatch.Reset();
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (arg == "broken")
            {
                // a copy through the game's JSON, so the broken state is never the one being played
                var copy = Json.Parse<GameState>(Json.Stringify(net.Active.state));
                copy.locks["test:zone"] = "FL-99";
                var racked = copy.pallets.Find(p => p.loc is PalletInSlot);
                if (racked != null) racked.loc = new PalletOnTruck("TRK-0000");
                invariantWatch.Check(new[] { copy }, now);
                // HudShot takes the picture 45 frames and 1.5 s after the step at the soonest: keep the real check off it
                invariantWatch.CheckAt(now + 60);
            }
            else invariantWatch.Check(net.States, now);
            invariantMs = sw.Elapsed.TotalMilliseconds;
            debugRefreshAt = 0;
            string detail = invariantWatch.Detail.Replace("\n", " | ");
            Debug.Log($"WareFlow HUD shot: books:{arg} -> {invariantWatch.Summary}{(detail != "" ? ": " + detail : "")}");
        }

        /// <summary>
        /// The selected truck's panel order pressed as its button presses it ("order:depart", "order:hold"); a two-step one
        /// (Turn away, Dispatch part-loaded, Send away unfinished) only asks on its first press, and the same step again
        /// within four seconds sends it. What came of it to the log.
        /// </summary>
        void ShotPanelOrder(string id)
        {
            var s = runner.Net.Active.state;
            var t = selected != null && selected.kind == EntityKind.truck ? s.trucks[selected.id] : null;
            if (t == null)
            {
                Debug.LogWarning($"WareFlow HUD shot: order:{id} needs a truck selected first (truck:first).");
                return;
            }
            var a = YardOrders.TruckActions(s, t, runner.Commands, ViewTruckShipment).Find(x => x.id == id);
            RunYardOrder(a);
            bool asks = a != null && departConfirm.Armed(a.confirmKey, Time.unscaledTime);
            Debug.Log($"WareFlow HUD shot: order:{id} ({t.id}) -> {(a == null ? "no such order" : asks ? $"asks first: \"{a.confirmLabel}\"" : $"\"{a.label}\" run; ping: \"{hudPingLabel?.text}\"")}");
        }

        /// <summary>
        /// The newest forklift the site bought selected and its Sell back pressed as its button presses it ("sellback:press":
        /// the first press only asks, so the button reads "Confirm: …"; "sellback:confirm" presses it again to sell). What came
        /// of it to the log.
        /// </summary>
        void ShotSellBack(string arg)
        {
            var s = runner.Net.Active.state;
            Forklift f = null;
            foreach (var x in s.forklifts.Values)
                if (f == null || string.CompareOrdinal(x.id, f.id) > 0) f = x;
            if (f == null)
            {
                Debug.LogWarning("WareFlow HUD shot: sellback needs a forklift.");
                return;
            }
            Select(new EntityRef(EntityKind.forklift, f.id));
            var a = FloorOrders.ForkliftActions(s, f, runner.Commands).Find(o => o.id == "sell");
            if (a == null || a.disabled)
            {
                Debug.Log($"WareFlow HUD shot: sellback:{arg} ({f.id}) -> {(a == null ? "no Sell back (nothing bought)" : $"off: {a.hint}")}");
                return;
            }
            // as a click does: the gate's own clock, and a press a second after the first is a decision, not a double-click
            bool run = floorConfirm.Press(a.confirmKey, Time.unscaledTime + (arg == "confirm" ? 1 : 0));
            if (run) Run(a.run);
            panelDirty = true;
            Debug.Log($"WareFlow HUD shot: sellback:{arg} ({f.id}) -> {(run ? $"sold; ping: \"{hudPingLabel?.text}\"" : $"asks first: \"{a.confirmLabel}\"")}");
        }

        /// <summary>
        /// The day report card opened again as the Performance tab's button and the report key open it ("dayreport:last", or
        /// a day still on record: "dayreport:3"), or closed as its × closes it ("dayreport:off"); what came of it to the log.
        /// (Not "report:…": HudShot runs that on to the next midnight before it asks here.)
        /// </summary>
        void ShotDayReport(string arg)
        {
            if (arg == "off")
            {
                CloseReport();
                Debug.Log("WareFlow HUD shot: dayreport:off -> closed");
                return;
            }
            int? day = arg == "" || arg == "last" ? (int?)null : int.TryParse(arg, out var n) ? n : -1;
            bool ok = OpenDayReport(day);
            Debug.Log($"WareFlow HUD shot: dayreport:{arg} -> {(ok ? $"day {reportDay} report open" : $"nothing to open: {WareFlow.Sim.UiModel.DayReports.LastReportLink(runner.Net.States).note}")}");
        }

        /// <summary>
        /// What drawing the right panel costs ("drawcost:N"): each page, and the Overview with each of its lists, drawn N
        /// times in a row after one warm-up, the mean and the slowest draw in milliseconds to the log. The page that was open
        /// is opened again after.
        /// </summary>
        void ShotDrawCost(int n)
        {
            var s = runner.Net.Active.state;
            var keepTab = tab;
            var keepSel = selected;
            string keepFleet = fleetTab;
            selected = null;
            var lines = new System.Collections.Generic.List<string>();
            void Measure(string name)
            {
                DrawPanel(s);
                var sw = new System.Diagnostics.Stopwatch();
                double worst = 0, total = 0;
                for (int i = 0; i < n; i++)
                {
                    sw.Restart();
                    DrawPanel(s);
                    double ms = sw.Elapsed.TotalMilliseconds;
                    total += ms;
                    if (ms > worst) worst = ms;
                }
                lines.Add($"{name} {total / n:0.00} ms (slowest {worst:0.00}, {panelBody.Query<VisualElement>().ToList().Count} elements)");
            }
            foreach (HudTab t in System.Enum.GetValues(typeof(HudTab)))
            {
                tab = t;
                if (t == HudTab.overview)
                    foreach (var f in new[] { "docks", "forklifts", "trucks", "orders" })
                    {
                        fleetTab = f;
                        Measure($"overview/{f}");
                    }
                else Measure(t.ToString());
            }
            Debug.Log($"WareFlow HUD shot: drawcost:{n} -> {string.Join("; ", lines)}");
            tab = keepTab;
            selected = keepSel;
            fleetTab = keepFleet;
            panelDirty = true;
        }

        /// <summary>
        /// The panel scrolled so a section's heading (its text as drawn: "scroll:Finances") is near its top: tried every
        /// tenth of a second for two seconds, as the panel is drawn again (it keeps its scroll when it is).
        /// </summary>
        void ShotScrollPanel(string head)
        {
            panelScroll?.schedule.Execute(() =>
            {
                // (its whole text, or how it starts: a heading with a comma in it cannot be named whole in a list of steps)
                var h = panelBody?.Query<Label>().Where(l => l.text == head).First() ?? panelBody?.Query<Label>().Where(l => l.text != null && head.Length > 0 && l.text.StartsWith(head, System.StringComparison.Ordinal)).First();
                if (h == null) return;
                float y = h.ChangeCoordinatesTo(panelScroll.contentContainer, Vector2.zero).y;
                if (!float.IsNaN(y)) panelScroll.scrollOffset = new Vector2(0, Mathf.Max(0, y - 8));
            }).Every(100).ForDuration(2000);
        }

        /// <summary>
        /// The right-click orders menu for a thing, as a right-click on it opens it ("menu:dock:N1", "menu:truck:first",
        /// "menu:staff:first"), with the selected unit's orders aimed at it first, in the middle of the window; its rows go
        /// to the log. "first" is a truck that can still be given a door (else one at a door), the forklift on a job, the dock
        /// with a truck, the member of staff at work, as the selection steps pick them.
        /// </summary>
        void ShotMenu(string arg)
        {
            var p = arg.Split(new[] { ':' }, 2);
            if (p.Length < 2 || !System.Enum.TryParse<EntityKind>(p[0], out var kind))
            {
                Debug.LogWarning($"WareFlow HUD shot: menu:{arg} is not kind:id (truck, forklift, dock, staff, pallet, slot, ...).");
                return;
            }
            var s = runner.Net.Active.state;
            string id = p[1] == "first" ? ShotFirst(s, kind) : p[1];
            var root = doc.rootVisualElement;
            var at = new Vector2(root.layout.width * 0.45f, root.layout.height * 0.3f);
            var m = id == "" ? null : BuildWorldMenu(new PickResult { entity = new EntityRef(kind, id) }, at);
            if (m == null)
            {
                CloseWorldMenu();
                Debug.Log($"WareFlow HUD shot: menu:{arg} ({kind} {id}) -> no menu");
                return;
            }
            ShowWorldMenu(m, at);
            var rows = new System.Text.StringBuilder();
            for (int i = 0; i < m.items.Count; i++)
            {
                var it = m.items[i];
                if (it.Sep) continue;
                rows.Append($"\n  [{i}] {it.label}{(it.disabled ? " (off)" : "")}{(string.IsNullOrEmpty(it.hint) ? "" : $" - {it.hint}")}");
            }
            Debug.Log($"WareFlow HUD shot: menu:{arg} ({kind} {id}) -> {m.title}{(m.subtitle != null ? $" / {m.subtitle}" : "")}{rows}");
        }

        /// <summary>
        /// The open orders menu's row run as a click on it runs it ("menurun:0", or the start of its label: "menurun:Send to");
        /// what came of it to the log. A two-step row (Turn away, Dispatch part-loaded, Send away unfinished) only asks on its
        /// first run: the same step again confirms it.
        /// </summary>
        void ShotMenuRun(string arg)
        {
            var items = worldMenuItems;
            if (items == null)
            {
                Debug.LogWarning($"WareFlow HUD shot: menurun:{arg} with no orders menu open (a menu: step first).");
                return;
            }
            int i = int.TryParse(arg, out var n) ? n : items.FindIndex(x => !x.Sep && x.label != null && x.label.StartsWith(arg, System.StringComparison.OrdinalIgnoreCase));
            if (i < 0 || i >= items.Count)
            {
                Debug.LogWarning($"WareFlow HUD shot: menurun:{arg} matches no row.");
                return;
            }
            var it = items[i];
            string label = it.label;
            bool off = it.disabled;
            RunWorldMenuItem(i);
            // a two-step order's first press only asks (the menu stays open on its Confirm row): the same step again confirms it
            bool asks = !off && WorldMenuOpen && it.confirmKey != null && menuConfirm.Armed(it.confirmKey, Time.unscaledTime);
            Debug.Log($"WareFlow HUD shot: menurun:{arg} -> \"{label}\"{(off ? " is off, not run" : asks ? $" asks first: \"{it.confirmLabel}\" (menurun:{arg} again confirms it)" : $" run; ping: \"{hudPingLabel?.text}\"")}");
        }

        static string ShotFirst(GameState s, EntityKind kind)
        {
            switch (kind)
            {
                case EntityKind.truck:
                    return s.trucks.Find(t => WorldOrders.CanTakeDock(t))?.id ?? s.trucks.Find(t => Helpers.IsDockedStatus(t))?.id ?? s.trucks.Find(t => t.spawned)?.id ?? "";
                case EntityKind.forklift:
                    return s.forklifts.Find(f => !string.IsNullOrEmpty(f.taskId))?.id ?? s.forklifts.Find(f => true)?.id ?? "";
                case EntityKind.dock:
                    return s.docks.Find(d => !string.IsNullOrEmpty(d.truckId))?.id ?? s.docks.Find(d => true)?.id ?? "";
                case EntityKind.staff:
                    return s.staff.Find(m => m.status == StaffStatus.working)?.id ?? s.staff.Find(m => true)?.id ?? "";
                default:
                    return "";
            }
        }

        /// <summary>
        /// Settings → Controls with a shortcut's row waiting for its new key, as a click on the row's key leaves it, and the
        /// key then pressed handed to what the key handler hands it to (BindPress): "rebind:focus:k", "rebind:focus" (left
        /// waiting), "rebind:focus:Escape" (given up). Settings opens over the game (or on the title screen), scrolled to
        /// the Controls rows. The bindings are kept in the settings file, so only with -wareflowSaveDir.
        /// </summary>
        void ShotRebind(string arg)
        {
            if (!GameRunner.SaveDirOverridden)
            {
                Debug.LogWarning("WareFlow HUD shot: a key is only rebound with -wareflowSaveDir, to keep the player's own settings.");
                return;
            }
            var p = arg.Split(new[] { ':' }, 2);
            if (Keybinds.DefOf(p[0]) == null)
            {
                Debug.LogWarning($"WareFlow HUD shot: no shortcut called {p[0]} (Keybinds.SHORTCUTS: focus, nextIssue, goals, ...).");
                return;
            }
            if (runner.InTitle) settingsOpen = true;
            else if (!settingsOverGame) OpenSettingsOverGame();
            bindNote = null;
            bindListening = p[0];
            titleDirty = true;
            if (p.Length > 1 && p[1] != "")
            {
                // Escape gives up, as BindKeys has it; any other key is the new one (or refused, with the note saying why)
                if (p[1] == "Escape") bindListening = null;
                else BindPress(p[1]);
            }
            Debug.Log($"WareFlow HUD shot: rebind:{arg} -> {p[0]} on {Keybinds.Cap(p[0])}{(bindListening != null ? ", waiting for a key" : "")}{(bindNote != null ? $" ({bindNote})" : "")}");
            ShotScrollTo("CONTROLS");
        }

        /// <summary>
        /// The Settings dialog scrolled so a group's heading (as GroupHead prints it) is at its top: tried every tenth of a
        /// second for two seconds, as the card is drawn again and laid out after the step.
        /// </summary>
        void ShotScrollTo(string head)
        {
            TsScroll?.schedule.Execute(() =>
            {
                var h = titleCard?.Query<Label>().Where(l => l.text == head).First();
                if (h == null) return;
                float y = h.ChangeCoordinatesTo(TsScroll.contentContainer, Vector2.zero).y;
                if (!float.IsNaN(y)) TsScroll.scrollOffset = new Vector2(0, Mathf.Max(0, y - 8));
            }).Every(100).ForDuration(2000);
        }

        /// <summary>
        /// An upgrade bought as the Upgrades tab's Buy buys it ("buy:extraDock"): its message, and the note of what the
        /// forecast expected it to ease that the day report after the next one reads ("Since your upgrade"). The
        /// upgrade:Id step buys through the command alone, without the note.
        /// </summary>
        void ShotBuy(string arg)
        {
            if (!System.Enum.TryParse<UpgradeId>(arg, out var id) || !Upgrades.UPGRADE_BY_ID.TryGetValue(id, out var def))
            {
                Debug.LogWarning($"WareFlow HUD shot: no upgrade called {arg}.");
                return;
            }
            var s = runner.Net.Active.state;
            int level = s.upgrades.Get(id);
            int notes = runner.Decisions.All.Count;
            BuyUpgrade(s, def);
            Debug.Log($"WareFlow HUD shot: buy:{arg} -> level {level} to {s.upgrades.Get(id)}{(runner.Decisions.All.Count > notes ? $", noted on day {s.day} for the day {s.day + 1} report" : ", no note (nothing in the forecast moves)")}");
        }
    }
}
