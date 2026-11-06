using System;
using System.Collections;
using System.Threading;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// A check of a built player: with `-wareflowSmoke -wareflowShot picture.png` on its command line the game starts a
    /// new game (never touching the saves, see GameRunner), runs on for a few seconds of real time, writes what is on
    /// screen to the picture and quits: with exit code 0 when the picture was written and nothing logged an error or an
    /// exception from the start, 1 otherwise. It always quits, the picture written or not. Without -wareflowShot nothing
    /// here runs.
    /// </summary>
    public sealed class SmokeShot : MonoBehaviour
    {
        string path;
        public float seconds = 10;
        /// <summary>However the run goes, it quits this many seconds of real time after the picture was due.</summary>
        const float GIVE_UP_AFTER = 60;
        float startedAt;
        bool quitting;

        /// <summary>Errors, exceptions and failed assertions logged since the game started (any thread).</summary>
        static int errors;

        public static string ShotArg()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-wareflowShot") return args[i + 1];
            return null;
        }

        // (UNITY_5_3_OR_NEWER, as in WindowState: a plain .NET compile of these sources has no scripting module for the attribute)
        /// <summary>A check counts the errors from before the first scene loads, not only from when this starts.</summary>
#if UNITY_5_3_OR_NEWER
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#endif
        static void Listen()
        {
            errors = 0;
            Application.logMessageReceivedThreaded -= Heard;
            if (ShotArg() != null) Application.logMessageReceivedThreaded += Heard;
        }

        static void Heard(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) Interlocked.Increment(ref errors);
        }

        void Start()
        {
            path = ShotArg();
            if (string.IsNullOrEmpty(path))
            {
                enabled = false;
                return;
            }
            startedAt = Time.realtimeSinceStartup;
            StartCoroutine(Run());
        }

        void Update()
        {
            // a frame that never ends (no graphics device, say) would leave the coroutine waiting for ever
            if (!quitting && Time.realtimeSinceStartup - startedAt > seconds + GIVE_UP_AFTER)
            {
                Debug.LogError($"WareFlow smoke: no picture after {seconds + GIVE_UP_AFTER} s; quitting.");
                Quit(false);
            }
        }

        IEnumerator Run()
        {
            yield return new WaitForSecondsRealtime(seconds);
            yield return new WaitForEndOfFrame();
            bool written = false;
            Texture2D tex = null;
            try
            {
                // what is on screen at the end of the frame, HUD and all (read from the back buffer)
                tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                tex.Apply();
                System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
                written = true;
                Debug.Log($"WareFlow smoke: {path} ({tex.width}×{tex.height}) after {seconds} s; frame time {Time.smoothDeltaTime * 1000:0.0} ms.");
            }
            catch (Exception e)
            {
                Debug.LogError($"WareFlow smoke: the picture could not be written to {path} ({e.Message}).");
            }
            finally
            {
                if (tex != null) Destroy(tex);
            }
            Quit(written);
        }

        void Quit(bool written)
        {
            quitting = true;
            int logged = Volatile.Read(ref errors);
            int code = written && logged == 0 ? 0 : 1;
            Debug.Log($"WareFlow smoke: {(written ? "picture written" : "no picture")}, {logged} error{(logged == 1 ? "" : "s")} logged; exit code {code}.");
            Application.Quit(code);
        }
    }
}
