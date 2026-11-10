using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// How much of the sky each point of the site sees (the large-scale ambient occlusion open-world games draw from a
    /// height map of their world): an aisle between tall racks, the floor and the pallets under their shelves, the yard
    /// at the foot of the warehouse wall or between parked trailers, the ground under a canopy or a tree all take less of
    /// the sky's light, and reflect less of the bright sky, than open ground. Screen-space ambient occlusion only reaches
    /// some tens of centimetres on screen; this reaches metres, and it holds still as the camera moves.
    ///
    /// Every couple of seconds (and as soon as the static world is built again) the world's opaque parts are drawn from
    /// straight above into a height map (SkyOcclusion.shader's Height pass: the roofs left out, since the cutaway lifts
    /// them and the game shows the hall lit as the yard is; the walls at their full height, however far the cutaway has
    /// dropped them for the view; the stock on the racks, the floor and the trailers in, but nothing moving: vehicles,
    /// people and the pallets on the forks keep to the screen-space occlusion), and the parts reaching over 1.6 m into a
    /// map of their lowest points (its Bottom pass), so a tree's crown or a canopy, with open space under it, hides less
    /// than a wall does. From the two a 3D texture over the site is worked out (its Sky pass: in metre slices up to 11 m,
    /// for each point the share of the sky its horizons hide, by quarter, so a wall counts only the side it faces; a lamp,
    /// a post or a rack's upright too thin to matter is passed over), which VertexLit reads once a pixel
    /// (WfSkyOcclusion). On the Graphics presets with shadows (Ultra, High, Balanced); Low draws none. It costs a texture
    /// read a pixel (under 0.1 ms a frame on the Intel GPU at 1080p), about 9 MB of video memory, and a moment of the
    /// GPU's time every two seconds.
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>The height map's and the sky volume's texels a side, the volume's slices and the metres between them, and the margin round the site (m).</summary>
        const int SKY_HEIGHT_TEXELS = 768, SKY_TEXELS = 384, SKY_SLICES = 12;
        const float SKY_SLICE_M = 1, SKY_MARGIN = 12;
        /// <summary>How often the height map is drawn again for the stock on the racks (s, real time).</summary>
        const float SKY_EVERY = 2;

        static readonly int SKY_BOX = Shader.PropertyToID("_WfSkyBox"), SKY_OBJECT = Shader.PropertyToID("_WfSkyObject");
        static readonly int SKY_BOTTOM = Shader.PropertyToID("_WfSkyBottom"), SKY_HEIGHT = Shader.PropertyToID("_WfSkyHeight"), SKY_SLICE_Y = Shader.PropertyToID("_WfSkySliceY"), SKY_SIZE = Shader.PropertyToID("_WfSkySize");
        static readonly int SKY_TEX = Shader.PropertyToID("_WfSkyOccTex"), SKY_OCC = Shader.PropertyToID("_WfSkyOcc"), SKY_OCC_BOX = Shader.PropertyToID("_WfSkyOccBox"), SKY_OCC_Y = Shader.PropertyToID("_WfSkyOccY");

        /// <summary>The occlusion's strength on the sky's light (1 all of it) and how much it takes from the sky's reflections.</summary>
        static readonly Vector4 SKY_OCC_ON = new Vector4(1, 0, 1, 0);

        static Material skyMat;
        static Shader vertexShader;
        RenderTexture skyHeight, skyBottom, skyVolume;
        CommandBuffer skyCmd;
        float skyNextAt = -1;
        bool skyDirty = true;
        Vector4 skyBox;
        readonly List<MeshRenderer> skyRenderers = new List<MeshRenderer>();
        readonly List<MeshRenderer> skyScratch = new List<MeshRenderer>();
        readonly List<Matrix4x4> skyMatrices = new List<Matrix4x4>();
        /// <summary>Which of the parts reach over <see cref="SKY_TALL"/> (drawn into the bottom map as well).</summary>
        readonly List<bool> skyTall = new List<bool>();
        /// <summary>How high a part must reach (m) for its lowest point to count as the bottom of what stands over a texel.</summary>
        const float SKY_TALL = 1.6f;

        /// <summary>The height map is drawn again on the next frame (the static world was built again).</summary>
        void SkyOcclusionDirty() => skyDirty = true;

        /// <summary>Once a frame (Update): the sky's occlusion drawn again when it is due, or let go when the Graphics setting draws none.</summary>
        void UpdateSkyOcclusion(SiteLayout L)
        {
            if (!GraphicsQuality.SkyOcclusion || !SystemInfo.supports3DRenderTextures)
            {
                Shader.SetGlobalVector(SKY_OCC, Vector4.zero);
                ReleaseSkyOcclusion();
                return;
            }
            // (a jump of the clock, as a save loading or a picture's run on, moves the stock at once: measured again now)
            double clock = sim.state.time;
            if (System.Math.Abs(clock - skyClock) > SKY_JUMP) skyDirty = true;
            // the volume's slices worked out a few a frame after the height map is drawn, so its GPU time is spread out
            if (skySlice < SKY_SLICES && skyVolume != null && skyVolume.IsCreated())
            {
                DrawSkySlices(SKY_SLICES_A_FRAME);
                return;
            }
            if (!skyDirty && Time.unscaledTime < skyNextAt && skyVolume != null && skyVolume.IsCreated()) return;
            if (DrawSkyOcclusion(L))
            {
                skyDirty = false;
                skyNextAt = Time.unscaledTime + SKY_EVERY;
                skyClock = clock;
            }
        }

        /// <summary>The next of the volume's slices to work out from the height map last drawn (SKY_SLICES: all done), and how many a frame.</summary>
        int skySlice = SKY_SLICES;
        const int SKY_SLICES_A_FRAME = 3;

        /// <summary>The simulation's clock when the height map was last drawn, and how far it may move (s, ten minutes on the site's clock) before it is drawn again at once.</summary>
        double skyClock = double.NegativeInfinity;
        const double SKY_JUMP = 60;

        bool DrawSkyOcclusion(SiteLayout L)
        {
            if (staticRoot == null) return false;
            if (skyMat == null)
            {
                var source = Resources.Load<Material>("WareFlowSkyOcclusion");
                if (source == null)
                {
                    Debug.LogWarning("WareFlow: no WareFlowSkyOcclusion material in Resources; the sky's occlusion is off.");
                    Shader.SetGlobalVector(SKY_OCC, Vector4.zero);
                    skyDirty = false;
                    skyNextAt = float.MaxValue;
                    return false;
                }
                skyMat = new Material(source) { name = "WareFlow sky occlusion", hideFlags = HideFlags.DontSave };
            }
            if (vertexShader == null) vertexShader = VertexMaterial().shader;
            // the site's box, square (so a metre is the same both ways), with a margin for the hedges and trees round it
            var site = L.site;
            float cx = (float)(site.x0 + site.x1) / 2, cz = -(float)(site.z0 + site.z1) / 2;
            float half = Mathf.Max((float)(site.x1 - site.x0), (float)(site.z1 - site.z0)) / 2 + SKY_MARGIN;
            skyBox = new Vector4(cx - half, cz - half, 1 / (2 * half), 1 / (2 * half));
            if (skyHeight == null || !skyHeight.IsCreated())
            {
                if (skyHeight != null) skyHeight.Release();
                skyHeight = new RenderTexture(SKY_HEIGHT_TEXELS, SKY_HEIGHT_TEXELS, GraphicsFormat.R16_SFloat, GraphicsFormat.None)
                {
                    name = "WareFlow site heights", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave,
                };
                skyHeight.Create();
            }
            if (skyBottom == null || !skyBottom.IsCreated())
            {
                if (skyBottom != null) skyBottom.Release();
                skyBottom = new RenderTexture(SKY_HEIGHT_TEXELS, SKY_HEIGHT_TEXELS, GraphicsFormat.R16_SFloat, GraphicsFormat.None)
                {
                    name = "WareFlow site bottoms", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave,
                };
                skyBottom.Create();
            }
            bool fresh = skyVolume == null || !skyVolume.IsCreated();
            if (fresh)
            {
                if (skyVolume != null) skyVolume.Release();
                skyVolume = new RenderTexture(SKY_TEXELS, SKY_TEXELS, GraphicsFormat.R8G8B8A8_UNorm, GraphicsFormat.None)
                {
                    name = "WareFlow sky occlusion", dimension = TextureDimension.Tex3D, volumeDepth = SKY_SLICES,
                    wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave,
                };
                skyVolume.Create();
            }
            GatherSkyCasters();
            var cmd = skyCmd ??= new CommandBuffer { name = "WareFlow sky occlusion" };
            cmd.Clear();
            cmd.SetGlobalVector(SKY_BOX, skyBox);
            cmd.SetRenderTarget(skyHeight);
            // below anything on the site, so the Max blend keeps whatever is drawn
            cmd.ClearRenderTarget(false, true, new Color(-4, 0, 0, 0));
            for (int i = 0; i < skyRenderers.Count; i++)
            {
                var r = skyRenderers[i];
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                cmd.SetGlobalMatrix(SKY_OBJECT, skyMatrices[i]);
                for (int sub = 0; sub < mesh.subMeshCount; sub++) cmd.DrawMesh(mesh, Matrix4x4.identity, skyMat, sub, 0);
            }
            // the lowest point of what stands tall over each texel (above anything on the site where nothing tall stands)
            cmd.SetRenderTarget(skyBottom);
            cmd.ClearRenderTarget(false, true, new Color(100, 0, 0, 0));
            for (int i = 0; i < skyRenderers.Count; i++)
            {
                if (!skyTall[i]) continue;
                var mesh = skyRenderers[i].GetComponent<MeshFilter>().sharedMesh;
                cmd.SetGlobalMatrix(SKY_OBJECT, skyMatrices[i]);
                for (int sub = 0; sub < mesh.subMeshCount; sub++) cmd.DrawMesh(mesh, Matrix4x4.identity, skyMat, sub, 1);
            }
            Graphics.ExecuteCommandBuffer(cmd);
            // the volume from the new maps: all of it at once when it is new (it holds nothing yet), else a few slices now
            // and the rest over the next frames
            skySlice = 0;
            DrawSkySlices(fresh ? SKY_SLICES : SKY_SLICES_A_FRAME);
            Shader.SetGlobalTexture(SKY_TEX, skyVolume);
            Shader.SetGlobalVector(SKY_OCC_BOX, skyBox);
            // a slice's middle stands at its own height: w = (y + half a slice) / the volume's height
            Shader.SetGlobalVector(SKY_OCC_Y, new Vector4(0.5f * SKY_SLICE_M, 1 / (SKY_SLICES * SKY_SLICE_M), 0, 0));
            Shader.SetGlobalVector(SKY_OCC, SKY_OCC_ON);
            return true;
        }

        /// <summary>The next `count` slices of the volume, from the height and bottom maps last drawn.</summary>
        void DrawSkySlices(int count)
        {
            var cmd = skyCmd;
            cmd.Clear();
            cmd.SetGlobalVector(SKY_BOX, skyBox);
            cmd.SetGlobalTexture(SKY_HEIGHT, skyHeight);
            cmd.SetGlobalTexture(SKY_BOTTOM, skyBottom);
            cmd.SetGlobalVector(SKY_SIZE, new Vector4(SKY_TEXELS, SKY_TEXELS, 0, 0));
            int end = Mathf.Min(SKY_SLICES, skySlice + count);
            for (; skySlice < end; skySlice++)
            {
                cmd.SetRenderTarget(skyVolume, 0, CubemapFace.Unknown, skySlice);
                cmd.SetGlobalFloat(SKY_SLICE_Y, skySlice * SKY_SLICE_M);
                cmd.DrawProcedural(Matrix4x4.identity, skyMat, 2, MeshTopology.Triangles, 3);
            }
            Graphics.ExecuteCommandBuffer(cmd);
        }

        /// <summary>
        /// The parts drawn into the height map and where each stands: the static world's opaque models (the roofs left
        /// out, the walls at their full height) and the pallets standing still (not on the forks, not in a trailer).
        /// </summary>
        void GatherSkyCasters()
        {
            skyRenderers.Clear();
            skyMatrices.Clear();
            skyTall.Clear();
            // the walls the cutaway has dropped, measured at their full height (put back as they were straight after)
            var scales = new List<(Transform t, Vector3 s)>();
            foreach (var w in walls)
                if (w.solid != null && w.solid.localScale != Vector3.one) scales.Add((w.solid, w.solid.localScale));
            foreach (var o in officeSides)
                if (o.solid != null && o.solid.localScale != Vector3.one) scales.Add((o.solid, o.solid.localScale));
            foreach (var (t, _) in scales) t.localScale = Vector3.one;
            try
            {
                skyScratch.Clear();
                staticRoot.GetComponentsInChildren(false, skyScratch);
                foreach (var r in skyScratch)
                {
                    if (roof != null && r.transform.IsChildOf(roof)) continue;
                    if (officeUpper != null && r.transform.IsChildOf(officeUpper)) continue;
                    AddSkyCaster(r);
                }
                foreach (var v in palletViews.Values)
                {
                    if (v.root == null || v.shade == null || !v.shade.gameObject.activeSelf || v.root.localScale.x != 1) continue;
                    skyScratch.Clear();
                    v.root.GetComponentsInChildren(false, skyScratch);
                    foreach (var r in skyScratch) AddSkyCaster(r);
                }
            }
            finally
            {
                foreach (var (t, s) in scales) t.localScale = s;
            }
        }

        void AddSkyCaster(MeshRenderer r)
        {
            if (!r.enabled) return;
            var m = r.sharedMaterial;
            // the models' own opaque material only (not the see-through fence, the glows, the painted pools and shades)
            if (m == null || m.shader != vertexShader || m.renderQueue >= 2500) return;
            var f = r.GetComponent<MeshFilter>();
            if (f == null || f.sharedMesh == null) return;
            skyRenderers.Add(r);
            skyMatrices.Add(r.localToWorldMatrix);
            skyTall.Add(r.bounds.max.y > SKY_TALL);
        }

        void ReleaseSkyOcclusion()
        {
            if (skyHeight != null)
            {
                skyHeight.Release();
                DestroySky(skyHeight);
                skyHeight = null;
            }
            if (skyBottom != null)
            {
                skyBottom.Release();
                DestroySky(skyBottom);
                skyBottom = null;
            }
            if (skyVolume != null)
            {
                skyVolume.Release();
                DestroySky(skyVolume);
                skyVolume = null;
            }
            skyDirty = true;
            skySlice = SKY_SLICES;
        }

        static void DestroySky(Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}
