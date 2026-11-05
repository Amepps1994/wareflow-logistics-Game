using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Save;

namespace WareFlow.Game
{
    /// <summary>
    /// Runs the C# simulation in play mode: the company's network of sites (a saved career from slot 1, or a new game in
    /// the classic building or a new career's unit), advanced every frame by the real time passed at the chosen speed,
    /// the world view drawing the site on screen and the HUD over it. Number keys 0, 1, 2, 4 and 8 set the speed (0
    /// pauses), as in the original game; the career is saved to slot 1 every 30 seconds of play and on quitting.
    /// </summary>
    public sealed class GameRunner : MonoBehaviour
    {
        [Tooltip("Open in a new career's small unit instead of the classic three-dock building (for a new game).")]
        public bool unit;
        public int seed = 20481;
        [Tooltip("0 (paused), 1, 2, 4 or 8.")]
        public int speed = 1;
        [Tooltip("Load slot 1 when it holds a career, instead of starting a new game.")]
        public bool loadSaved = true;
        [Tooltip("Never write slot 1 (screenshots and checks).")]
        public bool noSave;

        public Network Net { get; private set; }
        public GameCommands Commands { get; private set; }
        /// <summary>Effects drained this frame (toasts, sounds, floating numbers) for the HUD and the audio.</summary>
        public readonly List<SimEffect> frameEffects = new List<SimEffect>();
        WorldView view;
        string viewing;
        float sinceSave;
        JToken settings = new JObject();

        /// <summary>The player's "Check for updates" setting (<c>updateCheck</c> in the save's settings), on unless turned off.</summary>
        public bool CheckForUpdates => settings is JObject o && o.TryGetValue("updateCheck", out var v) && v.Type == JTokenType.Boolean ? (bool)v : true;

        /// <summary>The player's Labels setting: smart (the default), all or off.</summary>
        public string LabelsMode => settings is JObject o && o.TryGetValue("labels", out var v) && v.Type == JTokenType.String ? (string)v : "smart";

        /// <summary>The player's Weather setting: rain, snow and fog shown in the world (on unless turned off).</summary>
        public bool WeatherOn => settings is JObject o && o.TryGetValue("weather", out var v) && v.Type == JTokenType.Boolean ? (bool)v : true;

        public static string SaveDir => Path.Combine(Application.persistentDataPath, "saves");
        public static string SlotPath(int slot) => Path.Combine(SaveDir, $"slot{slot}.json");

        void Awake()
        {
            // a check of a built player (-wareflowSmoke) starts a new game and never touches the saves
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-wareflowSmoke") >= 0)
            {
                loadSaved = false;
                noSave = true;
            }
            LoadResult loaded = null;
            if (loadSaved && File.Exists(SlotPath(1)))
            {
                loaded = SaveSystem.RestoreSave(File.ReadAllText(SlotPath(1)));
                if (loaded == null) Debug.LogWarning("WareFlow: slot 1 could not be read; starting a new game (the file is left as it is).");
            }
            if (loaded != null)
            {
                var states = new List<GameState> { loaded.state };
                states.AddRange(loaded.others);
                Net = new Network(states, loaded.selectedSite);
                settings = loaded.settings ?? new JObject();
            }
            else Net = new Network(new[] { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed, unit = unit }) });
            Net.speed = speed;
            Commands = new GameCommands(() => Net.Active);
            view = GetComponent<WorldView>() ?? gameObject.AddComponent<WorldView>();
            if (GetComponent<Hud>() == null) gameObject.AddComponent<Hud>();
            if (GetComponent<GameAudio>() == null) gameObject.AddComponent<GameAudio>();
            if (SmokeShot.ShotArg() != null && GetComponent<SmokeShot>() == null) gameObject.AddComponent<SmokeShot>();
            Show();
        }

        void Show()
        {
            viewing = Net.activeId;
            view.Show(Net.Active);
        }

        public void SetSpeed(int s) => speed = s;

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

        /// <summary>Write the career to slot 1 (the site on screen first, as the original game's saves are).</summary>
        public bool Save()
        {
            if (noSave) return false;
            try
            {
                Directory.CreateDirectory(SaveDir);
                var active = Net.Active.state;
                var others = Net.States.Filter(s => s != active);
                string text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(active, settings, others));
                string tmp = SlotPath(1) + ".tmp";
                File.WriteAllText(tmp, text);
                if (File.Exists(SlotPath(1))) File.Replace(tmp, SlotPath(1), SlotPath(1) + ".bak");
                else File.Move(tmp, SlotPath(1));
                sinceSave = 0;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: could not save: {e.Message}");
                return false;
            }
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.spaceKey.wasPressedThisFrame) speed = speed == 0 ? 1 : 0;
                if (kb.digit0Key.wasPressedThisFrame) speed = 0;
                if (kb.digit1Key.wasPressedThisFrame) speed = 1;
                if (kb.digit2Key.wasPressedThisFrame) speed = 2;
                if (kb.digit4Key.wasPressedThisFrame) speed = 4;
                if (kb.digit8Key.wasPressedThisFrame) speed = 8;
            }
            Net.speed = speed;
            Net.Advance(Time.unscaledDeltaTime);
            frameEffects.Clear();
            frameEffects.AddRange(Net.DrainEffects());
            if (viewing != Net.activeId) Show();
            sinceSave += Time.unscaledDeltaTime;
            if (sinceSave >= Sim.Config.SAVE.autosaveSeconds && !Net.GameOver) Save();
        }

        void OnApplicationQuit()
        {
            if (Net != null && !Net.GameOver) Save();
        }
    }
}
