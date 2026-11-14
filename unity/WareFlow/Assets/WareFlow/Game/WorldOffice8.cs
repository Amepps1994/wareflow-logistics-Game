using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Layout.Walkways;

namespace WareFlow.Game
{
    /// <summary>
    /// Round 8, the office and the staff, in the world: the briefing board on the break area's east wall while
    /// start-of-shift briefings are on (Config.Briefings), the crew at a briefing turned to its lead at the board and the
    /// lead with a tablet turned to them (WorldPeople asks BriefingFacing and BriefingPose), and the office's visitors
    /// (Sim.Systems.OfficeVisitors): the courier at reception, a candidate waiting and at their interview, the auditor.
    /// Visitors are drawn as the townsfolk are, in their own clothes, and shade the ground as people do (WorldSiteField).
    /// </summary>
    public sealed partial class WorldView
    {
        Transform briefBoard;
        SiteLayout briefBoardLayout;
        bool briefBoardOn;

        readonly Dictionary<string, PersonView> visitorViews = new Dictionary<string, PersonView>();
        readonly HashSet<string> visitorsSeen = new HashSet<string>();

        /// <summary>What a visitor wears: a top and trousers by kind (a courier's purple polo, a candidate's navy jacket, the auditor's grey suit).</summary>
        static readonly Dictionary<VisitorKind, (string top, string legs)> VISITOR_CLOTHES = new Dictionary<VisitorKind, (string, string)>
        {
            [VisitorKind.courier] = ("#5b2a86", "#2b2f3a"),
            [VisitorKind.candidate] = ("#1f2a44", "#5b6475"),
            [VisitorKind.auditor] = ("#3a414f", "#1d222c"),
        };

        /// <summary>The round 8 office and staff things, every frame (from Sync).</summary>
        void SyncOffice8(GameState s, SiteLayout L, float alpha)
        {
            SyncBriefBoard(s, L);
            SyncVisitors(s, alpha);
        }

        // ------------------------------------------------------------------------------------------- the briefing board

        /// <summary>The lead's place at the board (BREAK_SLOTS[LEAD_SLOT]) in this layout.</summary>
        static Vec2 BoardSpot(SiteLayout L) => BreakSlotAt(L, Sim.Config.Briefings.LEAD_SLOT);

        void SyncBriefBoard(GameState s, SiteLayout L)
        {
            bool on = BriefingSystem.On(s);
            if (on == briefBoardOn && ReferenceEquals(L, briefBoardLayout) && (briefBoard != null) == on) return;
            briefBoardOn = on;
            briefBoardLayout = L;
            if (briefBoard != null) Destroy(briefBoard.gameObject);
            briefBoard = null;
            if (!on) return;
            briefBoard = new GameObject("Briefing board").transform;
            briefBoard.SetParent(transform, false);
            var g = new GeoBuilder();
            float fy = (float)FLOOR_Y;
            // on the inside face of the east wall, behind the lead's place: a whiteboard on two legs' worth of brackets
            float wx = (float)(L.building.x1 - BUILDING.wall) - 0.03f;
            float bz = (float)BoardSpot(L).z;
            g.Box(0.04f, 1.0f, 1.5f, wx, fy + 1.45f, bz, "#9aa5b7");
            g.Box(0.02f, 0.92f, 1.42f, wx - 0.025f, fy + 1.45f, bz, "#f7f9fc", Op(gloss: 0.4f));
            // the shift's plan in marker: a header bar, the doors' lines, a safety cross in green and red, a few magnets
            g.Box(0.01f, 0.1f, 1.3f, wx - 0.04f, fy + 1.82f, bz, "#2554e8");
            for (int k = 0; k < 4; k++) g.Box(0.01f, 0.025f, 0.62f - 0.08f * (k % 2), wx - 0.04f, fy + 1.62f - k * 0.13f, bz + 0.3f, "#22325a");
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    g.Box(0.01f, 0.085f, 0.085f, wx - 0.04f, fy + 1.32f + 0.3f - i * 0.1f, bz - 0.5f + j * 0.1f, i == 2 && j == 1 ? "#d1342f" : "#2f9e44");
            foreach (var (dz, dy, c) in new[] { (0.62f, 1.7f, "#ffd33d"), (-0.2f, 1.2f, "#d1342f"), (0.45f, 1.1f, "#2554e8") }) g.Box(0.015f, 0.05f, 0.05f, wx - 0.045f, fy + dy, bz + dz, c);
            // the marker tray along its foot
            g.Box(0.08f, 0.03f, 1.3f, wx - 0.05f, fy + 0.95f, bz, "#c7ced9");
            OwnedChild(briefBoard, "board", g.Build("briefing board"), VertexMaterial());
            // its title, read from the break area
            WorldText(briefBoard, "SHIFT BRIEFING", 0.06f, "#ffffff", W(wx - 0.05f, fy + 1.82f, bz), Quaternion.Euler(0, 90, 0));
        }

