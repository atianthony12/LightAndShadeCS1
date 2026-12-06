using System.Collections.Generic;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The size the game's camera renders at, taken where it is true: in that camera's own onPreCull
    /// (pixelWidth / pixelHeight there are its target's). Under Dynamic Resolution and Lumina the target is
    /// the screen x a factor (smaller, or larger for SSAA), set only for the render: on the tick (Update,
    /// LateUpdate) the camera reports the screen's size. With both mods on it renders twice a frame, at two
    /// sizes. Probed in the Unity 5.6 editor (Editor/DrCameraProbe.cs, tools\test-dr-camera.ps1, 2026-12-02):
    /// a buffer swapped in onPreCull runs in that render, and a texture an attached buffer writes can be
    /// resized there (Release, size, Create) and is written at its new size in that render.
    /// </summary>
    public static class RenderSize
    {
        /// <summary>Distinct sizes logged a pass, then silence (two renders a frame at two sizes must not log every frame).</summary>
        public const int MostLogged = 8;

        private static readonly Dictionary<string, HashSet<long>> Logged = new Dictionary<string, HashSet<long>>();

        /// <summary>
        /// The texture at this size, in place: an attached command buffer that names it keeps writing it.
        /// True when it changed.
        /// </summary>
        public static bool Fit(RenderTexture texture, int width, int height)
        {
            if (texture == null)
                return false;
            width = Mathf.Max(1, width);
            height = Mathf.Max(1, height);
            if (texture.width == width && texture.height == height)
                return false;

            Performance.StutterProbe.Note(Performance.StutterProbe.Ev.Resize);
            texture.Release();
            texture.width = width;
            texture.height = height;
            texture.Create();
            return true;
        }

        /// <summary>
        /// One log line the first time a pass follows the render to a size it has not had (at most
        /// <see cref="MostLogged"/> a pass): what the author's Dynamic Resolution run is read by.
        /// </summary>
        public static void Note(string pass, Camera camera, int width, int height)
        {
            HashSet<long> seen;
            if (!Logged.TryGetValue(pass, out seen))
            {
                seen = new HashSet<long>();
                Logged[pass] = seen;
            }

            long key = ((long)width << 32) | (uint)height;
            if (seen.Count >= MostLogged || !seen.Add(key))
                return;

            string screen = Screen.width + " x " + Screen.height;
            Log.Msg("render size: " + pass + " follows '" + (camera != null ? camera.name : "none") + "' at " + width + " x " + height +
                    (width == Screen.width && height == Screen.height ? " (the screen's)" : " (the screen is " + screen + ": Dynamic Resolution / Lumina, or a resized window)") +
                    (seen.Count == MostLogged ? "; further sizes not logged" : ""));
        }

        /// <summary>The city is gone: the next one logs its sizes again.</summary>
        public static void Forget()
        {
            Logged.Clear();
        }
    }
}
