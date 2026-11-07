using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// A mesh built for one thing in the world (a wall, the roof, a sign's panel, a pool of lamplight, the conveyor line),
    /// destroyed with the object that shows it. The world is built again on a site switch, a load or a new game, and
    /// when a door changes direction, a conveyor is fitted or an upgrade adds furniture; without this every rebuild left
    /// the meshes of the one before behind. Only for meshes made for that one object: never for the shared meshes the
    /// models cache and reuse (wheels, loads, people, conveyor pieces, the dock gear), which outlive any one world.
    /// </summary>
    public sealed class OwnedMesh : MonoBehaviour
    {
        Mesh mesh;

        /// <summary>How many owned world meshes are alive now (the debug panel shows it: a rebuild should leave it where it was).</summary>
        public static int Live { get; private set; }

        /// <summary>Hand `mesh` to the object `t` stands for, to be destroyed with it; `t` back, for chaining.</summary>
        public static Transform Own(Transform t, Mesh mesh)
        {
            if (t == null || mesh == null) return t;
            t.gameObject.AddComponent<OwnedMesh>().mesh = mesh;
            Live++;
            return t;
        }

        void OnDestroy()
        {
            if (mesh != null)
            {
                if (Application.isPlaying) Destroy(mesh);
                else DestroyImmediate(mesh);
            }
            mesh = null;
            Live--;
        }
    }
}