        /// <summary>
        /// At a start-of-shift briefing (round 8): the lead faces the crew from the board (west), and the crew standing
        /// in the break area turn to the lead; anyone else keeps `h`.
        /// </summary>
        static float BriefingFacing(GameState s, SiteLayout L, StaffMember m, float x, float z, float h)
        {
            if (!BriefingSystem.InBriefing(s, m) || m.speed > 0.05) return h;
            if (BriefingSystem.Running(s, m)) return Mathf.PI;
            var at = BoardSpot(L);
            float dx = (float)at.x - x, dz = (float)at.z - z;
            return dx * dx + dz * dz < 0.04f ? h : Mathf.Atan2(dz, dx);
        }

        /// <summary>The lead running a briefing holds a tablet (the shift's plan); null for anyone else.</summary>
        static (WorkPose pose, Vector2? face)? BriefingPose(GameState s, StaffMember m) =>
            BriefingSystem.Running(s, m) && m.speed <= 0.05 ? (WorkPose.check, (Vector2?)null) : null;

        // ------------------------------------------------------------------------------------------- the visitors

        void SyncVisitors(GameState s, float alpha)
        {
            visitorsSeen.Clear();
            if (s.upgrades.Get(UpgradeId.siteOffice) > 0)
            {
                bool calm = GameSettings.Calm;
                double now = s.time + alpha * Sim.Config.Balance.TICK;
                float dtReal = Mathf.Min(0.1f, Time.unscaledDeltaTime);
                foreach (var o in OfficeVisitors.At(s, now))
                {
                    visitorsSeen.Add(o.id);
                    if (!visitorViews.TryGetValue(o.id, out var v) || v.root == null)
                    {
                        v = VisitorPerson(s, o);
                        visitorViews[o.id] = v;
                    }
                    float floor = o.inside ? (float)OfficeDesks.OFFICE_BLOCK.floorY : 0.04f;
                    float y = o.seated ? floor + 0.47f - HIP * v.scale : floor;
                    v.walkW = o.seated ? 0 : Mathf.MoveTowards(v.walkW, o.walking ? 1 : 0, dtReal * (o.walking ? 4.5f : 3.5f));
                    if (calm) v.walkW = o.walking ? 1 : 0;
                    bool walking = !o.seated && v.walkW > 0.01f;
                    float stride = v.walkW * v.walkW * (3 - 2 * v.walkW);
                    float phase = (float)o.stride * 4.2f;
                    float sw = Mathf.Sin(phase) * stride;
                    float bob = walking ? (0.012f - 0.03f * sw * sw) * v.scale * stride : 0;
                    v.root.localPosition = new Vector3((float)o.x, y + bob, -(float)o.z);
                    v.root.localRotation = Quaternion.Euler(0, (float)o.heading * Mathf.Rad2Deg, 0);
                    // the courier holds their handheld at the counter
                    WorkPose? pose = !o.walking && !o.seated && o.kind == VisitorKind.courier ? WorkPose.ready : (WorkPose?)null;
                    Pose(v, walking, o.seated, false, o.seated && o.atTable, o.seated && !o.atTable, pose, phase, 0, stride);
                    if (v.seed == 0) v.seed = LifeSeed(s.seed, o.id);
                    if (!calm)
                    {
                        if (o.seated) SeatedLife(v, now, o.atTable ? LifeMode.desk : LifeMode.bench);
                        else if (!o.walking) StandLife(v, now, pose != null ? LifeMode.post : LifeMode.waiting, 1 - stride);
                    }
                }
            }
            List<string> gone = null;
            foreach (var kv in visitorViews) if (!visitorsSeen.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null)
                foreach (var id in gone)
                {
                    if (visitorViews[id].root != null) Destroy(visitorViews[id].root.gameObject);
                    visitorViews.Remove(id);
                }
        }

        /// <summary>A visitor in their own clothes (no hard hat or hi-vis in the office), their look a hash of who they are.</summary>
        PersonView VisitorPerson(GameState s, VisitorMoment o)
        {
            int n = LifeSeed(s.seed, o.id) & 0x7fffffff;
            string skin = SKIN_TONES[n % SKIN_TONES.Length];
            string hair = HAIR_COLORS[(n / 7) % HAIR_COLORS.Length];
            int style = (n / 61) % 4;
            float scale = 0.94f + 0.12f * ((n / 251) % 100) / 100f;
            var (top, legs) = VISITOR_CLOTHES[o.kind];
            var pv = BuildPerson(dynamicRoot, $"Visitor {o.id}", "visitor", top, skin, hair, false, style, scale, false, legs);
            Hold(pv.bones[(int)B.scanner], ref pv.scanner, false);
            Hold(pv.bones[(int)B.tablet], ref pv.tablet, false);
            Hold(pv.bones[(int)B.label], ref pv.label, false);
            return pv;
        }
    }
}
