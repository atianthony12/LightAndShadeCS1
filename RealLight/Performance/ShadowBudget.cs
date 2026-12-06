using System;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// The shadows' cost cut where it shows least (2026-10-31; the culprit test measured shadows at
    /// -34 to -44 ms in the author's dense views). Every shadow caster is drawn again into each shadow
    /// cascade it reaches; with this on:
    /// <list type="bullet">
    /// <item>small props (smaller than <see cref="PerfSettings.Data.PropShadowMinSize"/> across) cast none,
    /// and no prop beyond <see cref="PerfSettings.Data.PropShadowMetres"/> does (PropBatcher's draws: its
    /// batches and the props it leaves to the game's call alike);</item>
    /// <item>no near tree beyond <see cref="PerfSettings.Data.TreeShadowMetres"/> casts one (TreeInstancer's
    /// draws, so only while tree instancing is on);</item>
    /// <item>the sun's shadows use <see cref="PerfSettings.Data.ShadowCascades"/> cascades (QualitySettings;
    /// the player's own count comes back when this is switched off or the city goes).</item>
    /// </list>
    /// Everything still receives shadows; buildings, roads and the rest still cast theirs. Alt+F9 or
    /// the panel's button switch it, each switch logging the last window (the A/B).
    /// </summary>
    public static class ShadowBudget
    {
        public static bool Enabled { get; private set; }

        public static bool Allowed;

        private static int _savedCascades = -1;

        /// <summary>The camera's position this render loop (RenderProbe's prefix): what the distances are from.</summary>
        public static Vector3 CameraPosition;

        // Counted per frame by the draws, summed per window by Report.
        public static long PropsCast, PropsNot, TreesCast, TreesNot;

        public static void Restore(bool on)
        {
            Enabled = on;
        }

        public static void SetEnabled(bool on, string why)
        {
            if (on == Enabled)
                return;

            Snapshot last = FrameRecorder.Latest;
            if (last != null)
                Log.Msg("shadows: before switching " + (on ? "ON" : "OFF") + ", " + TreeInstancer.Describe(last) + " | " + TakeCounts());

            Enabled = on;
            Apply();
            Log.Msg("shadows: budget " + (on ? "ON" : "OFF") + " (" + why + "): props under " + PerfSettings.Values.PropShadowMinSize.ToString("F1") + " m or beyond " +
                    PerfSettings.Values.PropShadowMetres.ToString("F0") + " m and trees beyond " + PerfSettings.Values.TreeShadowMetres.ToString("F0") +
                    " m cast none (trees only while instanced), " + PerfSettings.Values.ShadowCascades + " cascades; now " + QualitySettings.shadowCascades +
                    " cascades, shadow distance " + QualitySettings.shadowDistance.ToString("F0") + " m");
            PerfSettings.Values.ShadowControl = on;
            PerfSettings.Save();
        }

        /// <summary>The cascades as the switch says (also when a city loads with it on).</summary>
        public static void Apply()
        {
            try
            {
                bool want = Enabled && Allowed && PerfSettings.Values.ShadowCascades > 0;
                if (want)
                {
                    if (_savedCascades < 0)
                        _savedCascades = QualitySettings.shadowCascades;
                    QualitySettings.shadowCascades = PerfSettings.Values.ShadowCascades;
                }
                else if (_savedCascades >= 0)
                {
                    QualitySettings.shadowCascades = _savedCascades;
                    _savedCascades = -1;
                }
            }
            catch (Exception e)
            {
                Log.Warn("shadows: the cascades could not be set: " + e.Message);
            }
        }

        /// <summary>The city has gone or the controller with it: the player's cascades back.</summary>
        public static void Release()
        {
            Allowed = false;
            Apply();
        }

        /// <summary>RenderProbe's prefix: where the camera is this frame.</summary>
        public static void BeginLoop()
        {
            if (!Enabled)
                return;
            _frames++;
            try
            {
                RenderManager.CameraInfo info = Singleton<RenderManager>.instance.CurrentCameraInfo;
                if (info != null)
                    CameraPosition = info.m_position;
            }
            catch (Exception)
            {
            }
        }

        /// <summary>Does a prop of this kind, here, cast a shadow? Always yes while the budget is off.</summary>
        public static bool PropCasts(float size, Vector3 position)
        {
            if (!Enabled || !Allowed)
                return true;

            bool casts = size >= PerfSettings.Values.PropShadowMinSize &&
                         (position - CameraPosition).sqrMagnitude <= PerfSettings.Values.PropShadowMetres * PerfSettings.Values.PropShadowMetres;
            if (casts)
                PropsCast++;
            else
                PropsNot++;
            return casts;
        }

        /// <summary>Does a near tree here cast a shadow? Always yes while the budget is off.</summary>
        public static bool TreeCasts(Vector3 position)
        {
            if (!Enabled || !Allowed)
                return true;

            bool casts = (position - CameraPosition).sqrMagnitude <= PerfSettings.Values.TreeShadowMetres * PerfSettings.Values.TreeShadowMetres;
            if (casts)
                TreesCast++;
            else
                TreesNot++;
            return casts;
        }

        /// <summary>The counts since the last call, per frame of the last window, in words.</summary>
        public static string TakeCounts()
        {
            if (_frames == 0)
                return "no frame with the budget on yet";
            double frames = _frames;
            string text = "casting / not, a frame (" + _frames + " frames): props " + (PropsCast / frames).ToString("F0") + " / " + (PropsNot / frames).ToString("F0") +
                          ", trees " + (TreesCast / frames).ToString("F0") + " / " + (TreesNot / frames).ToString("F0");
            PropsCast = PropsNot = TreesCast = TreesNot = 0;
            _frames = 0;
            return text;
        }

        private static int _frames;
    }
}
