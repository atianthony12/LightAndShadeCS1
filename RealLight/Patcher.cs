using System;
using System.Reflection;
using CitiesHarmony.API;
using HarmonyLib;
using UnityEngine;

namespace RealLight
{
    /// <summary>
    /// Harmony bootstrap. The CitiesHarmony mod provides the actual Harmony assembly at runtime,
    /// so patching is deferred until it reports ready rather than assumed. Every [HarmonyPatch]
    /// class in this assembly is applied, each on its own so one failure cannot stop the rest.
    /// Today there are two: the postfix on the game's DayNightProperties.Refresh
    /// (Lighting/LightPatches.cs) and the camera zoom's bracket of CameraController.UpdateTransform
    /// (Zoom/CameraZoom.cs).
    /// </summary>
    /// <remarks>
    /// CitiesHarmony's Harmony is 2.0.4, which writes an <c>object[] __args</c> back over every
    /// ref argument after the patch runs (RealFlag found Move It's clicks broken by one): never
    /// take __args in a patch here.
    /// </remarks>
    public static class Patcher
    {
        public const string HarmonyId = "reallight.light";

        private static bool _patched;
        private static string _failed = "";

        /// <summary>At least one patch class applied (so there is something to list and to unpatch).</summary>
        public static bool IsPatched => _patched;

        /// <summary>The patch classes that failed, comma-separated; empty when none did.</summary>
        public static string Failed => _failed;

        public static void PatchOnReady()
        {
            try
            {
                HarmonyHelper.DoOnHarmonyReady(Patch);
            }
            catch (Exception e)
            {
                Log.Error("Could not schedule Harmony patching.", e);
            }
        }

        /// <summary>Prompts the player to subscribe if the Harmony mod is missing.</summary>
        public static void EnsureHarmony()
        {
            try
            {
                if (!HarmonyHelper.IsHarmonyInstalled)
                {
                    Log.Warn("Harmony is NOT installed; the light cannot be applied without it.");
                    HarmonyHelper.EnsureHarmonyInstalled();
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private static void Patch()
        {
            if (_patched)
                return;

            // One class at a time, not PatchAll: PatchAll stops at the first class that throws.
            Harmony harmony;
            Type[] types;
            try
            {
                harmony = new Harmony(HarmonyId);
                types = typeof(Patcher).Assembly.GetTypes();
            }
            catch (Exception e)
            {
                Log.Error("Harmony patching failed; the light will not be applied.", e);
                return;
            }

            int applied = 0;
            _failed = "";
            foreach (Type type in types)
            {
                if (!type.IsDefined(typeof(HarmonyPatch), false))
                    continue;

                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                    applied++;
                }
                catch (Exception e)
                {
                    _failed += (_failed.Length > 0 ? ", " : "") + type.Name;
                    Log.Error("Harmony: " + type.Name + " could not be applied; the light will not be applied.", e);
                }
            }

            _patched = applied > 0;
            Log.Msg("Harmony patches applied (" + HarmonyId + "): " + applied + " classes" +
                    (_failed.Length > 0 ? ", FAILED: " + _failed : "") +
                    ". Harmony installed=" + HarmonyHelper.IsHarmonyInstalled);
        }

        /// <summary>
        /// One line naming every other Harmony ID that patches a method we patch, written with the
        /// system report: Render It! has a postfix of its own inside the method we follow, and a
        /// report must be able to say who else is there.
        /// </summary>
        public static void LogSharedMethods()
        {
            if (!_patched)
                return;

            try
            {
                string ours = "";
                string shared = "";

                foreach (MethodBase method in new Harmony(HarmonyId).GetPatchedMethods())
                {
                    ours += (ours.Length > 0 ? ", " : "") + method.DeclaringType.Name + "." + method.Name;

                    Patches info = Harmony.GetPatchInfo(method);
                    if (info == null)
                        continue;

                    string others = "";
                    foreach (string owner in info.Owners)
                    {
                        if (owner != HarmonyId)
                            others += (others.Length > 0 ? ", " : "") + owner;
                    }

                    if (others.Length > 0)
                        shared += (shared.Length > 0 ? "; " : "") + method.DeclaringType.Name + "." + method.Name + " by " + others;
                }

                Log.Msg("harmony: we patch " + (ours.Length > 0 ? ours : "nothing") +
                        "; other mods patching the same methods: " + (shared.Length > 0 ? shared : "none"));
            }
            catch (Exception e)
            {
                Log.Warn("Could not list other mods' patches: " + e.Message);
            }
        }

        public static void Unpatch()
        {
            if (!_patched)
                return;

            try
            {
                new Harmony(HarmonyId).UnpatchAll(HarmonyId);
                Log.Msg("Harmony patches removed.");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            _patched = false;
            _failed = "";
        }
    }
}
