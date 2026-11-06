using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;

namespace WareFlow.Game
{
    /// <summary>What a save slot holds, for the title screen (the original's SaveSummary).</summary>
    public sealed class SlotSummary
    {
        public int slot;
        public int day;
        public double time;
        public double cash;
        public string siteId;
        public int sites;
        public int level;
        public string savedAt;
        public bool devToolsUsed;
        /// <summary>The file is there but could not be read.</summary>
        public bool unreadable;
    }

    /// <summary>
    /// Runs the C# simulation in play mode: the company's network of sites, advanced every frame by the real time passed
    /// at the chosen speed, the world view drawing the site on screen and the HUD over it. Space pauses and resumes; the
    /// top row's 1, 2, 3 and 4 set 1×, 2×, 4× and 8× by where the keys sit (as in the original game), and the number
    /// pad's 1, 2, 4 and 8 the speed they name.
    ///
    /// The game opens on the title screen (Hud) with a live world idling behind it; from there the player continues a
    /// career, starts a new one or a quick start in a free save slot (three, as the original), loads, exports, imports
    /// or deletes one. The career on screen is saved to its slot every 30 seconds of play, on going back to the title
    /// screen and on quitting; the world behind the title screen is never saved, and neither is a practice run (the
    /// guided shift replayed from the account menu, which leaves the career in its slot to go back to).
    /// </summary>
    public sealed class GameRunner : MonoBehaviour
    {
        [Tooltip("Open in a new career's small unit instead of the classic three-dock building (a new game without the title screen).")]
        public bool unit;
        public int seed = 20481;
        [Tooltip("0 (paused), 1, 2, 4 or 8.")]
        public int speed = 1;
        [Tooltip("Without the title screen: load slot 1 when it holds a career, instead of starting a new game. A new game is never saved over a slot 1 it did not load.")]
        public bool loadSaved = true;
        [Tooltip("Never write a save (screenshots and checks).")]
        public bool noSave;
        [Tooltip("Open on the title screen (off for screenshots and checks, which go straight into a game).")]
        public bool showTitle = true;

        public Network Net { get; private set; }
        public GameCommands Commands { get; private set; }
        /// <summary>The save slot the career on screen belongs to (1..3), or 0 for the world behind the title screen. During a practice run, the slot of the career it came from.</summary>
        public int Slot { get; private set; }
        /// <summary>
        /// A practice run is on screen ("Replay the guided shift"): the guided first shift again, which takes no slot and
        /// saves nothing; Slot stays the career's, for Back to my career and Continue.
        /// </summary>
        public bool Practice { get; private set; }
        /// <summary>The title screen is open (the HUD draws it; the speed keys do nothing meanwhile).</summary>
        public bool InTitle { get; set; }
        /// <summary>The HUD has the keys (a text field, or the orders menu, whose Space runs a row): Space and the speed keys wait.</summary>
        public bool KeysTaken { get; set; }
        /// <summary>Effects drained this frame (toasts, sounds, floating numbers) for the HUD and the audio.</summary>
        public readonly List<SimEffect> frameEffects = new List<SimEffect>();
        /// <summary>Bumped each time a network or another site is put on screen (the original game store's session): a decision note never carries into another game.</summary>
        public int Session { get; private set; }
        /// <summary>The upgrades bought this session with what the forecast expected them to ease (the original uiStore's decisions), for the day report.</summary>
        public readonly Sim.UiModel.DecisionNotes Decisions = new Sim.UiModel.DecisionNotes();
        WorldView view;
        string viewing;
        float sinceSave;
        int speedBeforeFocusLoss = -1;

        public bool CheckForUpdates => GameSettings.UpdateCheck;
        public string LabelsMode => GameSettings.Labels;
        public bool WeatherOn => GameSettings.Weather;

        static string saveDir;

        /// <summary>
        /// Where the save slots and settings live: saves/ in the game's data folder, or the folder given with
        /// -wareflowSaveDir (checks that must not touch the player's own saves).
        /// </summary>
        public static string SaveDir
        {
            get
            {
                if (saveDir != null) return saveDir;
                var args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-wareflowSaveDir");
                saveDir = i >= 0 && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : Path.Combine(Application.persistentDataPath, "saves");
                return saveDir;
            }
        }

