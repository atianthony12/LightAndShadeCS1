using ICities;
using RealLight.UI;

namespace RealLight
{
    public class Mod : IUserMod
    {
        /// <summary>
        /// The mod's name wherever a player reads it: the mods list, the options page, the
        /// panel's title, dialog titles, the log's first line. Renamed from "Real Light" 2026-12-05: the DLL,
        /// the settings file and the log are "LightAndShade"; the namespace, the button IDs, the shaders' and
        /// the buffers' names stay "RealLight" (Volumetric Explosions, Real Glass and Light Maker find it by them).
        /// </summary>
        public const string DisplayName = "Light and Shade";

        /// <summary>
        /// The release a player has: raised once per Workshop upload, with its own section in
        /// CHANGELOG.md. Also the first three parts of the assembly version
        /// (Properties/AssemblyInfo.cs). Nothing is released yet.
        /// </summary>
        public const string Version = "0.1.2";

        /// <summary>The mods list's name: with the alpha's tag while it lasts (UI/Alpha.cs).</summary>
        public string Name => DisplayName + " " + Version + (UI.Alpha.On ? " [" + UI.Alpha.Tag + "]" : "");
        public string Description => Localization.Get("Mod.Description");

        /// <summary>Called by the game via reflection when the mod is enabled.</summary>
        public void OnEnabled()
        {
            Log.Start();
            Log.Msg("Mod enabled. Log file: " + Log.Path);

            // Reads LightAndShade.xml and starts the saver that writes changes back and picks up
            // edits made to the file by hand.
            Settings.Init();
            SettingsXml.StartSaver(); // again after a disable/enable, when Init has nothing left to do

            // The Performance tab's features: their switches, the load timeline's clock and the
            // memory sampler (a thread, once a second) start here, before any city loads.
            Performance.PerfSettings.Init();
            Performance.LoadTimeline.ModEnabled();
            StartAllocProbe();

            Patcher.EnsureHarmony();
            Patcher.PatchOnReady();

            // Their own Harmony ID, apart from the light's: one failing leaves the other.
            Performance.PerfPatcher.PatchOnReady();
        }

        /// <summary>Called by the game via reflection when the mod is disabled.</summary>
        public void OnDisabled()
        {
            Patcher.Unpatch();

            // Unpatch names Harmony's types, which the JIT cannot find without the Harmony mod --
            // only called once patched, and caught.
            try
            {
                if (Performance.PerfPatcher.IsPatched)
                    Performance.PerfPatcher.Unpatch();
            }
            catch (System.Exception e)
            {
                Log.Error("Removing the performance patches threw.", e);
            }

            Performance.MemorySampler.Stop();
            Performance.AllocProbe.Follow(false, "the mod disabled", Log.Msg);
            SettingsXml.Shutdown();
        }

        /// <summary>
        /// The allocation probe (Performance/AllocProbe.cs), armed HERE when its row is on: the JIT gives code compiled
        /// before arming an allocator that never reports, so the earlier, the more it sees (a city's code compiles at
        /// the load). Its lines go to the log file only.
        /// </summary>
        private static void StartAllocProbe()
        {
            try
            {
                uint main = Performance.StutterNative.Available ? Performance.StutterNative.ThreadId() : 0;
                Performance.AllocProbe.Output = Log.Quiet;
                Performance.AllocProbe.ThreadRole = id =>
                    id == main ? "MAIN" :
                    id == Performance.StutterProbe.SimThreadId ? "SIMULATION" :
                    id == Performance.StackSampler.OwnThreadId ? "the hitch sampler" : null;
                if (Settings.AllocProbe != null && Settings.AllocProbe.value)
                    Performance.AllocProbe.Follow(true, "at the mod's start", Log.Msg);
            }
            catch (System.Exception e)
            {
                Log.Error("The allocation probe did not start.", e);
            }
        }

        /// <summary>
        /// The options page: the mod itself (language, keys, button, diagnostics, reset); every
        /// setting of the light is in the in-game panel (F10), where it can be judged against the
        /// city.
        /// </summary>
        public void OnSettingsUI(UIHelperBase helper)
        {
            OptionsUI.Build(helper);
        }
    }
}
