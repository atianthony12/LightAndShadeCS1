using RealLight.Lighting;

namespace RealLight.UI
{
    /// <summary>
    /// The Quality row's presets (Presets tab): High is every feature as the author plays it, the
    /// shade by pixel at half size; Low without the features that cost the most for the least of the
    /// look. Picking one sets the rows below; changing any of them by hand shows Custom
    /// (<see cref="Sync"/>, after every change in either UI).
    /// </summary>
    /// <remarks>
    /// From the benchmark of 2026-10-26 (Benchmark.cs; the author's city at 4K, an RTX 5070 Ti, 30.0
    /// ms with every feature): Light and Shade 6.0 ms in all, the shade by pixel 5.4 of it (the sky hidden
    /// off the screen 1.8 inside that), every other feature 0-0.9 ms there -- but on a slower graphics
    /// card each costs more, and the game's own 24 ms frame hid them behind it.
    /// 2026-11-15 (the author: High "takes a huge toll on performance ... there isn't a lot of
    /// difference" from Medium): the full-size High went and Medium (the shade by pixel at half size,
    /// a quarter of its cost) took its name; Full is still on its row (Custom). High also turns on real
    /// materials and materials by pixel, as the author plays. Low drops what is spent per pixel on
    /// detail (the shade by pixel, contact shadows, the city's shadows past their distance and its
    /// light shafts, glare, both kinds of materials) and keeps what makes the light Light and Shade's: the
    /// sun, the shade by direction, the sky, the haze, the tone and the picture.
    /// </remarks>
    public static class Presets
    {
        private sealed class Entry
        {
            public BoolSetting Bool;
            public IntSetting Int;

            // Low, High (the order of Levels).
            public int[] Values;
        }

        /// <summary>The presets, cheapest first; each entry's values in this order.</summary>
        private static readonly int[] Levels = { Settings.PresetLow, Settings.PresetHigh };

        private static Entry[] _entries;

        private static Entry[] Entries
        {
            get
            {
                if (_entries == null)
                {
                    _entries = new[]
                    {
                        Switch(Settings.ShadeByPixel, false, true),
                        new Entry { Int = Settings.ShadeByPixelSize, Values = new[] { Settings.PixelSizeHalf, Settings.PixelSizeHalf } },
                        Switch(Settings.ContactShadows, false, true),
                        Switch(Settings.LampShadows, false, true),
                        Switch(Settings.CityShadows, false, true),
                        Switch(Settings.CityShafts, false, true),
                        Switch(Settings.Glare, false, true),
                        Switch(Settings.Materials, false, true),
                        Switch(Settings.MaterialsByPixel, false, true),
                    };
                }

                return _entries;
            }
        }

        private static Entry Switch(BoolSetting setting, bool low, bool high)
        {
            return new Entry { Bool = setting, Values = new[] { low ? 1 : 0, high ? 1 : 0 } };
        }

        private static int IndexOf(int preset)
        {
            for (int i = 0; i < Levels.Length; i++)
            {
                if (Levels[i] == preset)
                    return i;
            }

            return -1;
        }

        /// <summary>
        /// The tier most covered rows match (the first on a tie), never Custom: PerformanceBase for a settings file written
        /// before it was remembered (no PerformanceBase line, 2026-12-02; SettingsXml's load).
        /// </summary>
        public static int Closest()
        {
            int best = 0, bestCount = -1;
            for (int i = 0; i < Levels.Length; i++)
            {
                int count = 0;
                foreach (Entry e in Entries)
                {
                    if (Value(e) == e.Values[i])
                        count++;
                }

                // >=: a tie goes to the later tier, High (the default).
                if (count >= bestCount)
                {
                    best = i;
                    bestCount = count;
                }
            }

            return Levels[best];
        }

        /// <summary>The preset every covered row matches, else Custom.</summary>
        public static int Current()
        {
            for (int i = 0; i < Levels.Length; i++)
            {
                bool all = true;
                foreach (Entry e in Entries)
                {
                    if (Value(e) != e.Values[i])
                    {
                        all = false;
                        break;
                    }
                }

                if (all)
                    return Levels[i];
            }

            return Settings.PresetCustom;
        }

        /// <summary>The Quality row shows what the rows now are (no row is changed).</summary>
        public static void Sync()
        {
            if (Settings.Performance == null)
                return;

            int now = Current();
            if (Settings.Performance.value != now)
                Settings.Performance.value = now;

            KeepBase(now);
        }

        /// <summary>A tier (not Custom) is remembered as the one the reset icons put back (Settings.PerformanceBase).</summary>
        private static void KeepBase(int preset)
        {
            if (Settings.PerformanceBase != null && IndexOf(preset) >= 0 && Settings.PerformanceBase.value != preset)
            {
                Settings.PerformanceBase.value = preset;
                Log.Msg("setting: the reset icons now put back the " + Name(preset) + " quality tier's switches");
            }
        }

        /// <summary>
        /// The value a row's reset icon puts back for a switch or a choice: the remembered tier's
        /// (Settings.PerformanceBase; High when it holds none this version knows), when that tier covers the row.
        /// </summary>
        public static bool ResetTarget(BoolSetting boolSetting, IntSetting intSetting, out int value)
        {
            value = 0;
            int index = IndexOf(Settings.PerformanceBase != null ? Settings.PerformanceBase.value : Settings.PresetHigh);
            if (index < 0)
                index = IndexOf(Settings.PresetHigh);

            foreach (Entry e in Entries)
            {
                if ((boolSetting != null && e.Bool == boolSetting) || (intSetting != null && e.Int == intSetting))
                {
                    value = e.Values[index];
                    return true;
                }
            }

            return false;
        }

        /// <summary>The Quality row's hook: the preset's values into its rows, each row's own hook after.</summary>
        public static void Apply()
        {
            int preset = Settings.Performance == null ? Settings.PresetCustom : Settings.Performance.value;
            int index = IndexOf(preset);
            if (index < 0)
            {
                // Custom is what the rows are; picking it changes nothing.
                Sync();
                return;
            }

            foreach (Entry e in Entries)
            {
                int want = e.Values[index];
                if (Value(e) == want)
                    continue;

                if (e.Bool != null)
                    e.Bool.value = want != 0;
                else
                    e.Int.value = want;

                foreach (Row row in SettingsCatalog.Rows)
                {
                    if ((e.Bool != null && row.Bool == e.Bool) || (e.Int != null && row.Int == e.Int))
                    {
                        if (row.AfterChange != null)
                            row.AfterChange();
                        break;
                    }
                }
            }

            Log.Msg("setting: quality preset = " + Name(preset));
            KeepBase(preset);
            LightController.SettingsChanged();
        }

        public static string Name(int preset)
        {
            switch (preset)
            {
                case Settings.PresetLow: return "Low";
                case Settings.PresetHigh: return "High";
                default: return "Custom";
            }
        }

        private static int Value(Entry e)
        {
            if (e.Bool != null)
                return e.Bool.value ? 1 : 0;

            return e.Int != null ? e.Int.value : 0;
        }
    }
}