        /// <summary>The saves are in a folder given on the command line, not the player's own.</summary>
        public static bool SaveDirOverridden => Array.IndexOf(Environment.GetCommandLineArgs(), "-wareflowSaveDir") >= 0;
        public static string SlotPath(int slot) => Path.Combine(SaveDir, $"slot{slot}.json");

        void Awake()
        {
            // a check of a built player (-wareflowSmoke) starts a new game and never touches the saves
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-wareflowSmoke") >= 0)
            {
                loadSaved = false;
                noSave = true;
                showTitle = false;
            }
            // so does a benchmark or a leak check (-wareflowBench, -wareflowLeakCheck), which sets up the game it wants first
            if (BenchRun.Requested) gameObject.AddComponent<BenchRun>();
            else if (LeakCheck.Requested) gameObject.AddComponent<LeakCheck>();
            Network start = null;
            if (showTitle)
            {
                // the live world idles behind the title screen: a quick start of its own, never saved
                start = NewNetwork(true, true, Environment.TickCount);
                Slot = 0;
                InTitle = true;
            }
            else
            {
                bool slotTaken = false;
                if (File.Exists(SlotPath(1)))
                {
                    if (loadSaved) start = ReadSlot(1, out _);
                    // a slot 1 this game did not load (it cannot be read, or loadSaved is off) is never saved over: the new
                    // game runs unsaved, so the file and its .bak stay as they are (the editor shares the player's saves folder)
                    slotTaken = start == null;
                    if (slotTaken && !noSave)
                        Debug.LogWarning($"WareFlow: {SlotPath(1)} {(loadSaved ? "could not be read" : "holds a career and loadSaved is off")}, so this game is not saved; the file and its .bak are left as they are.");
                }
                if (start == null) start = NewNetwork(false, unit, seed);
                Slot = noSave || slotTaken ? 0 : 1;
            }
            view = GetComponent<WorldView>() ?? gameObject.AddComponent<WorldView>();
            Use(start);
            if (GetComponent<Hud>() == null) gameObject.AddComponent<Hud>();
            if (GetComponent<GameAudio>() == null) gameObject.AddComponent<GameAudio>();
            if (SmokeShot.ShotArg() != null && GetComponent<SmokeShot>() == null) gameObject.AddComponent<SmokeShot>();
            ApplyFrameCap();
            frameCapChanged = key =>
            {
                if (key == "frameCap") ApplyFrameCap();
            };
            GameSettings.Changed += frameCapChanged;
        }

        /// <summary>The frame cap's listener on the settings, taken off again when the runner goes (with domain reload off, the static event outlives the play session).</summary>
        Action<string> frameCapChanged;

        void OnDestroy()
        {
            GameSettings.Changed -= frameCapChanged;
        }

        static void ApplyFrameCap()
        {
            int cap = GameSettings.FrameCap;
            Application.targetFrameRate = cap > 0 ? cap : -1;
            QualitySettings.vSyncCount = cap > 0 ? 0 : 1;
        }

        static Network NewNetwork(bool tutorial, bool unit, int seed) =>
            new Network(new[] { InitialState.CreateInitialState(new NewGameOptions { tutorial = tutorial, seed = seed, unit = unit }) });

        /// <summary>A slot's career as a network, or null (no file, or one that cannot be read).</summary>
        static Network ReadSlot(int slot, out JToken settings)
        {
            settings = null;
            try
            {
                var loaded = SaveSystem.RestoreSave(File.ReadAllText(SlotPath(slot)));
                if (loaded == null) return null;
                var states = new List<GameState> { loaded.state };
                states.AddRange(loaded.others);
                settings = loaded.settings;
                return new Network(states, loaded.selectedSite);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: slot {slot} could not be read ({e.Message}).");
                return null;
            }
        }

