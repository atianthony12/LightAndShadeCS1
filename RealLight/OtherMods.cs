using System;
using ColossalFramework;
using ColossalFramework.Plugins;

namespace RealLight
{
    /// <summary>
    /// The other lighting mods, by assembly name as Render It!'s own compatibility test spells them
    /// (IL, 2026-10-01): "renderit", "thememixer", "lightingrebalance" (Relight), "daylightclassic",
    /// "volumetricclouds"; and "lumina".
    /// </summary>
    public static class OtherMods
    {
        /// <summary>"on", "installed, off", "absent", or "?" when the plugin list cannot be read.</summary>
        public static string State(string assembly)
        {
            try
            {
                foreach (PluginManager.PluginInfo plugin in Singleton<PluginManager>.instance.GetPluginsInfo())
                {
                    foreach (System.Reflection.Assembly a in plugin.GetAssemblies())
                    {
                        if (a.GetName().Name.ToLowerInvariant() == assembly)
                            return plugin.isEnabled ? "on" : "installed, off";
                    }
                }

                return "absent";
            }
            catch (Exception)
            {
                return "?";
            }
        }

        /// <summary>Installed and enabled.</summary>
        public static bool IsOn(string assembly)
        {
            return State(assembly) == "on";
        }

        /// <summary>The enabled mod's assembly of this name (lower case), or null.</summary>
        public static System.Reflection.Assembly Find(string assembly)
        {
            try
            {
                foreach (PluginManager.PluginInfo plugin in Singleton<PluginManager>.instance.GetPluginsInfo())
                {
                    if (!plugin.isEnabled)
                        continue;

                    foreach (System.Reflection.Assembly a in plugin.GetAssemblies())
                    {
                        if (a.GetName().Name.ToLowerInvariant() == assembly)
                            return a;
                    }
                }
            }
            catch (Exception)
            {
                // No plugin list: as if absent.
            }

            return null;
        }

        /// <summary>Render It! installed and enabled.</summary>
        public static bool RenderIt()
        {
            return IsOn("renderit");
        }

        private static bool _renderItOn, _luminaOn;
        private static float _renderItAt = float.NegativeInfinity, _luminaAt = float.NegativeInfinity;

        /// <summary>Lumina installed and enabled, looked up at most every 5 s (as <see cref="RenderItOn"/>).</summary>
        public static bool LuminaOn
        {
            get
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now - _luminaAt >= 5f || now < _luminaAt)
                {
                    _luminaAt = now;
                    _luminaOn = IsOn(Lighting.LuminaHold.Assembly);
                }

                return _luminaOn;
            }
        }

        /// <summary>
        /// <see cref="RenderIt"/>, looked up at most every 5 s (the plugin list is long: the light reads
        /// this every frame, the panel on every refresh).
        /// </summary>
        public static bool RenderItOn
        {
            get
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now - _renderItAt >= 5f || now < _renderItAt)
                {
                    _renderItAt = now;
                    _renderItOn = RenderIt();
                }

                return _renderItOn;
            }
        }

        /// <summary>
        /// Render It! applies its active profile again, whole, on its next Update (its ModManager.Update
        /// applies everything only while ProfileManager.IsActiveProfileUpdated, IL 2026-10-22: what its
        /// own panel sets). What was done, in words for the log; null without Render It!.
        /// </summary>
        public static string ReapplyRenderIt()
        {
            System.Reflection.Assembly renderIt = Find("renderit");
            if (renderIt == null)
                return null;

            try
            {
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                Type profiles = renderIt.GetType("RenderIt.Managers.ProfileManager");
                System.Reflection.PropertyInfo instance = profiles != null ? profiles.GetProperty("Instance", any | System.Reflection.BindingFlags.Static) : null;
                System.Reflection.PropertyInfo updated = profiles != null ? profiles.GetProperty("IsActiveProfileUpdated", any | System.Reflection.BindingFlags.Instance) : null;
                object manager = instance != null ? instance.GetValue(null, null) : null;
                if (manager == null || updated == null || !updated.CanWrite)
                    return "Render It!'s profiles not found in this version of it -- its values stand as given back";

                updated.SetValue(manager, true, null);
                return "Render It! applies its active profile again";
            }
            catch (Exception e)
            {
                return "Render It!'s profile could not be applied again (" + e.Message + ") -- its values stand as given back";
            }
        }
    }
}
