using WareFlow.Sim;
using WareFlow.Sim.Commands;

namespace WareFlow.Game
{
    public sealed partial class Hud
    {
        /// <summary>
        /// A command's result, with the warning tone if it was refused: the original's panels sound it for a refused offer,
        /// contract change, training, upgrade or warehouse growth (the general command runner shows a refusal without it).
        /// A second warning within the sound's cooldown is not heard twice.
        /// </summary>
        CommandResult Warned(CommandResult r)
        {
            if (r != null && !r.ok) Sound(SoundId.warning);
            return r;
        }
    }
}
