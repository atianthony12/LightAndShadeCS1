using System.Collections.Generic;
using RealLight.Lighting;

namespace RealLight.UI
{
    /// <summary>
    /// The Quality row's presets (Presets tab): Low, Medium, High and Ultra. High is every feature as the author plays it,
    /// the shade by pixel at half size; Ultra the same with the shade by pixel at full size; Medium without the features
    /// spent per pixel on fine detail; Low without any of them. Picking one sets the rows below; changing any of them by
    /// hand shows Custom (<see cref="Sync"/>, after every change in either UI).
    /// </summary>
    /// <remarks>
    /// From the benchmark of 2026-10-26 (Benchmark.cs; the author's city at 4K, an RTX 5070 Ti, 30.0
    /// ms with every feature): Light and Shade 6.0 ms in all, the shade by pixel 5.4 of it (the sky hidden
    /// off the screen 1.8 inside that), every other feature 0-0.9 ms there -- but on a slower graphics
    /// card each costs more, and the game's own 24 ms frame hid them behind it.
    /// 2026-11-15 (the author: High "takes a huge toll on performance ... there isn't a lot of
    /// difference" from Medium): the full-size High went and Medium (the shade by pixel at half size,
    /// a quarter of its cost) took its name. High also turns on real materials and materials by pixel,
    /// as the author plays.
    /// 2026-12-09, FOUR TIERS (a jump from Low to High was too big for a middling card, and some players have the card for
    /// more than High): each row has the value of the cheapest tier that still wants it.
    ///   Low    -- drops what is spent per pixel on detail (the shade by pixel, contact shadows, every lamp's shadow, the
    ///             city's shadows past their distance and its light shafts, glare, both kinds of materials) and takes the
    ///             textures' anisotropic filtering to 4x; keeps what makes the light Light and Shade's: the sun, the shade by
    ///             direction, the sky, the haze, the tone and the picture.
    ///   Medium -- Low plus the shade by pixel (half size, half the rays since 2026-12-23), contact shadows, the city's shadows, the glare and the materials
    ///             (not by pixel); filtering 8x. Left out: every lamp's shadow, the city's light shafts and the materials
    ///             by pixel, the dearest of the rest by the 10-26 benchmark's order.
    ///   High   -- every feature, the shade by pixel at half size, filtering 16x: every row's default (Natural + High is
    ///             every default).
    ///   Ultra  -- High with the shade by pixel at full size (4x its gather: 5.4 ms at 4K on the 10-26 benchmark).
    /// THE COSTS OF MEDIUM AND ULTRA ARE NOT MEASURED (no benchmark since 2026-10-26): the split follows that benchmark's
    /// order, not a timing of these tiers. Rows left to the player in every tier (no tier sets them): the cascade transition,
    /// the headlights' shadows, screen-space reflections, the far / other / vehicles' / props' materials, the faster gather,
    /// the shadow map's resolution and the Performance tab.
    /// </remarks>
    public static class Presets
    {
        private sealed class Entry
        {
            public BoolSetting Bool;
            public IntSetting Int;

            // Low, Medium, High, Ultra (the order of Levels).
            public int[] Values;
        }

        /// <summary>The presets, cheapest first; each entry's values in this order.</summary>
        private static readonly int[] Levels = { Settings.PresetLow, Settings.PresetMedium, Settings.PresetHigh, Settings.PresetUltra };

        /// <summary>
        /// Which tier wins a tie in <see cref="Closest"/>, first first: High (the default), then the cheaper ones nearest
        /// it; Ultra only when it matches strictly more rows than every other.
        /// </summary>
        private static readonly int[] TiePreference = { Settings.PresetHigh, Settings.PresetMedium, Settings.PresetLow, Settings.PresetUltra };

        private static Entry[] _entries;

        private static Entry[] Entries
        {
            get
            {
                if (_entries == null)
                {
                    _entries = new[]
                    {
                        //                                    Low    Medium High   Ultra
                        Switch(Settings.ShadeByPixel,         false, true,  true,  true),
                        new Entry { Int = Settings.ShadeByPixelSize, Values = new[] { Settings.PixelSizeHalf, Settings.PixelSizeHalf, Settings.PixelSizeHalf, Settings.PixelSizeFull } },
                        // Its slices (2026-12-23; timed in the editor 12-24: 2 to 4 ms less at 4K): Medium cost as much as High by day (the shade by pixel is ~8 of Low's ~10 ms
                        // at 4K, 12-12), so Medium traces half the rays; the noise is the anti-aliasing's to average.
                        new Entry { Int = Settings.ShadeByPixelSlices, Values = new[] { Settings.PixelSlicesLight, Settings.PixelSlicesLight, Settings.PixelSlicesAll, Settings.PixelSlicesAll } },
                        Switch(Settings.ContactShadows,       false, true,  true,  true),
                        Switch(Settings.LampShadows,          false, false, true,  true),
                        Switch(Settings.CityShadows,          false, true,  true,  true),
                        Switch(Settings.CityShafts,           false, false, true,  true),
                        Switch(Settings.Glare,                false, true,  true,  true),
                        Switch(Settings.Materials,            false, true,  true,  true),
                        Switch(Settings.MaterialsByPixel,     false, false, true,  true),
                        // The textures' anisotropic filtering (2026-12-09; Lighting/TextureFiltering.cs): 4x, 8x, 16x, 16x.
                        new Entry { Int = Settings.TextureAniso, Values = new[] { 4, 8, 16, 16 } },
                    };
                }

                return _entries;
            }
        }

