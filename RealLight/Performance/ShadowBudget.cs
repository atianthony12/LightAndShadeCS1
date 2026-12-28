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
    /// <item>the sun's shadows use <see cref="PerfSettings.Data.ShadowCascades"/> cascades at most (QualitySettings;
    /// the player's own count comes back when this is switched off or the city goes). The row Shadow cascades does only
    /// this (2026-12-28).</item>
    /// </list>
    /// Everything still receives shadows; buildings, roads and the rest still cast theirs. Alt+F9 or
    /// the panel's button switch it, each switch logging the last window (the A/B).
    /// </summary>
    public static class ShadowBudget
    {
        public static bool Enabled { get; private set; }

        public static bool Allowed;

        /// <summary>The player's own count while ours is in (-1: not), and the count written.</summary>
        private static int _savedCascades = -1;
        private static int _writtenCascades;

        /// <summary>The camera's position this render loop (RenderLoop's prefix): what the distances are from.</summary>
        public static Vector3 CameraPosition;

        public static void Restore(bool on)
        {
            Enabled = on;
        }

        public static void SetEnabled(bool on, string why)
        {
            if (on == Enabled)
                return;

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
                int now = QualitySettings.shadowCascades;
                // Changed since we wrote it (the game's own shadow option): that is the player's own count now.
                int own = _savedCascades >= 0 && now == _writtenCascades ? _savedCascades : now;
                int want = Allowed ? Cascades(own, Enabled ? PerfSettings.Values.ShadowCascades : 0, Settings.ShadowCascades != null ? Settings.ShadowCascades.value : 0) : own;
                if (want != own)
                {
                    _savedCascades = own;
                    _writtenCascades = want;
                }
                else
                {
                    _savedCascades = -1;
                }

                if (want != now)
                {
                    QualitySettings.shadowCascades = want;
                    Log.Msg("shadows: " + want + " cascades, were " + now + (want != own ? " (the player's own: " + own + ")" : ", the player's own"));
                }
            }
            catch (Exception e)
            {
                Log.Warn("shadows: the cascades could not be set: " + e.Message);
            }
        }

        /// <summary>
        /// The cascades to draw: the player's own count, or fewer. <paramref name="budget"/> is this feature's (0 when off),
        /// <paramref name="choice"/> the Performance tab's Shadow cascades row (0 = Game default). Never more than their own.
        /// </summary>
        public static int Cascades(int own, int budget, int choice)
        {
            int count = own;
            if (budget > 0)
                count = Math.Min(count, budget);
            if (choice > 0)
                count = Math.Min(count, choice);
            return count;
        }

        /// <summary>The city has gone or the controller with it: the player's cascades back.</summary>
        public static void Release()
        {
            Allowed = false;
            Apply();
        }

        /// <summary>RenderLoop's prefix: where the camera is this frame.</summary>
        public static void BeginLoop()
        {
            if (!Enabled)
                return;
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

            return size >= PerfSettings.Values.PropShadowMinSize &&
                   (position - CameraPosition).sqrMagnitude <= PerfSettings.Values.PropShadowMetres * PerfSettings.Values.PropShadowMetres;
        }

        /// <summary>Does a near tree here cast a shadow? Always yes while the budget is off.</summary>
        public static bool TreeCasts(Vector3 position)
        {
            if (!Enabled || !Allowed)
                return true;

            return (position - CameraPosition).sqrMagnitude <= PerfSettings.Values.TreeShadowMetres * PerfSettings.Values.TreeShadowMetres;
        }
    }
}