        /// <summary>Put a network on screen.</summary>
        void Use(Network n)
        {
            Net = n;
            Net.speed = speed;
            Commands = new GameCommands(() => Net.Active);
            sinceSave = 0;
            // another career's saves have not failed yet
            SaveError = null;
            Show();
        }

        void Show()
        {
            Session++;
            viewing = Net.activeId;
            view.Show(Net.Active);
        }

        /// <summary>The speed Space goes back to (the last one before a pause).</summary>
        int resumeSpeed = 1;

        /// <summary>The speed play goes back to after a pause (a decision settled, a window restored).</summary>
        public int ResumeSpeed => resumeSpeed;

        /// <summary>A career was put on screen in place of the last one: a new one (true for the guided shift) or a loaded one (false). The HUD starts clean.</summary>
        public event Action<bool> CareerSwapped;

        public void SetSpeed(int s)
        {
            speed = s;
            if (s > 0) resumeSpeed = s;
        }

        /// <summary>Pause, or go on at the speed it had before.</summary>
        public void TogglePause() => SetSpeed(speed == 0 ? resumeSpeed : 0);

        public bool SwitchSite(string id)
        {
            if (!Net.SwitchTo(id)) return false;
            Show();
            return true;
        }

        /// <summary>Run the network on by so many ticks at once (screenshots and checks), draining effects as the tests do.</summary>
        public void FastForward(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Net.Tick();
                if (i % 60 == 0) Net.DrainEffects();
            }
        }

        // ------------------------------------------------------------------ save slots

        /// <summary>What each slot holds (null for an empty one).</summary>
        public SlotSummary[] Summaries()
        {
            var all = new SlotSummary[SAVE.slots];
            for (int k = 1; k <= SAVE.slots; k++) all[k - 1] = Summary(k);
            return all;
        }

        readonly Dictionary<int, (DateTime at, SlotSummary sum)> summaryCache = new Dictionary<int, (DateTime, SlotSummary)>();

