using UnityEngine;
using UnityEngine.InputSystem;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// Runs the C# simulation in play mode: a new game (the classic opening or a new career's unit), advanced every frame
    /// by the real time passed at the chosen speed, the world view drawing it. Number keys 0, 1, 2, 4 and 8 set the speed
    /// (0 pauses), as in the original game.
    /// </summary>
    public sealed class GameRunner : MonoBehaviour
    {
        [Tooltip("Open in a new career's small unit instead of the classic three-dock building.")]
        public bool unit;
        public int seed = 20481;
        [Tooltip("0 (paused), 1, 2, 4 or 8.")]
        public int speed = 1;

        public Simulation Sim { get; private set; }
        WorldView view;

        void Awake()
        {
            Sim = new Simulation(InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed, unit = unit }));
            Sim.speed = speed;
            view = GetComponent<WorldView>() ?? gameObject.AddComponent<WorldView>();
            view.Show(Sim);
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.digit0Key.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame && Sim.speed != 0) speed = 0;
                else if (kb.spaceKey.wasPressedThisFrame) speed = 1;
                if (kb.digit1Key.wasPressedThisFrame) speed = 1;
                if (kb.digit2Key.wasPressedThisFrame) speed = 2;
                if (kb.digit4Key.wasPressedThisFrame) speed = 4;
                if (kb.digit8Key.wasPressedThisFrame) speed = 8;
            }
            Sim.speed = speed;
            Sim.Advance(Time.unscaledDeltaTime);
            Sim.DrainEffects();
        }
    }
}
