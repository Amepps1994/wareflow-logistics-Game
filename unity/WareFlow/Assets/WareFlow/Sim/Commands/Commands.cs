using System;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Commands
{
    /// <summary>What a command reports back: shown next to the cursor or in a toast.</summary>
    public sealed class CommandResult
    {
        public bool ok;
        public string message;

        public static CommandResult Ok(string message) => new CommandResult { ok = true, message = message };
        public static CommandResult Fail(string message) => new CommandResult { ok = false, message = message };
    }

    /// <summary>
    /// Player (and debug) commands (the original `simulation/commands`). Every action the UI can take goes through here,
    /// validates against the current state and returns a human-readable result. Commands mutate the simulation state
    /// directly. Each group lives in its own file of this partial class.
    /// </summary>
    public sealed partial class GameCommands
    {
        readonly Func<GameState> state;
        readonly Func<SimContext> context;

        /// <summary>Commands on whatever simulation `sim` returns at each call (the network may switch sites).</summary>
        public GameCommands(Func<Simulation> sim)
        {
            state = () => sim().state;
            context = () => SimContext.Make(sim().state, sim().effects, TICK);
        }

        public GameCommands(Simulation sim) : this(() => sim) { }

        /// <summary>The current state (a fresh read each call).</summary>
        GameState S() => state();

        /// <summary>A simulation context for systems helpers (effects go to the simulation's queue).</summary>
        SimContext Ctx() => context();

        static CommandResult Ok(string message) => CommandResult.Ok(message);
        static CommandResult Fail(string message) => CommandResult.Fail(message);

        /// <summary>Exposed for the debug panel: is the forklift free for automatic work?</summary>
        public bool ForkliftAvailable(string id)
        {
            var f = S().forklifts[id];
            return f != null && TaskSystem.ForkliftAvailable(S(), f);
        }

        public void StartTaskFor(string forkliftId, string taskId)
        {
            var s = S();
            var f = s.forklifts[forkliftId];
            var task = s.tasks[taskId];
            if (f != null && task != null) TaskSystem.StartTask(Ctx(), f, task);
        }
    }
}
