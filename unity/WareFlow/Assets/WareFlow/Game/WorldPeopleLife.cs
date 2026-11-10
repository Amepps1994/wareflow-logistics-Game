using System;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The life in the people (world pass 5, November 2026; drawn only, the simulation is untouched). Before this, anyone
    /// standing stood as still as a statue, a walker snapped from mid-stride to standing, an operator appeared in a
    /// forklift's seat from beside it (and stood inside its body for the moment it took to climb off), and a driver
    /// reversing kept looking ahead. Now:
    ///
    /// - Everyone breathes (the chest rising a few millimetres every four seconds or so), and someone standing moves
    ///   their weight from one leg to the other now and then: the hips drop to the free leg's side, its knee softens, the
    ///   shoulders level out over them (contrapposto).
    /// - People standing about have habits of their own, a few seconds each: arms folded, hands on hips or behind their
    ///   back, a look at their watch, a look at their phone, a scratch of the head; townsfolk hands in pockets; drivers
    ///   waiting in their zone fold their arms or check their phone. At a post with work in hand they only breathe and
    ///   shift their weight.
    /// - At the break table they drink their tea, look at their phones and talk to the person beside them (turning to
    ///   them, a hand going as they talk); at a desk they type, take a call, sit back and think.
    /// - A walker eases into and out of their stride (WorldPeople.Pose's stride).
    /// - A forklift operator looks over their shoulder while reversing (the body turned, one hand off the wheel onto the
    ///   guard's rear post), up at the forks while lifting high, down at them as they slide into a pallet, and into a
    ///   turn as they take it, leaning a little with it.
    /// - Climbing aboard (the sim's 1.6 s of boarding) they step to the forklift's side, take hold of the guard, step up
    ///   and swing into the seat to face forward; climbing off is the same the other way, ending where the simulation
    ///   puts them.
    ///
    /// All of it runs on the simulation's clock (a pause holds it, fast-forward quickens it) and is seeded by who the
    /// person is, so each keeps their own rhythm and habits and a loaded game looks the same. Reduced motion keeps them
    /// still. It costs a few bone rotations a person a frame and nothing on the GPU.
    /// </summary>
    public sealed partial class WorldView
    {
        enum LifeMode { idle, waiting, post, bench, desk, zone, town, townWaiting, smoker }

        enum Habit { none, foldArms, hipHands, watch, phone, scratch, behindBack, pockets, drink, talk, type, call, sitBack }

        static readonly Habit[] IDLE_HABITS = { Habit.foldArms, Habit.hipHands, Habit.watch, Habit.phone, Habit.scratch, Habit.behindBack, Habit.foldArms };
        static readonly Habit[] WAITING_HABITS = { Habit.foldArms, Habit.hipHands, Habit.watch, Habit.behindBack };
        static readonly Habit[] ZONE_HABITS = { Habit.foldArms, Habit.phone, Habit.watch, Habit.foldArms, Habit.scratch, Habit.hipHands };
        static readonly Habit[] TOWN_HABITS = { Habit.pockets, Habit.phone, Habit.foldArms, Habit.watch, Habit.pockets, Habit.phone };
        static readonly Habit[] BENCH_HABITS = { Habit.drink, Habit.phone, Habit.talk, Habit.drink, Habit.talk, Habit.sitBack };
        static readonly Habit[] DESK_HABITS = { Habit.type, Habit.type, Habit.call, Habit.type, Habit.sitBack, Habit.type };

        /// <summary>A person's own seed for the life layer (never 0, which marks "not yet seeded").</summary>
        static int LifeSeed(int worldSeed, string id)
        {
            uint h = 2166136261u ^ (uint)worldSeed;
            if (id != null) foreach (char c in id) h = unchecked((h ^ c) * 16777619u);
            h ^= h >> 13;
            h = unchecked(h * 0x5bd1e995u);
            h ^= h >> 15;
            return (int)(h & 0x7fffffff) | 1;
        }

        static uint LifeHash(int seed, long n)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9e3779b1u ^ (uint)n * 0x85ebca6bu ^ (uint)(n >> 32) * 0xc2b2ae35u;
                h ^= h >> 16;
                h *= 0x7feb352du;
                h ^= h >> 15;
                h *= 0x846ca68bu;
                h ^= h >> 16;
                return h;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Turning bones (in a bone's own frame: x forward, y up, z to the person's left, as WorldPeople builds them)

        /// <summary>A chest or head bowed forward (positive) or back.</summary>
        static Quaternion Bow(float a) => Quaternion.Euler(0, 0, -a * Mathf.Rad2Deg);

        /// <summary>A turn to the person's right (positive) or left, about the vertical.</summary>
        static Quaternion Turn(float a) => Quaternion.Euler(0, a * Mathf.Rad2Deg, 0);

        /// <summary>A tilt with the top towards the person's right (positive) or left.</summary>
        static Quaternion Tilt(float a) => Quaternion.Euler(-a * Mathf.Rad2Deg, 0, 0);

        /// <summary>
        /// An upper arm (side -1 left, 1 right): turned in about its own length (`twist`, positive turning the forearm in
        /// across the body), raised out sideways (`side`, positive away from the body), then forward (`fwd`).
        /// </summary>
        static Quaternion Arm(int s, float fwd, float side, float twist) =>
            Swing(fwd) * Quaternion.Euler(s * side * Mathf.Rad2Deg, 0, 0) * Quaternion.Euler(0, -s * twist * Mathf.Rad2Deg, 0);

        struct ArmTarget
        {
            public float fwd, side, twist, elbow;
            public ArmTarget(float fwd, float side, float twist, float elbow)
            {
                this.fwd = fwd; this.side = side; this.twist = twist; this.elbow = elbow;
            }
        }

        static void ArmTo(PersonView v, int s, ArmTarget a, float w)
        {
            if (w <= 0) return;
            var up = v.bones[(int)(s > 0 ? B.upperArmR : B.upperArmL)];
            var fore = v.bones[(int)(s > 0 ? B.forearmR : B.forearmL)];
            up.localRotation = Quaternion.Slerp(up.localRotation, Arm(s, a.fwd, a.side, a.twist), w);
            fore.localRotation = Quaternion.Slerp(fore.localRotation, Swing(a.elbow), w);
        }

        static float Ease(float t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);

        /// <summary>
        /// The habit someone shows at `t` (sim seconds) and how far into it they are (0..1, eased in and out): their days
        /// run in cycles of 9 to 17 s, each their own length; in a little over half of them they take up a habit from
        /// `menu` for a while, short ones (a look at the watch, a scratch) shorter.
        /// </summary>
        static Habit HabitAt(int seed, double t, Habit[] menu, out float w, int busy = 58)
        {
            w = 0;
            float period = 9 + seed % 9;
            double u = t / period + (seed % 997) / 997.0;
            long n = (long)Math.Floor(u);
            float f = (float)(u - n);
            uint h = LifeHash(seed, n);
            if (h % 100 >= busy) return Habit.none;
            var g = menu[(h >> 8) % (uint)menu.Length];
            bool brief = g == Habit.watch || g == Habit.scratch;
            float a = 0.06f + ((h >> 16) % 20) / 100f;
            float len = brief ? 2.6f / period : 0.5f + ((h >> 21) % 30) / 100f;
            float b = Mathf.Min(0.97f, a + len);
            float ramp = 0.75f / period;
            w = Ease(Mathf.Min((f - a) / ramp, (b - f) / ramp));
            return w > 0 ? g : Habit.none;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Standing

        /// <summary>
        /// Someone standing (`amount`: 1 standing still, less while a step dies away): breathing, the weight from leg to
        /// leg, and the habits of their kind of standing about. After Pose, before the head's glance at forklifts.
        /// </summary>
        static void StandLife(PersonView v, double t, LifeMode mode, float amount = 1)
        {
            if (amount <= 0.01f) return;
            var bn = v.bones;
            int seed = v.seed;
            float ft = (float)(t % 100000);
            // breathing: about 15 breaths a minute, each person their own rate
            float br = Mathf.Sin(ft * (1.45f + (seed % 7) * 0.05f) + seed % 13) * amount;
            bn[(int)B.chest].localRotation = bn[(int)B.chest].localRotation * Bow(-0.014f * br);
            // the weight from one leg to the other: slow, uneven, now one side, now the other (contrapposto: the hips drop
            // to the free leg's side, its knee softens, the shoulders level out above)
            float ws = (Mathf.Sin(ft * 0.21f + seed % 17) * 0.65f + Mathf.Sin(ft * 0.083f + seed % 29) * 0.35f) * amount;
            ws = Mathf.Clamp(ws * 1.6f, -1, 1);
            float tilt = 0.05f * ws;
            bn[(int)B.pelvis].localRotation = bn[(int)B.pelvis].localRotation * Tilt(tilt);
            // the legs stay upright under the tilted hips; the free one's knee bends
            bn[(int)B.thighL].localRotation = Tilt(-tilt) * bn[(int)B.thighL].localRotation;
            bn[(int)B.thighR].localRotation = Tilt(-tilt) * bn[(int)B.thighR].localRotation;
            float freeL = Mathf.Max(0, ws), freeR = Mathf.Max(0, -ws);
            if (freeL > 0)
            {
                bn[(int)B.thighL].localRotation = bn[(int)B.thighL].localRotation * Swing(0.09f * freeL);
                bn[(int)B.shinL].localRotation = bn[(int)B.shinL].localRotation * Swing(-0.2f * freeL);
                bn[(int)B.footL].localRotation = bn[(int)B.footL].localRotation * Swing(0.1f * freeL);
            }
            if (freeR > 0)
            {
                bn[(int)B.thighR].localRotation = bn[(int)B.thighR].localRotation * Swing(0.09f * freeR);
                bn[(int)B.shinR].localRotation = bn[(int)B.shinR].localRotation * Swing(-0.2f * freeR);
                bn[(int)B.footR].localRotation = bn[(int)B.footR].localRotation * Swing(0.1f * freeR);
            }
            bn[(int)B.chest].localRotation = bn[(int)B.chest].localRotation * Tilt(-tilt * 0.85f);
            if (mode == LifeMode.post) return;
            var menu = mode == LifeMode.waiting ? WAITING_HABITS : mode == LifeMode.zone ? ZONE_HABITS : mode == LifeMode.town || mode == LifeMode.townWaiting ? TOWN_HABITS : IDLE_HABITS;
            var g = HabitAt(seed, t, menu, out float w);
            TakeUp(v, g, w * amount, ft);
        }

        /// <summary>A habit `g` taken up `w` of the way (0..1) from whatever pose the bones are in.</summary>
        static void TakeUp(PersonView v, Habit g, float w, float ft)
        {
            var bn = v.bones;
            bool phone = false, cup = false;
            switch (g)
            {
                case Habit.foldArms:
                    ArmTo(v, 1, new ArmTarget(0.3f, -0.1f, 1.35f, 1.6f), w);
                    ArmTo(v, -1, new ArmTarget(0.34f, -0.1f, 1.3f, 1.55f), w);
                    break;
                case Habit.hipHands:
                    ArmTo(v, 1, new ArmTarget(-0.12f, 0.62f, 1.45f, 1.25f), w);
                    ArmTo(v, -1, new ArmTarget(-0.12f, 0.62f, 1.45f, 1.25f), w);
                    break;
                case Habit.behindBack:
                    ArmTo(v, 1, new ArmTarget(-0.38f, 0.1f, 1.85f, 1.3f), w);
                    ArmTo(v, -1, new ArmTarget(-0.38f, 0.1f, 1.85f, 1.35f), w);
                    break;
                case Habit.pockets:
                    ArmTo(v, 1, new ArmTarget(-0.05f, 0.14f, 0.35f, 0.42f), w);
                    ArmTo(v, -1, new ArmTarget(-0.05f, 0.14f, 0.35f, 0.42f), w);
                    break;
                case Habit.watch:
                    ArmTo(v, -1, new ArmTarget(0.62f, -0.06f, 1.05f, 1.78f), w);
                    bn[(int)B.head].localRotation = bn[(int)B.head].localRotation * Turn(-0.18f * w) * Bow(0.42f * w);
                    break;
                case Habit.phone:
                    ArmTo(v, 1, new ArmTarget(0.32f, -0.04f, 0.25f, 1.75f), w);
                    ArmTo(v, -1, new ArmTarget(0.26f, -0.04f, 0.35f, 1.5f), w);
                    bn[(int)B.head].localRotation = bn[(int)B.head].localRotation * Bow(0.5f * w);
                    phone = w > 0.35f;
                    break;
                case Habit.scratch:
                    ArmTo(v, 1, new ArmTarget(2.35f, 0.42f, 0.5f, 2.05f), w);
                    bn[(int)B.head].localRotation = bn[(int)B.head].localRotation * Bow(0.16f * w) * Tilt(-0.12f * w);
                    // (a scratch: the hand works a little)
                    bn[(int)B.forearmR].localRotation = bn[(int)B.forearmR].localRotation * Swing(0.08f * w * Mathf.Sin(ft * 14));
                    break;
            }
            Hold(bn[(int)B.phone], ref v.phone, phone);
            Hold(bn[(int)B.cup], ref v.cup, cup);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Sitting

        /// <summary>
        /// Someone sitting at the break table (tea, phone, a word with the person beside them, sitting back) or at a desk
        /// (typing, a call, sitting back to think), and breathing. After Pose.
        /// </summary>
        static void SeatedLife(PersonView v, double t, LifeMode mode)
        {
            var bn = v.bones;
            int seed = v.seed;
            float ft = (float)(t % 100000);
            float br = Mathf.Sin(ft * (1.4f + (seed % 7) * 0.05f) + seed % 13);
            bn[(int)B.chest].localRotation = bn[(int)B.chest].localRotation * Bow(-0.012f * br);
            var g = HabitAt(seed, t, mode == LifeMode.desk ? DESK_HABITS : BENCH_HABITS, out float w, mode == LifeMode.desk ? 90 : 70);
            SeatedHabit(v, mode, g, w, ft, Mathf.Clamp01(Mathf.Sin(ft * 0.9f + seed % 5) * 2.2f - 1.0f));
        }

        /// <summary>A seated habit `g`, `w` of the way in (`sip`: how far a mug is raised to the mouth, 0..1).</summary>
        static void SeatedHabit(PersonView v, LifeMode mode, Habit g, float w, float ft, float sip)
        {
            var bn = v.bones;
            int seed = v.seed;
            bool phone = false, cup = false;
            // a mug stays in hand at the table all break (it is only raised now and then)
            if (mode == LifeMode.bench && (seed >> 3) % 3 != 0) cup = true;
            switch (g)
            {
                case Habit.drink:
                {
                    cup = true;
                    // a sip: the mug up to the mouth for a moment in the middle of it, the head back a little
                    sip *= w;
                    ArmTo(v, 1, new ArmTarget(0.62f, -0.12f, 0.75f, 2.35f), sip);
                    bn[(int)B.head].localRotation = bn[(int)B.head].localRotation * Bow(-0.18f * sip);
                    break;
                }
                case Habit.phone:
                    ArmTo(v, 1, new ArmTarget(0.45f, -0.04f, 0.25f, 1.6f), w);
                    ArmTo(v, -1, new ArmTarget(0.4f, -0.04f, 0.35f, 1.45f), w);
                    bn[(int)B.head].localRotation = bn[(int)B.head].localRotation * Bow(0.5f * w);
                    phone = w > 0.35f;
                    cup = false;
                    break;
                case Habit.talk:
                {
                    // turned to the one beside them (this person's own side), a hand going as they speak, a nod now and then
                    float side = (seed >> 5) % 2 == 0 ? 1 : -1;
                    bn[(int)B.head].localRotation = bn[(int)B.head].localRotation * Turn(side * 0.6f * w) * Bow(0.06f * w * Mathf.Sin(ft * 2.3f));
                    bn[(int)B.chest].localRotation = bn[(int)B.chest].localRotation * Turn(side * 0.15f * w);
                    float speak = Mathf.Max(0, Mathf.Sin(ft * 0.55f + seed % 7));
                    ArmTo(v, 1, new ArmTarget(0.5f, 0.08f, 0.35f, 1.05f + 0.3f * Mathf.Sin(ft * 4.6f)), w * speak);
                    break;
                }
                case Habit.sitBack:
                    bn[(int)B.chest].localRotation = bn[(int)B.chest].localRotation * Bow(-0.14f * w);
                    ArmTo(v, 1, new ArmTarget(0.3f, -0.1f, 1.35f, 1.6f), w);
                    ArmTo(v, -1, new ArmTarget(0.34f, -0.1f, 1.3f, 1.55f), w);
                    cup = false;
                    break;
                case Habit.type:
                {
                    // the hands working at the keyboard, the eyes on the screen
                    float tap = Mathf.Sin(ft * 23f) * 0.035f * w, tap2 = Mathf.Sin(ft * 19f + 1.7f) * 0.035f * w;
                    bn[(int)B.forearmR].localRotation = bn[(int)B.forearmR].localRotation * Swing(tap);
                    bn[(int)B.forearmL].localRotation = bn[(int)B.forearmL].localRotation * Swing(tap2);
                    bn[(int)B.head].localRotation = bn[(int)B.head].localRotation * Bow(0.08f * w) * Turn(0.12f * Mathf.Sin(ft * 0.3f + seed % 11) * w);
                    break;
                }
                case Habit.call:
                    // the phone to the ear, the head tilted to it
                    ArmTo(v, 1, new ArmTarget(0.38f, 0.32f, 0.85f, 2.55f), w);
                    bn[(int)B.head].localRotation = bn[(int)B.head].localRotation * Tilt(0.14f * w);
                    phone = w > 0.4f;
                    break;
            }
            Hold(bn[(int)B.phone], ref v.phone, phone);
            Hold(bn[(int)B.cup], ref v.cup, cup);
        }

        // -------------------------------------------------------------------------------------------------------------
        // At the wheel

        /// <summary>
        /// A forklift operator's eyes and body on the job: over the shoulder while reversing (turned in the seat, the hand
        /// on that side off the wheel onto the guard's rear post), into a turn, up at the forks on a high lift and down at
        /// them going into a pallet, leaning a little with a turn. Eased so the head never snaps. After Pose.
        /// </summary>
        void DriverLook(GameState s, PersonView v, Forklift f, float alpha, float dt)
        {
            if (f == null) return;
            double mx = f.x - f.prevX, mz = f.z - f.prevZ;
            double ch = Math.Cos(f.heading), sh = Math.Sin(f.heading);
            bool moving = Math.Abs(f.speed) > 0.25 && mx * mx + mz * mz > 1e-9;
            bool reversing = moving && mx * ch + mz * sh < 0;
            // its turn rate (rad/s) from the last tick
            float turn = (float)(MathUtil.WrapAngle(f.heading - f.prevHeading) / Sim.Config.Balance.TICK);
            float yaw = 0, chest = 0, pitch = 0, lean = 0;
            if (reversing)
            {
                // over the shoulder the back swings to (or their own way on a straight run)
                float side = Mathf.Abs(turn) > 0.05f ? Mathf.Sign(turn) : (v.seed >> 4) % 4 == 0 ? -1 : 1;
                yaw = side * 72;
                chest = side * 30;
                pitch = -8;
            }
            else if (moving)
            {
                yaw = Mathf.Clamp(turn * 24, -32, 32);
                lean = Mathf.Clamp(-turn * (float)Math.Abs(f.speed) * 2.2f, -6, 6);
            }
            // the forks: up at them on a high lift, down at them going into or out of a pallet near the floor
            bool handling = f.status == ForkliftStatus.pickingUp || f.status == ForkliftStatus.droppingOff || Math.Abs(f.fork - f.prevFork) > 1e-4;
            if (handling && !reversing)
            {
                float eye = 1.95f, reach = 1.5f;
                float up = Mathf.Atan2((float)f.fork + 0.35f - eye, reach) * Mathf.Rad2Deg;
                pitch = Mathf.Clamp(up, -20, 48);
                yaw *= 0.3f;
            }
            float k = 1 - Mathf.Exp(-dt * 4.5f);
            v.lookYaw += (yaw - v.lookYaw) * k;
            v.chestYaw += (chest - v.chestYaw) * k;
            v.lookPitch += (pitch - v.lookPitch) * k;
            v.lean += (lean - v.lean) * k;
            ApplyLook(v, (float)s.time);
        }

        /// <summary>A driver's eased look (PersonView's lookYaw, chestYaw, lookPitch, lean) on their seated bones, and their breathing.</summary>
        static void ApplyLook(PersonView v, float time)
        {
            var bn = v.bones;
            float cy = v.chestYaw * Mathf.Deg2Rad;
            bn[(int)B.chest].localRotation = Turn(cy) * Tilt(v.lean * Mathf.Deg2Rad) * bn[(int)B.chest].localRotation;
            bn[(int)B.head].localRotation = Turn((v.lookYaw - v.chestYaw) * Mathf.Deg2Rad) * Bow(-v.lookPitch * Mathf.Deg2Rad) * bn[(int)B.head].localRotation;
            // turned round, the hand on the side they look to leaves the wheel for the guard's rear post
            float off = Mathf.Clamp01(Mathf.Abs(v.chestYaw) / 30);
            if (off > 0.02f)
            {
                int s2 = v.chestYaw > 0 ? 1 : -1;
                ArmTo(v, s2, new ArmTarget(-0.15f, 0.55f, 0.2f, 0.75f), off);
            }
            // breathing, as anyone sitting
            float ft = time % 100000;
            bn[(int)B.chest].localRotation = bn[(int)B.chest].localRotation * Bow(-0.01f * Mathf.Sin(ft * 1.5f + v.seed % 13));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Climbing aboard and off

        sealed class Climb
        {
            /// <summary>Where the person's root stands (plan x, z), its height over the floor, the way they face.</summary>
            public float x, z, y, h;
            /// <summary>0 standing on the floor .. 1 seated; how far up the step; a hand on the guard; the leading leg up.</summary>
            public float sit, step, grab, leg;
            /// <summary>Which side of the forklift they climb on (1 its right, -1 its left).</summary>
            public int side;
        }

        static readonly Climb climbScratch = new Climb();

        /// <summary>
        /// Where someone climbing aboard (or off) a forklift is, `now` into the simulation's 1.6 s of it: from where they
        /// stand to the forklift's side, a hand to the guard, up onto the step and round into the seat, facing forward.
        /// Off, the same backwards, ending where the simulation will put them (beside it, a little ahead).
        /// </summary>
        Climb ClimbOf(GameState s, SiteLayout L, StaffMember m, Forklift f, float alpha, double now)
        {
            float p = Mathf.Clamp01((float)((now - m.timer) / Sim.Config.Staff.STAFF.boardSeconds));
            bool on = m.status == StaffStatus.boarding;
            float k = on ? p : 1 - p;
            float fx = (float)(f.prevX + (f.x - f.prevX) * alpha), fz = (float)(f.prevZ + (f.z - f.prevZ) * alpha);
            float fh = (float)(f.prevHeading + MathUtil.WrapAngle(f.heading - f.prevHeading) * alpha);
            float cx = Mathf.Cos(fh), sx = Mathf.Sin(fh);
            var seat = new Vector2(fx - cx * 0.38f, fz - sx * 0.38f);
            Vector2 foot;
            if (on) foot = new Vector2((float)m.x, (float)m.z);
            else
            {
                var spot = StaffSystem.BoardingSpot(L, f);
                foot = new Vector2((float)spot.x + cx * 0.7f, (float)spot.z + sx * 0.7f);
            }
            // the forklift's side towards them
            var across = new Vector2(-sx, cx);
            int side = Vector2.Dot(foot - seat, across) >= 0 ? 1 : -1;
            var beside = seat + across * side * 0.66f;
            var c = climbScratch;
            c.side = side;
            float scale = personViews.TryGetValue(m.id, out var pv) ? pv.scale : 1;
            float seatRoot = VehicleModels.FORKLIFT_SEAT_Y - HIP * scale;
            const float STEP = 0.34f;
            float faceSeat = Mathf.Atan2(seat.y - foot.y, seat.x - foot.x);
            if (k < 0.35f)
            {
                // to the forklift's side, turning to it
                float u = Ease(k / 0.35f);
                var q = Vector2.Lerp(foot, beside, u);
                c.x = q.x; c.z = q.y; c.y = 0;
                float toSeat = Mathf.Atan2(seat.y - q.y, seat.x - q.x);
                c.h = (float.IsNaN(toSeat) ? faceSeat : toSeat);
                c.sit = 0; c.step = 0; c.leg = 0;
                c.grab = Ease((k - 0.15f) / 0.2f);
            }
            else if (k < 0.65f)
            {
                // a hand on the guard, a foot up onto the step, up
                float u = Ease((k - 0.35f) / 0.3f);
                var q = Vector2.Lerp(beside, Vector2.Lerp(beside, seat, 0.3f), u);
                c.x = q.x; c.z = q.y; c.y = STEP * u;
                c.h = Mathf.Atan2(seat.y - beside.y, seat.x - beside.x);
                c.sit = 0; c.step = u; c.grab = 1;
                c.leg = Mathf.Sin(u * Mathf.PI);
            }
            else
            {
                // round into the seat, facing forward
                float u = Ease((k - 0.65f) / 0.35f);
                var q = Vector2.Lerp(Vector2.Lerp(beside, seat, 0.3f), seat, u);
                c.x = q.x; c.z = q.y;
                c.y = Mathf.Lerp(STEP, seatRoot, u);
                float from = Mathf.Atan2(seat.y - beside.y, seat.x - beside.x);
                c.h = from + Mathf.DeltaAngle(from * Mathf.Rad2Deg, fh * Mathf.Rad2Deg) * Mathf.Deg2Rad * u;
                c.sit = u; c.step = 1; c.grab = 1 - u; c.leg = 0;
            }
            return c;
        }

        static readonly Quaternion[] poseStand = new Quaternion[BONES], poseSeat = new Quaternion[BONES];

        /// <summary>A climber's bones: standing (a hand up to the guard, the leading leg raised to the step) blended into the driver's seat.</summary>
        static void PoseClimb(PersonView v, Climb c)
        {
            var bn = v.bones;
            Pose(v, false, true, true, false, false, null, 0, 0);
            for (int i = 0; i < BONES; i++) poseSeat[i] = bn[i].localRotation;
            Pose(v, false, false, false, false, false, null, 0, 0);
            // the hand on the guard's front post (on the forklift's right side, facing it, the front is on their right)
            int hand = c.side > 0 ? 1 : -1;
            ArmTo(v, hand, new ArmTarget(2.1f, 0.25f, 0.2f, 0.55f), c.grab);
            // the leading leg up onto the step
            if (c.leg > 0)
            {
                var th = bn[(int)(hand > 0 ? B.thighR : B.thighL)];
                var sh = bn[(int)(hand > 0 ? B.shinR : B.shinL)];
                th.localRotation = Swing(1.05f * c.leg);
                sh.localRotation = Swing(-1.25f * c.leg);
            }
            bn[(int)B.chest].localRotation = Bow(0.12f * c.step * (1 - c.sit));
            for (int i = 0; i < BONES; i++) poseStand[i] = bn[i].localRotation;
            for (int i = 0; i < BONES; i++) bn[i].localRotation = Quaternion.Slerp(poseStand[i], poseSeat[i], c.sit);
        }
    }
}
