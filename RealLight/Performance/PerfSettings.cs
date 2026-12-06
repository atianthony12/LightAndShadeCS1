namespace RealLight.Performance
{
    /// <summary>
    /// What the performance features read: their six switches (Light and Shade's own settings, the
    /// Performance tab's rows, in LightAndShade.xml) and the numbers behind them, which have no row.
    /// </summary>
    /// <remarks>
    /// The features write <see cref="Values"/> and call <see cref="Save"/> when they switch, as they
    /// always have; Save hands the switches to Light and Shade's settings. The tab's rows go the other
    /// way through <see cref="PerfController"/>, which switches a feature whose row says otherwise.
    /// </remarks>
    public static class PerfSettings
    {
        /// <summary>The features' own panel is gone: what it showed while open is never asked for.</summary>
        public static readonly bool PanelOpen = false;

        public static Data Values { get; private set; }

        private static bool _initialised;

        /// <summary>The values. The numbers are the ones the author ran (2026-11-22).</summary>
        public class Data
        {
            /// <summary>The live numbers in the log every 10 s while the panel is open (it never is).</summary>
            public bool LogLive = true;

            /// <summary>Near props drawn 16 to a call (PropBatcher).</summary>
            public bool BatchProps = Settings.Defaults.BatchProps;

            /// <summary>The batch meshes' memory (graphics memory: they keep no copy in RAM), in MB; the kinds used longest ago go first.</summary>
            public int BatchMemoryMB = 256;

            /// <summary>Near trees drawn with GPU instancing (TreeInstancer).</summary>
            public bool InstanceTrees = Settings.Defaults.InstanceTrees;

            /// <summary>Near props on the graphics card, one draw a kind (PropInstancer).</summary>
            public bool InstanceProps = Settings.Defaults.InstanceProps;

            /// <summary>The shadow budget (ShadowBudget).</summary>
            public bool ShadowControl = Settings.Defaults.ShadowBudget;

            /// <summary>With the budget on: props smaller than this across (m) cast no shadow.</summary>
            public float PropShadowMinSize = 2f;

            /// <summary>With the budget on: no prop farther than this from the camera (m) casts one.</summary>
            public float PropShadowMetres = 150f;

            /// <summary>With the budget on: no instanced near tree farther than this (m) casts one.</summary>
            public float TreeShadowMetres = 400f;

            /// <summary>With the budget on: the sun's shadow cascades (0 = the player's own).</summary>
            public int ShadowCascades = 2;

            /// <summary>The free trees' loop on worker threads (TreeLoop).</summary>
            public bool TreeLoop = Settings.Defaults.TreeLoop;

            /// <summary>The free trees chosen and drawn by the GPU (GpuTrees).</summary>
            public bool GpuTrees = Settings.Defaults.GpuTrees;

            /// <summary>Intersection Marking Tool's markings drawn past the game's 1000 m road distance (ImtFar).</summary>
            public bool ImtFar = Settings.Defaults.FarMarkings;
        }

        /// <summary>Mod.OnEnabled, after Light and Shade's settings are read: the features take their switches.</summary>
        public static void Init()
        {
            if (_initialised)
                return;

            _initialised = true;
            Values = new Data
            {
                BatchProps = Read(Settings.BatchProps, Settings.Defaults.BatchProps),
                InstanceTrees = Read(Settings.InstanceTrees, Settings.Defaults.InstanceTrees),
                InstanceProps = Read(Settings.InstanceProps, Settings.Defaults.InstanceProps),
                ShadowControl = Read(Settings.ShadowBudget, Settings.Defaults.ShadowBudget),
                TreeLoop = Read(Settings.TreeLoop, Settings.Defaults.TreeLoop),
                GpuTrees = Read(Settings.GpuTrees, Settings.Defaults.GpuTrees),
                ImtFar = Read(Settings.FarMarkings, Settings.Defaults.FarMarkings),
            };

            PropBatcher.Restore(Values.BatchProps);
            TreeInstancer.Restore(Values.InstanceTrees);
            PropInstancer.Restore(Values.InstanceProps);
            ShadowBudget.Restore(Values.ShadowControl);
            TreeLoop.Restore(Values.TreeLoop);
            GpuTrees.Restore(Values.GpuTrees);
            ImtFar.Restore(Values.ImtFar);

            Log.Msg("performance: tree instancing " + OnOff(Values.InstanceTrees) + ", props on the graphics card " + OnOff(Values.InstanceProps) +
                    ", shadow budget " + OnOff(Values.ShadowControl) + " (props under " + Values.PropShadowMinSize + " m or beyond " +
                    Values.PropShadowMetres + " m, trees beyond " + Values.TreeShadowMetres + " m, " + Values.ShadowCascades + " cascades)" +
                    ", tree loop " + OnOff(Values.TreeLoop) +
                    ", GPU trees " + OnOff(Values.GpuTrees) +
                    ", far IMT markings " + OnOff(Values.ImtFar) +
                    ", prop batching " + OnOff(Values.BatchProps) + " (" + Values.BatchMemoryMB + " MB)");
        }

        /// <summary>A feature switched: its switch goes to Light and Shade's settings (written to LightAndShade.xml by its saver).</summary>
        public static void Save()
        {
            if (Values == null)
                return;

            Write(Settings.BatchProps, Values.BatchProps);
            Write(Settings.InstanceTrees, Values.InstanceTrees);
            Write(Settings.InstanceProps, Values.InstanceProps);
            Write(Settings.ShadowBudget, Values.ShadowControl);
            Write(Settings.TreeLoop, Values.TreeLoop);
            Write(Settings.GpuTrees, Values.GpuTrees);
            Write(Settings.FarMarkings, Values.ImtFar);
        }

        private static bool Read(BoolSetting setting, bool fallback)
        {
            return setting != null ? setting.value : fallback;
        }

        private static void Write(BoolSetting setting, bool value)
        {
            if (setting != null)
                setting.value = value;
        }

        private static string OnOff(bool on)
        {
            return on ? "ON" : "off";
        }
    }
}