        private static Entry Switch(BoolSetting setting, bool low, bool medium, bool high, bool ultra)
        {
            return new Entry { Bool = setting, Values = new[] { low ? 1 : 0, medium ? 1 : 0, high ? 1 : 0, ultra ? 1 : 0 } };
        }

        /// <summary>
        /// Whether the quality tier sets this row. A row the tier sets is never a look's (<see cref="LookPresets.Owns"/>):
        /// Natural + High is every default, and Low never shows the look as Custom.
        /// </summary>
        public static bool Covers(Row row)
        {
            if (row == null)
                return false;

            foreach (Entry e in Entries)
            {
                if ((row.Bool != null && e.Bool == row.Bool) || (row.Int != null && e.Int == row.Int))
                    return true;
            }

            return false;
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
        /// The tier most covered rows match, never Custom: PerformanceBase for a settings file written before it was
        /// remembered (no PerformanceBase line, 2026-12-02; SettingsXml's load). A tie goes by <see cref="PickClosest"/>.
        /// </summary>
        public static int Closest()
        {
            var counts = new int[Levels.Length];
            for (int i = 0; i < Levels.Length; i++)
            {
                foreach (Entry e in Entries)
                {
                    if (Value(e) == e.Values[i])
                        counts[i]++;
                }
            }

            return PickClosest(counts);
        }

        /// <summary>
        /// PURE. The tier with the most matching rows, given each tier's count in the order Low, Medium, High, Ultra; on a
        /// tie High, then Medium, then Low, and Ultra only when it has strictly the most (a file written before Ultra
        /// existed never reads as Ultra by a tie).
        /// </summary>
        public static int PickClosest(IList<int> counts)
        {
            int best = Settings.PresetHigh, bestCount = -1;
            foreach (int preset in TiePreference)
            {
                int index = IndexOf(preset);
                if (counts == null || index >= counts.Count)
                    continue;

                if (counts[index] > bestCount)
                {
                    best = preset;
                    bestCount = counts[index];
                }
            }

            return best;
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

        /// <summary>
        /// PURE. The rows a tier carries that a settings file did not hold, at a load: for each entry (its setting's name,
        /// its value in each tier, in the order Low, Medium, High, Ultra), when <paramref name="tier"/> is a tier this
        /// version knows (not Custom, not the retired 1), an entry ABSENT from the file and that tier's value for it.
        /// 2026-12-09: TextureAniso came after players had picked Low -- a file with Performance Low and no TextureAniso
        /// means Low's 4x, else the player would read Custom for a row they never saw.
        /// </summary>
        public static List<KeyValuePair<string, int>> FromTier(int tier, IList<string> names, IList<int[]> values, ICollection<string> absent)
        {
            var carried = new List<KeyValuePair<string, int>>();
            int index = IndexOf(tier);
            if (index < 0 || absent == null)
                return carried;

            for (int i = 0; i < names.Count; i++)
            {
                if (names[i] != null && absent.Contains(names[i]) && values[i] != null && index < values[i].Length)
                    carried.Add(new KeyValuePair<string, int>(names[i], values[i][index]));
            }

            return carried;
        }

        /// <summary>
        /// At a load of the settings file (SettingsXml, after its values are in): the rows the tier covers that the file did
        /// not hold take the stored tier's values (<see cref="FromTier"/>). Returns the rows set (their hooks are the
        /// caller's), one log line each.
        /// </summary>
        public static List<Row> FillMissingFromTier(ICollection<string> absent)
        {
            var set = new List<Row>();
            int tier = Settings.Performance == null ? Settings.PresetCustom : Settings.Performance.value;
            var names = new List<string>();
            var values = new List<int[]>();
            var byName = new Dictionary<string, Entry>();
            foreach (Entry e in Entries)
            {
                string name = e.Bool != null ? e.Bool.name : e.Int != null ? e.Int.name : null;
                names.Add(name);
                values.Add(e.Values);
                if (name != null)
                    byName[name] = e;
            }

            foreach (KeyValuePair<string, int> c in FromTier(tier, names, values, absent))
            {
                Entry e = byName[c.Key];
                if (Value(e) == c.Value)
                    continue; // already the tier's (a default): nothing to say

                if (e.Bool != null)
                    e.Bool.value = c.Value != 0;
                else
                    e.Int.value = c.Value;

                foreach (Row row in SettingsCatalog.Rows)
                {
                    if ((e.Bool != null && row.Bool == e.Bool) || (e.Int != null && row.Int == e.Int))
                    {
                        set.Add(row);
                        break;
                    }
                }

                Log.Msg("settings: the quality tier " + Name(tier) + " carries " + c.Key + " " + c.Value + " (not in the file: taken from the tier)");
            }

            return set;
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
                case Settings.PresetMedium: return "Medium";
                case Settings.PresetHigh: return "High";
                case Settings.PresetUltra: return "Ultra";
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