        SlotSummary Summary(int slot)
        {
            var path = SlotPath(slot);
            if (!File.Exists(path)) return null;
            var at = File.GetLastWriteTimeUtc(path);
            if (summaryCache.TryGetValue(slot, out var hit) && hit.at == at) return hit.sum;
            var sum = new SlotSummary { slot = slot };
            try
            {
                // read as SaveSystem.RestoreSave reads a save's text: savedAt stays the ISO string it was written as (not a
                // date, whose text would be the month first), and the slot is unreadable here exactly when loading fails
                JToken raw;
                using (var reader = new JsonTextReader(new StringReader(File.ReadAllText(path))) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None })
                    raw = JToken.ReadFrom(reader);
                var loaded = SaveSystem.RestoreSave(raw);
                if (loaded == null) sum.unreadable = true;
                else
                {
                    var s = loaded.state;
                    sum.day = s.day;
                    sum.time = s.time;
                    sum.cash = s.economy.cash;
                    sum.siteId = s.siteId;
                    sum.sites = 1 + loaded.others.Count;
                    sum.level = s.progress.level;
                    foreach (var o in loaded.others) sum.level = Math.Max(sum.level, o.progress.level);
                    sum.devToolsUsed = s.progress.devToolsUsed;
                    sum.savedAt = raw["savedAt"] is JValue v && v.Type == JTokenType.String ? (string)v : at.ToString("o");
                }
            }
            catch
            {
                sum.unreadable = true;
            }
            summaryCache[slot] = (at, sum);
            return sum;
        }

        /// <summary>The first slot with nothing in it, or 0 when all are in use.</summary>
        public int FreeSlot()
        {
            for (int k = 1; k <= SAVE.slots; k++) if (!File.Exists(SlotPath(k))) return k;
            return 0;
        }

        /// <summary>Start a new career (guided or a quick start) in a slot, replacing what it held.</summary>
        public void StartNew(bool tutorial, int slot)
        {
            SaveNow();
            Practice = false;
            careerSpeed = null;
            Slot = slot;
            SetSpeed(1);
            Use(NewNetwork(tutorial, true, Environment.TickCount));
            InTitle = false;
            CareerSwapped?.Invoke(tutorial);
            Save();
        }

        /// <summary>Carry on with the career in a slot; false when it cannot be read.</summary>
        public bool LoadSlot(int slot)
        {
            // (a bankrupt career is not carried on: its last playable save is loaded again, as the original's Continue does;
            // and a practice run is not the career, which is read from its slot)
            if (slot == Slot && Slot > 0 && !Net.GameOver && !Practice)
            {
                InTitle = false;
                return true;
            }
            var n = ReadSlot(slot, out var settings);
            if (n == null) return false;
            SaveNow();
            GameSettings.Adopt(settings);
            Practice = false;
            careerSpeed = null;
            Slot = slot;
            SetSpeed(1);
            Use(n);
            InTitle = false;
            CareerSwapped?.Invoke(false);
            return true;
        }

        /// <summary>How the career was running when the player left it for a practice run (its speed and the one Play brings back), for Back to my career.</summary>
        (int speed, int resume)? careerSpeed;

        /// <summary>
        /// The guided shift again (the original's startPractice, from New game after "Replay the guided shift"): a
        /// practice run that takes no slot and saves nothing. The career it leaves is saved first and stays in its slot.
        /// </summary>
        public void StartPractice()
        {
            if (!Practice)
            {
                SaveNow();
                careerSpeed = (speed, resumeSpeed);
            }
            Practice = true;
            // a guided first shift starts at 1x, whatever speed the last game ran at
            SetSpeed(1);
            Use(NewNetwork(true, true, Environment.TickCount));
            InTitle = false;
            CareerSwapped?.Invoke(true);
        }

        /// <summary>
        /// Leave a practice run for the career it came from (the original's backToCareer), paused or running as the player
        /// left it; false, with the title screen open, when that save is gone or cannot be read (the practice run then
        /// idles behind the title screen as an unsaved world).
        /// </summary>
        public bool BackToCareer()
        {
            var left = careerSpeed;
            careerSpeed = null;
            Practice = false;
            JToken settings = null;
            var n = Slot > 0 ? ReadSlot(Slot, out settings) : null;
            if (n == null)
            {
                Slot = 0;
                InTitle = true;
                return false;
            }
            GameSettings.Adopt(settings);
            SetSpeed(1);
            Use(n);
            InTitle = false;
            CareerSwapped?.Invoke(false);
            if (left != null)
            {
                // the speed Play brings back is set on its own, so a game paused for a decision on load still carries on once it is settled
                resumeSpeed = left.Value.resume;
                SetSpeed(left.Value.speed);
            }
            return true;
        }

        /// <summary>Delete a slot's career (kept beside it as a .deleted file, in case).</summary>
        public void DeleteSlot(int slot)
        {
            var path = SlotPath(slot);
            if (!File.Exists(path)) return;
            var gone = path + ".deleted";
            if (File.Exists(gone)) File.Delete(gone);
            File.Move(path, gone);
            summaryCache.Remove(slot);
            if (slot == Slot)
            {
                // the career on screen was that one: the world goes on behind the title screen, unsaved
                Slot = 0;
                Practice = false;
                careerSpeed = null;
            }
        }

        /// <summary>Copy a slot's save to a file of the player's choosing.</summary>
        public bool ExportSlot(int slot, string to)
        {
            try
            {
                if (slot == Slot) SaveNow();
                File.Copy(SlotPath(slot), to, true);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: could not export slot {slot}: {e.Message}");
                return false;
            }
        }

        /// <summary>Take in a save file exported from WareFlow (this game or the original) into a slot; the reason when it is refused.</summary>
        public string ImportFile(string from, int slot)
        {
            string text;
            try
            {
                text = File.ReadAllText(from);
            }
            catch (Exception e)
            {
                return $"The file could not be read: {e.Message}";
            }
            LoadResult loaded;
            try
            {
                loaded = SaveSystem.RestoreSave(text);
            }
            catch
            {
                loaded = null;
            }
            if (loaded == null) return "That file is not a WareFlow save, or it is from a newer version.";
            // written whole or not at all, the career it replaces kept beside it as a .bak
            string path = SlotPath(slot);
            string why = SafeFile.WriteAtomic(path, text, path + ".bak");
            if (why != null)
            {
                Debug.LogWarning($"WareFlow: could not import {from} into slot {slot} ({path}): {why}");
                return $"The save could not be written to slot {slot}: {why}";
            }
            if (slot == Slot)
            {
                Slot = 0;
                Practice = false;
                careerSpeed = null;
            }
            summaryCache.Remove(slot);
            return null;
        }

        /// <summary>Back to the title screen: the career is saved and pauses behind it.</summary>
        public void OpenTitle()
        {
            SaveNow();
            InTitle = true;
        }

        void SaveNow()
        {
            if (Slot > 0 && Net != null && !Net.GameOver) Save();
        }

        /// <summary>The career on screen is written to a slot (not a check that saves nothing, a practice run or the world behind the title screen).</summary>
        public bool CanSave => !noSave && Slot > 0 && !Practice;

        /// <summary>
        /// Why the last save of the career on screen failed (the system's own words), or null while saving works: the HUD
        /// says so until a save works again.
        /// </summary>
        public string SaveError { get; private set; }

        /// <summary>Write the career to its slot (the site on screen first, as the original game's saves are); a practice run saves nothing.</summary>
        public bool Save()
        {
            if (!CanSave) return false;
            string path = SlotPath(Slot);
            string why;
            try
            {
                var active = Net.Active.state;
                var others = Net.States.Filter(s => s != active);
                string text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(active, GameSettings.All, others));
                why = SafeFile.WriteAtomic(path, text, path + ".bak");
            }
            catch (Exception e)
            {
                why = e.Message;
            }
            // a save that failed waits the whole interval before the next try too, not one try a frame
            sinceSave = 0;
            if (why != null)
            {
                Debug.LogWarning($"WareFlow: could not save slot {Slot} ({path}): {why}");
                SaveError = why;
                return false;
            }
            if (SaveError != null) Debug.Log($"WareFlow: slot {Slot} saved again.");
            SaveError = null;
            summaryCache.Remove(Slot);
            return true;
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && !InTitle && !KeysTaken)
            {
                if (kb.spaceKey.wasPressedThisFrame) TogglePause();
                // the top row by position: 1, 2, 3, 4 are 1x, 2x, 4x, 8x; the number pad by digit
                if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) SetSpeed(1);
                if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) SetSpeed(2);
                if (kb.digit3Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) SetSpeed(4);
                if (kb.digit4Key.wasPressedThisFrame || kb.numpad8Key.wasPressedThisFrame) SetSpeed(8);
            }
            // a career waits behind the title screen; the world of the title screen itself goes on
            Net.speed = InTitle && Slot > 0 ? 0 : speed;
            Net.Advance(Time.unscaledDeltaTime);
            frameEffects.Clear();
            frameEffects.AddRange(Net.DrainEffects());
            if (viewing != Net.activeId) Show();
            sinceSave += Time.unscaledDeltaTime;
            if (sinceSave >= SAVE.autosaveSeconds && !Net.GameOver && !InTitle) Save();
        }

        /// <summary>A desktop game stops when you switch away (Settings: Pause in the background), and goes on when you come back.</summary>
        void OnApplicationFocus(bool focused)
        {
            if (!GameSettings.PauseInBackground || InTitle || Application.isEditor) return;
            if (!focused && speed > 0)
            {
                speedBeforeFocusLoss = speed;
                speed = 0;
            }
            else if (focused && speedBeforeFocusLoss > 0)
            {
                speed = speedBeforeFocusLoss;
                speedBeforeFocusLoss = -1;
            }
        }

        void OnApplicationQuit()
        {
            // (what SaveNow does, with a failure said plainly: what was played since the last save that worked is lost)
            if (CanSave && Net != null && !Net.GameOver && !Save())
                Debug.LogError($"WareFlow: the career in slot {Slot} could not be saved on quitting ({SaveError}); {SlotPath(Slot)} keeps the last save that worked.");
        }
    }
}
