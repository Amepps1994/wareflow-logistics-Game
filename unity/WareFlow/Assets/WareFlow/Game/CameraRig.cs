using UnityEngine;
using UnityEngine.InputSystem;

namespace WareFlow.Game
{
    /// <summary>
    /// The site camera: it looks down on a target point from a yaw, a pitch and a distance. Right mouse drag turns it,
    /// middle drag (or WASD and the arrow keys) pans it across the ground, the wheel zooms, Q and E turn it.
    /// </summary>
    public sealed class CameraRig : MonoBehaviour
    {
        public Vector3 target = new Vector3(-20, 0, 18);
        public float yaw = 15;
        public float pitch = 50;
        public float distance = 85;
        public float minDistance = 12;
        public float maxDistance = 220;

        void LateUpdate()
        {
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            float dt = Time.unscaledDeltaTime;
            if (mouse != null)
            {
                var delta = mouse.delta.ReadValue();
                if (mouse.rightButton.isPressed)
                {
                    yaw += delta.x * 0.25f;
                    pitch = Mathf.Clamp(pitch - delta.y * 0.2f, 15, 85);
                }
                if (mouse.middleButton.isPressed) Pan(-delta.x * distance * 0.0015f, -delta.y * distance * 0.0015f);
                float wheel = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f) distance = Mathf.Clamp(distance * Mathf.Pow(0.9f, wheel / 120f), minDistance, maxDistance);
            }
            if (kb != null)
            {
                float speed = distance * 0.8f * dt;
                float right = (kb.dKey.isPressed || kb.rightArrowKey.isPressed ? 1 : 0) - (kb.aKey.isPressed || kb.leftArrowKey.isPressed ? 1 : 0);
                float fwd = (kb.wKey.isPressed || kb.upArrowKey.isPressed ? 1 : 0) - (kb.sKey.isPressed || kb.downArrowKey.isPressed ? 1 : 0);
                if (right != 0 || fwd != 0)
                {
                    glideTo = null;
                    Pan(right * speed, fwd * speed);
                }
                if (kb.qKey.isPressed) yaw -= 60 * dt;
                if (kb.eKey.isPressed) yaw += 60 * dt;
            }
            Apply();
        }

        Vector3? glideTo;

        /// <summary>Glide the camera's target to a point on the plan (x east, z south), closer in if it is far out.</summary>
        public void Focus(double x, double z)
        {
            glideTo = new Vector3((float)x, 0, (float)-z);
            if (distance > 70) distance = 70;
        }

        void Update()
        {
            if (glideTo == null) return;
            target = Vector3.Lerp(target, glideTo.Value, 1 - Mathf.Exp(-8 * Time.unscaledDeltaTime));
            if ((target - glideTo.Value).sqrMagnitude < 0.01f) glideTo = null;
        }

        void Pan(float right, float forward)
        {
            var rot = Quaternion.Euler(0, yaw, 0);
            target += rot * new Vector3(right, 0, forward);
        }

        /// <summary>Place the camera for the current target, yaw, pitch and distance.</summary>
        public void Apply()
        {
            var rot = Quaternion.Euler(pitch, yaw, 0);
            transform.position = target - rot * Vector3.forward * distance;
            transform.rotation = rot;
        }
    }
}
