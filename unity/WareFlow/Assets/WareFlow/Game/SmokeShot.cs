using System;
using System.Collections;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// A check of a built player: with `-wareflowSmoke -wareflowShot picture.png` on its command line the game starts a
    /// new game (never touching the saves, see GameRunner), runs on for a few seconds of real time, writes what is on
    /// screen to the picture and quits. Without -wareflowShot nothing here runs.
    /// </summary>
    public sealed class SmokeShot : MonoBehaviour
    {
        string path;
        public float seconds = 10;

        public static string ShotArg()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-wareflowShot") return args[i + 1];
            return null;
        }

        void Start()
        {
            path = ShotArg();
            if (string.IsNullOrEmpty(path))
            {
                enabled = false;
                return;
            }
            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            yield return new WaitForSecondsRealtime(seconds);
            yield return new WaitForEndOfFrame();
            // what is on screen at the end of the frame, HUD and all (read from the back buffer)
            var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            tex.Apply();
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Debug.Log($"WareFlow smoke: {path} ({tex.width}×{tex.height}) after {seconds} s; frame time {Time.smoothDeltaTime * 1000:0.0} ms.");
            Destroy(tex);
            Application.Quit(0);
        }
    }
}
