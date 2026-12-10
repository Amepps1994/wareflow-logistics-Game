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

        /// <summary>The GitHub copy's launch check, as the player's setting says; never in the Steam copy (BuildChannel).</summary>
        public bool CheckForUpdates => BuildChannel.UpdateCheckRuns(BuildChannel.Steam, GameSettings.UpdateCheck);
        public string LabelsMode => GameSettings.Labels;
        public bool WeatherOn => GameSettings.Weather;

        static string saveDir;

        /// <summary>
        /// The game's data folder: Unity's persistentDataPath with its company and product folders pinned to
        /// WareFlow\WareFlow (DataFolder), so it stays %USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow whatever names
        /// Player Settings carry later (today it is persistentDataPath itself); "" while the engine does not know it yet,
        /// very early in the start. Worked out each time it is asked (SaveDir keeps its own first answer).
        /// </summary>
        public static string DataDir => DataFolder.Pinned(Application.persistentDataPath, Application.companyName, Application.productName) ?? "";

        /// <summary>
        /// Where the save slots and settings live: saves/ in the game's data folder (DataDir), or the folder given with
        /// -wareflowSaveDir (checks that must not touch the player's own saves).
        /// </summary>
        public static string SaveDir
        {
            get
            {
                if (saveDir != null) return saveDir;
                var args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-wareflowSaveDir");
                saveDir = i >= 0 && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : Path.Combine(DataDir, DataFolder.SAVES);
                return saveDir;
            }
        }

        /// <summary>The saves are in a folder given on the command line, not the player's own.</summary>
        public static bool SaveDirOverridden
        {
            get
            {
                // by SaveDir's own rule: the switch with a folder after it (a switch left last, with none, is the player's own folder)
                var args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-wareflowSaveDir");
                return i >= 0 && i + 1 < args.Length;
            }
        }

        public static string SlotPath(int slot) => SlotStore.SlotPath(SaveDir, slot);

        SlotStore store;

        /// <summary>The save slots' files in SaveDir (reading, saving, importing, exporting and deleting them), what goes wrong logged as a warning.</summary>
        SlotStore Store => store ??= new SlotStore(SaveDir, m => Debug.LogWarning(m), m => Debug.Log(m));

        void Awake()
        {
            // a check of a built player (-wareflowSmoke) starts a new game and never touches the saves
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-wareflowSmoke") >= 0)
            {
                loadSaved = false;
                noSave = true;
                showTitle = false;
            }
            // so does a benchmark or a leak check (-wareflowBench, -wareflowLeakCheck), which sets up the game it wants first;
            // a save check (-wareflowSaveCheck) sets up its own too, saved only in slot 1 of its own new -wareflowSaveDir
            if (BenchRun.Requested) gameObject.AddComponent<BenchRun>();
            else if (LeakCheck.Requested) gameObject.AddComponent<LeakCheck>();
            else if (SaveCheck.Requested) gameObject.AddComponent<SaveCheck>();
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

        static Network NewNetwork(bool tutorial, bool unit, int seed, Difficulty difficulty = Difficulty.standard, bool business = false) =>
            new Network(new[] { InitialState.CreateInitialState(new NewGameOptions { tutorial = tutorial, seed = seed, unit = unit, difficulty = difficulty, business = business }) });

        /// <summary>A slot's career as a network, or null (no file, or one that cannot be read).</summary>
        Network ReadSlot(int slot, out JToken settings) => Store.Read(slot, out settings);

        /// <summary>
        /// A network read by a check (the bench's -wareflowBenchSave) put on screen with no slot: nothing is saved over
        /// it and no slot is read or written.
        /// </summary>
        internal void UseForCheck(Network n)
        {
            Slot = 0;
            Practice = false;
            careerSpeed = null;
            InTitle = false;
            Use(n);
        }

        /// <summary>Put a network on screen.</summary>
        void Use(Network n)
        {
            Net = n;
            Net.speed = speed;
            Commands = new GameCommands(() => Net.Active);
            sinceSave = 0;
            // another career's saves have not failed yet, nor its simulation
            SaveError = null;
            SimFault = null;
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

        /// <summary>
        /// The player chose a speed (Space, the speed keys, the top bar's buttons): set it, with the HUD's click in the ear
        /// when it changes, as a command done has. The game's own pauses (a decision, reading, a minimised window) stay silent.
        /// </summary>
        public void ChooseSpeed(int s)
        {
            if (s == speed) return;
            SetSpeed(s);
            var audio = GetComponent<GameAudio>();
            if (audio != null) audio.Play(SoundId.click);
        }

        /// <summary>The player's pause key: pause, or go on at the speed it had before, with the click.</summary>
        public void ChoosePause() => ChooseSpeed(speed == 0 ? resumeSpeed : 0);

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
        public SlotSummary[] Summaries() => Store.Summaries();

        /// <summary>The first slot with nothing in it, or 0 when all are in use.</summary>
        public int FreeSlot() => Store.FreeSlot();

        /// <summary>
        /// Start a new career (guided or a quick start) in a slot, replacing what it held: from a new seed each time, or
        /// from `seed` (one the player typed at New game; the leak check starts the same game each time), at the difficulty
        /// chosen (DIFFICULTY), on the real books (Config/Business) or the classic ones.
        /// </summary>
        public void StartNew(bool tutorial, int slot, int? seed = null, Difficulty difficulty = Difficulty.standard, bool business = false)
        {
            SaveNow();
            Practice = false;
            careerSpeed = null;
            Slot = slot;
            SetSpeed(1);
            Use(NewNetwork(tutorial, true, seed ?? Environment.TickCount, difficulty, business));
            InTitle = false;
            CareerSwapped?.Invoke(tutorial);
            Save();
        }

        /// <summary>The save a challenge is played in (Config/Challenges): beside the career slots, never listed with them.</summary>
        public const int CHALLENGE_SLOT = SAVE.slots + 1;

        /// <summary>The career on screen is a challenge, in its own save.</summary>
        public bool InChallenge => Slot == CHALLENGE_SLOT && !Practice;

        /// <summary>
        /// Start a challenge in its own save (CHALLENGE_SLOT), replacing the one there; the career on screen is saved
        /// first and stays in its slot. Continue it later with LoadSlot(CHALLENGE_SLOT).
        /// </summary>
        public void StartChallenge(ChallengeDef d, int? seed = null)
        {
            SaveNow();
            Practice = false;
            careerSpeed = null;
            Slot = CHALLENGE_SLOT;
            SetSpeed(1);
            Use(new Network(new[] { Sim.Systems.ChallengeSystem.Create(d, seed ?? Environment.TickCount) }));
            InTitle = false;
            CareerSwapped?.Invoke(false);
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
            PutOnScreen(slot, n, settings);
            return true;
        }

        /// <summary>
        /// Read the career on screen back from its slot and put what was read on screen in its place, as Continue does once
        /// the game is started again (the save check, -wareflowSaveCheck: SaveCheck). Nothing is saved first, so what is read
        /// is the last save. False, with the career left on screen, when it is not saved to a slot (the world behind the
        /// title screen, a practice run, a check that saves nothing) or the slot cannot be read.
        /// </summary>
        public bool ReloadSlot()
        {
            if (!CanSave) return false;
            var n = ReadSlot(Slot, out var settings);
            if (n == null) return false;
            PutOnScreen(Slot, n, settings);
            return true;
        }

        /// <summary>A career read from a slot put on screen (LoadSlot, ReloadSlot): its settings adopted, at 1×, the HUD started clean.</summary>
        void PutOnScreen(int slot, Network n, JToken settings)
        {
            GameSettings.Adopt(settings);
            Practice = false;
            careerSpeed = null;
            Slot = slot;
            SetSpeed(1);
            Use(n);
            InTitle = false;
            CareerSwapped?.Invoke(false);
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
            if (!Store.Delete(slot)) return;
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
            if (slot == Slot) SaveNow();
            return Store.Export(slot, to);
        }

        /// <summary>Take in a save file exported from WareFlow (this game or the original) into a slot; the reason when it is refused.</summary>
        public string ImportFile(string from, int slot)
        {
            string why = Store.Import(from, slot);
            if (why != null) return why;
            if (slot == Slot)
            {
                Slot = 0;
                Practice = false;
                careerSpeed = null;
            }
            return null;
        }

        /// <summary>
        /// Put the backup of a slot that cannot be read in its place (SlotStore.RestoreBackup: the file that could not be
        /// read is kept beside it as `keptAs`); the reason when it could not be.
        /// </summary>
        public string RestoreBackup(int slot, out string keptAs)
        {
            string why = Store.RestoreBackup(slot, out keptAs);
            if (why == null && slot == Slot)
            {
                // as after an import: the career on screen is not saved over what was put in its place
                Slot = 0;
                Practice = false;
                careerSpeed = null;
            }
            return why;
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
        /// The error the simulation stopped on (its type and words), or null while it runs. Audit 2.10: an exception inside a
        /// tick used to repeat every frame with the clock stopped, and the half-finished state was then written over the slot
        /// on Esc to the title screen, Load, quit and a problem report with the save (two such saves replaced the .bak too).
        /// Now the career pauses, nothing is saved over the slot's last good save, and the HUD says so until another career
        /// is put on screen (Use).
        /// </summary>
        public string SimFault { get; private set; }

        /// <summary>-wareflowFaultTest: the simulation throws on its first tick, to see the guard in a player.</summary>
        bool? faultTest;

        /// <summary>The simulation's next step, with an exception in it caught once: the career paused and kept from the slot.</summary>
        void AdvanceGuarded(double dt)
        {
            if (SimFault != null) return;
            try
            {
                faultTest ??= BenchRun.Has("-wareflowFaultTest");
                if (faultTest == true && Net.speed > 0 && !InTitle)
                {
                    faultTest = false;
                    throw new InvalidOperationException("a fault asked for by -wareflowFaultTest");
                }
                Net.Advance(dt);
            }
            catch (Exception e)
            {
                SimFault = $"{e.GetType().Name}: {e.Message}";
                speed = 0;
                Net.speed = 0;
                Debug.LogException(e);
                Debug.LogError($"WareFlow: the simulation stopped on an error ({SimFault}); the career is paused and not saved from here{(Slot > 0 && !Practice ? $", so slot {Slot} keeps its last save" : "")}.");
            }
        }

        /// <summary>
        /// Why the last save of the career on screen failed (the system's own words), or null while saving works: the HUD
        /// says so until a save works again.
        /// </summary>
        public string SaveError { get; private set; }

        /// <summary>Write the career to its slot (the site on screen first, as the original game's saves are); a practice run saves nothing.</summary>
        public bool Save()
        {
            if (!CanSave) return false;
            // a state left half-way through a tick is never written over the career's last good save
            if (SimFault != null) return false;
            string path = SlotPath(Slot);
            string why;
            try
            {
                var active = Net.Active.state;
                var others = Net.States.Filter(s => s != active);
                why = Store.Save(Slot, active, others, GameSettings.All);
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
            return true;
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && !InTitle && !KeysTaken)
            {
                if (kb.spaceKey.wasPressedThisFrame) ChoosePause();
                // the top row by position: 1, 2, 3, 4 are 1x, 2x, 4x, 8x; the number pad by digit
                if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) ChooseSpeed(1);
                if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) ChooseSpeed(2);
                if (kb.digit3Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) ChooseSpeed(4);
                if (kb.digit4Key.wasPressedThisFrame || kb.numpad8Key.wasPressedThisFrame) ChooseSpeed(8);
            }
            // a career waits behind the title screen; the world of the title screen itself goes on
            Net.speed = InTitle && Slot > 0 ? 0 : speed;
            // Settings → Rescue loan, for whichever career is on screen
            Net.rescueLoan = GameSettings.RescueLoan;
            if (SimFault != null) Net.speed = 0;
            long t = BenchSections.Start();
            AdvanceGuarded(Time.unscaledDeltaTime);
            BenchSections.Lap(BenchSections.SIM, ref t);
            frameEffects.Clear();
            frameEffects.AddRange(Net.DrainEffects());
            if (viewing != Net.activeId) Show();
            sinceSave += Time.unscaledDeltaTime;
            if (sinceSave >= SAVE.autosaveSeconds && !Net.GameOver && !InTitle) Save();
            GameSettings.WriteIfDue();
            BenchSections.Lap(BenchSections.SAVE, ref t);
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
            // a setting changed in the last half second is on the disk before the game goes
            GameSettings.WriteNow();
            // (what SaveNow does, with a failure said plainly: what was played since the last save that worked is lost)
            if (CanSave && SimFault != null)
                Debug.LogWarning($"WareFlow: the career in slot {Slot} was not saved on quitting: the simulation had stopped on an error ({SimFault}); {SlotPath(Slot)} keeps the last save before it.");
            else if (CanSave && Net != null && !Net.GameOver && !Save())
                Debug.LogError($"WareFlow: the career in slot {Slot} could not be saved on quitting ({SaveError}); {SlotPath(Slot)} keeps the last save that worked.");
        }
    }
}
