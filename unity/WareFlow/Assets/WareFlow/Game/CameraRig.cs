using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The site camera (the original render/CameraRig.ts and the camera half of worldInput.ts): it looks down on a target
    /// point from a yaw, a pitch and a distance, and every move eases there. Left drag pans, keeping the ground under the
    /// pointer, and coasts on release unless the pointer was held still; middle drag turns the view freely and snaps it
    /// to the nearest diagonal on release; the wheel zooms towards the pointer; W A S D and the arrow keys pan (by where
    /// the keys sit); Q and E turn it in 90° steps; with Edge scrolling on, a pointer resting at the window's edge pans
    /// too. Reduced motion makes every move land at once and a drag never coast. The right button is left to the HUD's
    /// orders menu, and nothing that starts over the HUD moves the world. Focus, follow, the reset view and the whole-site view come from the HUD
    /// (HudKeys.cs); the target stays inside the site's bounds, and it sits in the middle of the part of the screen the
    /// HUD's panels leave free.
    ///
    /// The original's camera is orthographic with a zoom; this one keeps the port's perspective view and reads its
    /// distance as that zoom: the ground seen across the screen's height at the target, VIEW_HEIGHT / zoom, is the
    /// original's, so the original's zoom figures (1.12 to reset, 0.62 for the whole site, 1.7 to focus) frame alike.
    /// Yaw is in degrees, the original's yaw less 90° (Unity's left-handed plan, z flipped).
    /// </summary>
    public sealed class CameraRig : MonoBehaviour
    {
        public Vector3 target = new Vector3(-20, 0, 18);
        public float yaw = 15;
        public float pitch = 50;
        public float distance = 85;

        /// <summary>World units across the screen's height at zoom 1 (the original's VIEW_HEIGHT).</summary>
        public const float VIEW_HEIGHT = 66;
        public const float ZOOM_MIN = 0.42f;
        public const float ZOOM_MAX = 3.4f;
        /// <summary>The original's reset view (CAMERA_DEFAULT): plan (-21, -8), zoom 1.12, the original's yaw 45°. The bench's views keep it (so its numbers stay comparable).</summary>
        public const float DEFAULT_X = -21, DEFAULT_Z = -8, DEFAULT_ZOOM = 1.12f, DEFAULT_YAW = 45 - 90;
        /// <summary>
        /// The yaw a career opens on (HudTopBar.BarResetCamera) and the Reset view (R, the house button) returns to, so
        /// the two agree; the sun's path through the day is set for it (Daylight: three-quarter light, never straight from
        /// behind the camera).
        /// </summary>
        public const float START_YAW = 15;
        /// <summary>Plan bounds of the look-at point, so the view cannot be lost.</summary>
        const float BX0 = -110, BX1 = 90, BZ0 = -90, BZ1 = 100;
        /// <summary>A pointer still for this long (s) before release ends the drag without a glide.</summary>
        const float HOLD = 0.08f;
        /// <summary>Keyboard pan, world units a second at zoom 1.</summary>
        public const float PAN_SPEED = 46;
        /// <summary>Pixels a press moves before it is a drag.</summary>
        public const float DRAG_START = 5;

        /// <summary>The HUD says whether a screen point is over one of its panels (a press or the wheel there is the HUD's).</summary>
        [NonSerialized] public Func<Vector2, bool> overHud;
        /// <summary>Nothing moves the camera (the title screen); it turns slowly instead.</summary>
        [NonSerialized] public bool inputBlocked;
        /// <summary>The camera keys are off (the player is typing).</summary>
        [NonSerialized] public bool keysBlocked;
        /// <summary>The arrow keys are someone else's (the orders menu moves through its rows with them).</summary>
        [NonSerialized] public bool arrowsBlocked;
        /// <summary>Focus, reset, rotation and zoom snap instead of gliding, and a drag never coasts (Settings → Reduced motion, or the system's preference: GameSettings.Calm, read each frame).</summary>
        [NonSerialized] public bool reducedMotion;
        /// <summary>A dialog stands over the game (Settings opened from the top bar): nothing moves the camera, keys and edges included.</summary>
        [NonSerialized] public bool dialogOpen;
        /// <summary>
        /// Settings → Accessibility → Camera speed (0.5 to 2, read each frame): the keys' and the edges' pan, the middle
        /// button's turn and the glide to a 90° step, and each zoom step of the wheel and the + and − keys go this much
        /// faster. Dragging the ground keeps it under the pointer whatever the speed.
        /// </summary>
        [NonSerialized] public float speedScale = 1;
        /// <summary>The plan point (x, z) to follow each frame, or null when it is gone (follow mode ends).</summary>
        [NonSerialized] public Func<Vector2?> follow;
        /// <summary>The share of the screen the HUD covers on each side: x left, y right, z top, w bottom.</summary>
        public Vector4 Insets { get; private set; }

        Vector3 desired;
        float desiredYaw, zoom, desiredZoom;
        bool started, framing;
        Vector2 velocity;
        float lastPanAt = -1;
        Vector3 lastTarget;
        float lastDistance, lastYaw;
        Camera cam;

        // pointer state: the left (pan) and middle (rotate) presses that started over the world
        bool leftDown, leftDragging, middleDown, middleDragging;
        Vector2 leftFrom, leftPrev, middleFrom, middlePrev;
        float leftPrevAt;
        (Vector2 screen, Vector3 world)? zoomAnchor;

        Camera Cam => cam != null ? cam : cam = GetComponent<Camera>();

        float TanHalf => Mathf.Tan((Cam != null ? Cam.fieldOfView : 40) * 0.5f * Mathf.Deg2Rad);

        /// <summary>The camera distance that shows the original's zoom.</summary>
        public float DistanceFor(float z) => VIEW_HEIGHT / (2 * Mathf.Max(1e-4f, z) * TanHalf);

        public float ZoomFor(float d) => VIEW_HEIGHT / (2 * Mathf.Max(1e-4f, d) * TanHalf);

        /// <summary>The zoom now and the one it eases to.</summary>
        public float Zoom => started ? zoom : ZoomFor(distance);
        public float DesiredZoom => started ? desiredZoom : ZoomFor(distance);
        public float DesiredYaw => started ? desiredYaw : yaw;
        /// <summary>Where the target eases to (Unity world, y 0).</summary>
        public Vector3 Desired => started ? desired : target;
        /// <summary>A left press is panning the view (the HUD then does not take its release for a click).</summary>
        public bool LeftDragging => leftDragging;
        /// <summary>A drag (pan or turn) is under way: hover picking waits.</summary>
        public bool Dragging => leftDragging || middleDragging;

        void Begin()
        {
            if (started) return;
            started = true;
            desired = target;
            desiredYaw = yaw;
            zoom = desiredZoom = ZoomFor(distance);
            Remember();
        }

        void Remember()
        {
            lastTarget = target;
            lastDistance = distance;
            lastYaw = yaw;
        }

        /// <summary>Someone set the target, the distance or the yaw directly (the guided shift, the screenshot tool): go there.</summary>
        void Adopt()
        {
            if (target != lastTarget)
            {
                desired = target;
                follow = null;
                velocity = Vector2.zero;
            }
            if (!Mathf.Approximately(distance, lastDistance)) zoom = desiredZoom = ZoomFor(distance);
            if (!Mathf.Approximately(yaw, lastYaw)) desiredYaw = yaw;
        }

        void LateUpdate()
        {
            long t = BenchSections.Start();
            Begin();
            Adopt();
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            reducedMotion = GameSettings.Calm;
            speedScale = GameSettings.CameraSpeed;
            if (dialogOpen && !inputBlocked) EndPresses();
            else if (!inputBlocked)
            {
                ReadPointer();
                if (!keysBlocked) ReadKeys(dt);
                ReadEdge(dt);
            }
            else
            {
                EndPresses();
                // the world behind the title screen turns slowly
                if (!reducedMotion) desiredYaw += dt * 0.035f * Mathf.Rad2Deg;
            }
            Step(dt);
            Remember();
            // the shadows fitted to where the camera now is, before this frame draws (a player build: GraphicsQuality)
            GraphicsQuality.FitShadows(distance, pitch, Cam != null ? Cam.fieldOfView : 40, Cam != null ? Cam.aspect : 16f / 9);
            BenchSections.Lap(BenchSections.CAMERA, ref t);
        }

        bool OverHud(Vector2 p) => overHud != null && overHud(p);

        void EndPresses()
        {
            if (leftDragging) EndDrag();
            if (middleDragging) SnapYaw();
            leftDown = leftDragging = middleDown = middleDragging = false;
        }

        void ReadPointer()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            var pos = mouse.position.ReadValue();
            float now = Time.unscaledTime;
            // presses that start over the world (one over a panel is the panel's)
            if (mouse.leftButton.wasPressedThisFrame)
            {
                // a press whose release was never delivered ends here, so the rig cannot stay in drag mode
                if (leftDragging) EndDrag();
                leftDown = !OverHud(pos);
                leftDragging = false;
                leftFrom = leftPrev = pos;
                leftPrevAt = now;
            }
            if (mouse.middleButton.wasPressedThisFrame)
            {
                middleDown = !OverHud(pos);
                middleDragging = false;
                middleFrom = middlePrev = pos;
            }
            if (leftDown)
            {
                if (!mouse.leftButton.isPressed)
                {
                    if (leftDragging) EndDrag();
                    leftDown = leftDragging = false;
                }
                else
                {
                    if (!leftDragging && (pos - leftFrom).magnitude > DRAG_START)
                    {
                        leftDragging = true;
                        // a drag ends follow mode, any glide left over and a zoom still easing in round its anchor
                        follow = null;
                        velocity = Vector2.zero;
                        zoomAnchor = null;
                    }
                    if (leftDragging && pos != leftPrev)
                    {
                        DragPan(leftPrev, pos, Mathf.Max(0.001f, now - leftPrevAt), now);
                        leftPrev = pos;
                        leftPrevAt = now;
                    }
                }
            }
            if (middleDown)
            {
                if (!mouse.middleButton.isPressed)
                {
                    if (middleDragging) SnapYaw();
                    middleDown = middleDragging = false;
                }
                else
                {
                    if (!middleDragging && (pos - middleFrom).magnitude > DRAG_START) middleDragging = true;
                    if (middleDragging)
                    {
                        RotateFree((pos.x - middlePrev.x) * 0.006f * Mathf.Rad2Deg);
                        middlePrev = pos;
                    }
                }
            }
            // the wheel zooms towards the pointer, over the world only (a panel scrolls)
            float wheel = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(wheel) > 1e-3f && !OverHud(pos) && pos.x >= 0 && pos.y >= 0 && pos.x <= Screen.width && pos.y <= Screen.height)
                ZoomAt(Mathf.Exp(wheel * 100 * 0.0013f), pos);
        }

        void ReadKeys(float dt)
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            bool arrows = !arrowsBlocked;
            float dx = 0, dz = 0;
            if (kb.aKey.isPressed || (arrows && kb.leftArrowKey.isPressed)) dx -= 1;
            if (kb.dKey.isPressed || (arrows && kb.rightArrowKey.isPressed)) dx += 1;
            if (kb.wKey.isPressed || (arrows && kb.upArrowKey.isPressed)) dz += 1;
            if (kb.sKey.isPressed || (arrows && kb.downArrowKey.isPressed)) dz -= 1;
            if (dx != 0 || dz != 0)
            {
                float len = Mathf.Sqrt(dx * dx + dz * dz);
                PanBy(dx / len * PAN_SPEED * dt, dz / len * PAN_SPEED * dt);
            }
            if (kb.qKey.wasPressedThisFrame) RotateStep(-1);
            if (kb.eKey.wasPressedThisFrame) RotateStep(1);
        }

        /// <summary>The band at the window's edge, in pixels, that edge scrolling answers to (the original's 10 px, scaled with the screen past 1080 lines).</summary>
        static float EdgeBand => EDGE * Mathf.Max(1f, Screen.height / 1080f);

        /// <summary>The original's EDGE (px).</summary>
        public const float EDGE = 10;

        /// <summary>
        /// Edge scrolling (Settings → View): while the pointer rests within the band at an edge of the window over the
        /// world, the view pans that way at the keyboard's speed (and stops following). The top bar sits flush with the top
        /// edge, so the band over it counts as world; a pointer over any other panel, or outside the window, pans nothing.
        /// </summary>
        void ReadEdge(float dt)
        {
            if (!GameSettings.EdgePan || !Application.isFocused) return;
            var mouse = Mouse.current;
            if (mouse == null) return;
            var pos = mouse.position.ReadValue();
            float w = Screen.width, h = Screen.height, band = EdgeBand;
            if (!(pos.x >= 0 && pos.y >= 0 && pos.x < w && pos.y < h)) return;
            // screen y runs up from the bottom here; the original's runs down from the top
            float fromTop = h - 1 - pos.y;
            bool top = fromTop <= band;
            if (!top && OverHud(pos)) return;
            float dx = 0, dz = 0;
            if (pos.x <= band) dx -= 1;
            else if (pos.x >= w - band) dx += 1;
            if (top) dz += 1;
            else if (pos.y <= band) dz -= 1;
            if (dx == 0 && dz == 0) return;
            float len = Mathf.Sqrt(dx * dx + dz * dz);
            PanBy(dx / len * PAN_SPEED * dt, dz / len * PAN_SPEED * dt);
        }

        // ------------------------------------------------------------------------------------------------------------
        // The view's moves

        /// <summary>The ground point (y = level) under a screen position (pixels from the bottom left), if the ray meets it.</summary>
        public bool ScreenToGround(Vector2 screen, out Vector3 world, float level = 0)
        {
            world = Vector3.zero;
            var c = Cam;
            if (c == null) return false;
            var ray = c.ScreenPointToRay(screen);
            if (Mathf.Abs(ray.direction.y) < 1e-6f) return false;
            float t = (level - ray.origin.y) / ray.direction.y;
            if (t <= 0) return false;
            world = ray.origin + ray.direction * t;
            return true;
        }

        void EndDrag()
        {
            leftDragging = false;
            // the speed is sampled on pointer moves only: a pointer held still before letting go must not coast on its last move
            if (reducedMotion || Time.unscaledTime - lastPanAt > HOLD) velocity = Vector2.zero;
        }

        /// <summary>Direct-manipulation pan: the ground point under the pointer stays under it.</summary>
        void DragPan(Vector2 from, Vector2 to, float dt, float now)
        {
            if (!ScreenToGround(from, out var a) || !ScreenToGround(to, out var b)) return;
            float dx = a.x - b.x, dz = a.z - b.z;
            target.x += dx;
            target.z += dz;
            desired = target;
            ClampTarget();
            velocity = Vector2.Lerp(velocity, new Vector2(dx / dt, dz / dt), 0.5f);
            lastPanAt = now;
            Apply();
        }

        /// <summary>Zoom by a factor (at the Camera speed setting's), keeping the ground under the pointer where it is.</summary>
        public void ZoomAt(float factor, Vector2 screen)
        {
            Begin();
            zoomAnchor = ScreenToGround(screen, out var w) ? (screen, w) : ((Vector2, Vector3)?)null;
            desiredZoom = Mathf.Clamp(desiredZoom * Faster(factor), ZOOM_MIN, ZOOM_MAX);
        }

        /// <summary>Zoom by a factor (at the Camera speed setting's) about the middle of the view (the + and − keys).</summary>
        public void ZoomBy(float factor)
        {
            Begin();
            zoomAnchor = null;
            desiredZoom = Mathf.Clamp(desiredZoom * Faster(factor), ZOOM_MIN, ZOOM_MAX);
        }

        /// <summary>A zoom step at the Camera speed setting: twice the speed is the step taken twice.</summary>
        float Faster(float factor) => speedScale == 1 ? factor : Mathf.Pow(factor, speedScale);

        /// <summary>A damped 90° turn (Q −1, E +1).</summary>
        public void RotateStep(int dir)
        {
            Begin();
            desiredYaw += dir * 90;
        }

        void RotateFree(float degrees)
        {
            desiredYaw += degrees * speedScale;
            yaw = desiredYaw;
            Apply();
        }

        /// <summary>Snap a free turn to the nearest 90° step (the diagonals).</summary>
        void SnapYaw()
        {
            desiredYaw = Mathf.Round((desiredYaw + 45) / 90) * 90 - 45;
        }

        /// <summary>Pan along the screen's axes on the ground, so much right and forward at zoom 1 and the standard camera speed (ends follow mode).</summary>
        public void PanBy(float right, float forward)
        {
            Begin();
            var rot = Quaternion.Euler(0, yaw, 0);
            var d = (rot * Vector3.right * right + rot * Vector3.forward * forward) * speedScale / Mathf.Max(1e-3f, zoom);
            desired += new Vector3(d.x, 0, d.z);
            follow = null;
            ClampTarget();
        }

        /// <summary>Glide to a plan point (x east, z south), to a zoom if one is given.</summary>
        public void FocusPlan(double x, double z, float? toZoom = null)
        {
            Begin();
            framing = true;
            desired = new Vector3((float)x, 0, (float)-z);
            if (toZoom != null) desiredZoom = Mathf.Clamp(toZoom.Value, ZOOM_MIN, ZOOM_MAX);
            zoomAnchor = null;
            ClampTarget();
        }

        /// <summary>Glide to a plan point, closer in if it is far out (a focus: at least the original's 1.7); ends follow mode.</summary>
        public void Focus(double x, double z)
        {
            Begin();
            follow = null;
            FocusPlan(x, z, Mathf.Max(desiredZoom, 1.7f));
        }

        /// <summary>Back to the view a game opens on, keeping the nearest full turn.</summary>
        public void ResetView()
        {
            Begin();
            follow = null;
            framing = true;
            desired = new Vector3(DEFAULT_X, 0, -DEFAULT_Z);
            desiredZoom = DEFAULT_ZOOM;
            desiredYaw = START_YAW + Mathf.Round((desiredYaw - START_YAW) / 360) * 360;
            zoomAnchor = null;
        }

        /// <summary>The whole site in view.</summary>
        public void Overview()
        {
            Begin();
            follow = null;
            FocusPlan(-8, -2, 0.62f);
        }

        /// <summary>Glide to a pose (Unity world point, zoom, yaw), as the Operations view goes back to where the player was.</summary>
        public void GoTo(Vector3 to, float toZoom, float toYaw)
        {
            Begin();
            follow = null;
            framing = true;
            desired = new Vector3(to.x, 0, to.z);
            desiredZoom = Mathf.Clamp(toZoom, ZOOM_MIN, ZOOM_MAX);
            desiredYaw = toYaw;
            zoomAnchor = null;
            ClampTarget();
        }

        /// <summary>
        /// New HUD insets (shares of the screen). The target moves to the middle of the free area; with `keepWorld` the
        /// ground stays where it is on screen instead (the target shifts), so a panel coming or going does not slide the
        /// yard. A focus or reset glide under way keeps its destination and is framed by the new insets.
        /// </summary>
        public void SetInsets(Vector4 insets, bool keepWorld)
        {
            Begin();
            if ((insets - Insets).sqrMagnitude < 1e-8f) return;
            // a target set from outside this frame is taken up first, so the shift below does not hide it
            Adopt();
            var mid = new Vector2(Screen.width / 2f, Screen.height / 2f);
            var before = Vector3.zero;
            bool hit = keepWorld && ScreenToGround(mid, out before);
            Insets = insets;
            Apply();
            if (hit && ScreenToGround(mid, out var after))
            {
                float dx = before.x - after.x, dz = before.z - after.z;
                target.x += dx;
                target.z += dz;
                if (!framing)
                {
                    desired.x += dx;
                    desired.z += dz;
                }
                ClampTarget();
                Apply();
            }
            // the rig's own move, not someone setting the target from outside
            Remember();
        }

        void ClampTarget()
        {
            // plan z runs south; Unity's z is the plan's flipped
            desired.x = Mathf.Clamp(desired.x, BX0, BX1);
            desired.z = Mathf.Clamp(desired.z, -BZ1, -BZ0);
            target.x = Mathf.Clamp(target.x, BX0, BX1);
            target.z = Mathf.Clamp(target.z, -BZ1, -BZ0);
        }

        static float Damp(float lambda, float dt) => 1 - Mathf.Exp(-lambda * dt);

        void Step(float dt)
        {
            if (follow != null)
            {
                var p = follow();
                if (p != null) desired = new Vector3(p.Value.x, 0, -p.Value.y);
                else follow = null;
            }
            if (!leftDragging && velocity.sqrMagnitude > 0.01f)
            {
                desired.x += velocity.x * dt;
                desired.z += velocity.y * dt;
                velocity *= Mathf.Exp(-dt * 6);
                ClampTarget();
            }
            bool snap = reducedMotion;
            zoom += (desiredZoom - zoom) * (snap ? 1 : Damp(9, dt));
            if (Mathf.Abs(desiredZoom - zoom) < 1e-4f) zoom = desiredZoom;
            yaw += (desiredYaw - yaw) * (snap ? 1 : Damp(7 * speedScale, dt));
            if (Mathf.Abs(desiredYaw - yaw) < 1e-3f) yaw = desiredYaw;
            if (framing && new Vector2(desired.x - target.x, desired.z - target.z).magnitude < 0.01f) framing = false;
            if (!leftDragging)
            {
                float kt = snap ? 1 : Damp(follow != null ? 6 : 8, dt);
                target.x += (desired.x - target.x) * kt;
                target.z += (desired.z - target.z) * kt;
            }
            distance = DistanceFor(zoom);
            Apply();
            if (zoomAnchor != null)
            {
                var (screen, world) = zoomAnchor.Value;
                if (ScreenToGround(screen, out var w))
                {
                    float dx = world.x - w.x, dz = world.z - w.z;
                    target.x += dx;
                    target.z += dz;
                    desired.x += dx;
                    desired.z += dz;
                    ClampTarget();
                    Apply();
                }
                if (zoom == desiredZoom) zoomAnchor = null;
            }
        }

        /// <summary>
        /// Place the camera for the current target, yaw, pitch and distance: looking at the target, shifted sideways so the
        /// target sits in the middle of the part of the screen the HUD leaves free.
        /// </summary>
        public void Apply()
        {
            var rot = Quaternion.Euler(pitch, yaw, 0);
            var c = Cam;
            float halfH = distance * TanHalf;
            float halfW = halfH * (c != null ? c.aspect : 16f / 9f);
            var i = Insets;
            // where the middle of the free area is, from the screen's middle (-1..1 each way, up positive)
            float sx = i.x - i.y, sy = i.w - i.z;
            transform.position = target - rot * Vector3.forward * distance - rot * Vector3.right * (sx * halfW) - rot * Vector3.up * (sy * halfH);
            transform.rotation = rot;
        }
    }

    /// <summary>
    /// The Operations view's framing (the original render/operationsView.ts): the working warehouse (each dock with a
    /// trailer's tail and its staging rows, the rack fronts, the sorting area and the holding strip) as close as the
    /// screen allows, from the site's own layout, the camera's turn and the part of the screen the HUD leaves free.
    /// </summary>
    public static class OperationsView
    {
        /// <summary>Zoom range for the view: close enough to lift the roof and see people and cartons, never closer than this.</summary>
        public const float OPS_MIN = 1.35f, OPS_MAX = 2.3f;
        /// <summary>Below this zoom the player has left the Operations view.</summary>
        public const float OPS_LEAVE_ZOOM = 1.08f;
        /// <summary>Margin kept round the working area (share of its size).</summary>
        const double MARGIN = 0.08;
        /// <summary>Rack bays from the cross aisle the view keeps in: the fronts where forklifts put away and pick.</summary>
        const int RACK_FRONT_BAYS = 5;

        /// <summary>The points the view keeps on screen (plan x, y, z).</summary>
        public static List<(double x, double y, double z)> Points(SiteLayout L)
        {
            var pts = new List<(double, double, double)>();
            void Box(double x0, double x1, double z0, double z1, double y1)
            {
                foreach (var x in new[] { x0, x1 })
                    foreach (var z in new[] { z0, z1 })
                        foreach (var y in new[] { 0, y1 })
                            pts.Add((x, y, z));
            }
            double lastRow = INTERIOR.stageRows[INTERIOR.stageRows.Length - 1];
            foreach (var d in L.docks)
            {
                // a hub's inbound door: the door and the feeder's climb behind it, no staging rows
                if (d.side == DockSide.north) Box(d.x - DOOR_WIDTH / 2 - 0.6, d.x + DOOR_WIDTH / 2 + 0.6, d.wallZ - 3.5, d.wallZ + 8.6, 4.2);
                else Box(d.x - DOOR_WIDTH / 2 - 0.6, d.x + DOOR_WIDTH / 2 + 0.6, d.wallZ + 3.5, lastRow - 0.8, 4.2);
            }
            var faces = RackFacesOf(L.hub, L.rackFaces);
            if (faces.Count > 0)
            {
                double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity;
                foreach (var f in faces)
                {
                    x0 = Math.Min(x0, f.x);
                    x1 = Math.Max(x1, f.x);
                }
                int n = Math.Min(RACK_FRONT_BAYS, INTERIOR.rackBays.Length);
                Box(x0 - 0.8, x1 + 0.8, INTERIOR.crossZ, INTERIOR.rackBays[n - 1] - 0.8, 3.6);
            }
            if (L.sort != null && L.sort.lanes.Length > 0)
            {
                var first = L.sort.lanes[0];
                var last = L.sort.lanes[L.sort.lanes.Length - 1];
                Box(first.spurX - 1, last.bayXs[last.bayXs.Length - 1] + 1.2, L.sort.slotZNorth + 1.2, L.sort.slotZSouth - 1.2, 2.4);
            }
            if (L.hold != null) Box(L.hold.spurX - 1, L.hold.bayXs[L.hold.bayXs.Length - 1] + 1.2, L.hold.slotZNorth - 1.2, L.hold.slotZSouth + 1.2, 2.4);
            return pts;
        }

        /// <summary>
        /// Where to look (plan x, z) and how close, so the layout's working area fills the free part of the screen at the
        /// camera's turn and tilt (yaw in the port's degrees, insets as shares of the screen).
        /// </summary>
        public static (double x, double z, float zoom) Frame(SiteLayout L, float yawDegrees, float pitchDegrees, Vector4 insets, float aspect)
        {
            var points = Points(L);
            if (points.Count == 0) return (0, 0, OPS_MIN);
            // the original's yaw (from +x towards +z on the plan) and its screen axes: right = (sin y, 0, −cos y),
            // up = (−sin p · cos y, cos p, −sin p · sin y)
            double yw = (yawDegrees + 90) * Math.PI / 180, p = pitchDegrees * Math.PI / 180;
            double sy = Math.Sin(yw), cy = Math.Cos(yw), sp = Math.Sin(p), cp = Math.Cos(p);
            double a = double.PositiveInfinity, b = double.NegativeInfinity, c = double.PositiveInfinity, d = double.NegativeInfinity;
            foreach (var (x, y, z) in points)
            {
                double sx = x * sy - z * cy;
                double su = -sp * cy * x + cp * y - sp * sy * z;
                a = Math.Min(a, sx);
                b = Math.Max(b, sx);
                c = Math.Min(c, su);
                d = Math.Max(d, su);
            }
            // the ground point that sits at the centre of the box on screen
            double across = (a + b) / 2;
            double along = -((c + d) / 2) / sp;
            double gx = along * cy + across * sy;
            double gz = along * sy - across * cy;
            // the free part of the screen, in screen heights
            double freeW = Math.Max(0.05, (1 - insets.x - insets.y)) * aspect;
            double freeH = Math.Max(0.05, 1 - insets.z - insets.w);
            double zw = freeW * CameraRig.VIEW_HEIGHT / Math.Max(1e-6, (b - a) * (1 + MARGIN));
            double zh = freeH * CameraRig.VIEW_HEIGHT / Math.Max(1e-6, (d - c) * (1 + MARGIN));
            double fit = Math.Min(zw, zh);
            return (gx, gz, Mathf.Clamp((float)fit, OPS_MIN, OPS_MAX));
        }
    }
}
