using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// Graphics round 8's frame (from WorldView.Update): the trees' leaf cards built again when their switch changes (the
    /// bench's and the pictures' before and after: WorldLeaves), and the rain, snow and falling leaves (WorldPrecip).
    /// </summary>
    public sealed partial class WorldView
    {
        void UpdateGraphics8(Camera cam, DaylightState light, bool paused, float camDistance)
        {
            // (the leaf cards' switch changed since the world was built: build it again)
            if (sim != null && builtFor != null && NoLeafCards != leavesBuiltOff) builtFor = "";
            var rig = cam != null ? cam.GetComponent<CameraRig>() : null;
            UpdatePrecip(cam, rig != null ? rig.target : Vector3.zero, camDistance, paused);
            // the wheels' and the people's tracks in lying snow and on a drying yard (WorldTracks)
            UpdateTracks(paused);
            // the headlights' light in the air in rain, fog and snow after dark (WorldAirBeams)
            UpdateAirBeams();
        }
    }
}
