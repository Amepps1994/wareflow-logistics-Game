using UnityEngine;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// Real-world pass 8's sound (November 2026), made here (WorldSynth8): a lorry's engine switched off as its driver
    /// stops on a door, and started again when they climb back in to leave (WorldView.engineCalls, from the drivers in
    /// their cabs: WorldCabs), heard where the cab is at the World sounds level.
    /// </summary>
    public sealed partial class GameAudio
    {
        const float ENGINE_GAIN = 0.55f;

        AudioClip engineStartClip, engineStopClip;
        bool real8Started;
        int real8Starts, real8Stops;

        void StartReal8()
        {
            engineStartClip = MakeClip("diesel starting (generated)", WorldSynth8.EngineStart(rate));
            engineStopClip = MakeClip("diesel switched off (generated)", WorldSynth8.EngineStop(rate));
            real8Started = true;
        }

        void UpdateReal8(GameState s)
        {
            if (!real8Started || world == null) return;
            bool paused = runner.Net.speed == 0 || s.gameOver;
            float inside = (float)(Listener.indoor ?? 0);
            if (!paused)
                foreach (var (at, start) in world.engineCalls)
                {
                    // (PlayReal7: placed on the plan, quieter further off, at the World sounds level)
                    PlayReal7(start ? engineStartClip : engineStopClip, at.x, -at.z, ENGINE_GAIN * (1 - 0.6f * inside), 50);
                    if (start) real8Starts++;
                    else real8Stops++;
                }
            world.engineCalls.Clear();
        }

        /// <summary>Pass 8's sounds, for DebugState.</summary>
        string Real8Debug() => !real8Started ? "" : $"real8: engine starts {real8Starts} stops {real8Stops}\n";
    }
}
