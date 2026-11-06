using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Each charger's live screen (the original `ChargerScreen` in `render/layers/warehouse.ts`), over the static one on
    /// the charger's face by the west wall: green while a forklift charges there, with a pale bar rising as its battery
    /// fills (the simulation's own figure), dark slate while the charger stands free. Flat colours, unlit, so they show
    /// after dark as screens do.
    /// </summary>
    public sealed partial class WorldView
    {
        sealed class ChargerScreen
        {
            public string chargerId;
            public MeshRenderer screen;
            public Transform fill;
        }

        /// <summary>The screen's colours: charging, and free; and the battery bar's.</summary>
        const string SCREEN_CHARGING = "#1fbf72", SCREEN_FREE = "#2c3a44", SCREEN_FILL = "#e9fff3";
        /// <summary>The battery bar on a charger's screen: its height and its foot (above the floor).</summary>
        const float FILL_H = 0.26f, FILL_FOOT = 1.02f;

        readonly List<ChargerScreen> chargerScreens = new List<ChargerScreen>();
        static Mesh unitCubeMesh;
        static Material screenFillMat;

        static Mesh UnitCube() => unitCubeMesh != null ? unitCubeMesh : unitCubeMesh = new GeoBuilder().Box(1, 1, 1, 0, 0, 0, "#ffffff").Build("Unit cube");

        /// <summary>The bar's colour, drawn after the screens behind it whichever way the camera looks (neither writes depth).</summary>
        static Material ScreenFillMaterial() => screenFillMat != null ? screenFillMat : screenFillMat = Overlay(SCREEN_FILL, 1, 1);

        /// <summary>A screen and its battery bar for each charger in the layout (with the interior, under the static world).</summary>
        void BuildChargerScreens(SiteLayout L)
        {
            chargerScreens.Clear();
            float x0 = (float)BUILDING.x0, fy = (float)FLOOR_Y;
            foreach (var c in L.chargers)
            {
                var screen = Child(staticRoot, $"Charger screen {c.id}", UnitCube(), Lamp(SCREEN_FREE));
                screen.localPosition = W(x0 + 0.95f, fy + 1.15f, c.z);
                screen.localScale = new Vector3(0.02f, 0.3f, 0.46f);
                var fill = Child(staticRoot, $"Charger battery {c.id}", UnitCube(), ScreenFillMaterial());
                fill.localPosition = W(x0 + 0.966f, fy + FILL_FOOT + FILL_H / 2, c.z + 0.13);
                fill.localScale = new Vector3(0.012f, FILL_H, 0.1f);
                fill.gameObject.SetActive(false);
                chargerScreens.Add(new ChargerScreen { chargerId = c.id, screen = screen.GetComponent<MeshRenderer>(), fill = fill });
            }
        }

        /// <summary>Every frame: lit while their forklift charges, the bar at its battery.</summary>
        void SyncChargerScreens(GameState s)
        {
            float fy = (float)FLOOR_Y;
            foreach (var c in chargerScreens)
            {
                if (c.screen == null) continue;
                string id = s.chargers[c.chargerId]?.forkliftId;
                var f = id != null ? s.forklifts[id] : null;
                bool charging = f != null && f.chargerId == c.chargerId;
                var m = Lamp(charging ? SCREEN_CHARGING : SCREEN_FREE);
                if (c.screen.sharedMaterial != m) c.screen.sharedMaterial = m;
                if (c.fill.gameObject.activeSelf != charging) c.fill.gameObject.SetActive(charging);
                if (!charging) continue;
                float frac = Mathf.Clamp((float)(f.battery / 100), 0.04f, 1);
                var p = c.fill.localPosition;
                c.fill.localPosition = new Vector3(p.x, fy + FILL_FOOT + FILL_H * frac / 2, p.z);
                c.fill.localScale = new Vector3(0.012f, FILL_H * frac, 0.1f);
            }
        }
    }
}
