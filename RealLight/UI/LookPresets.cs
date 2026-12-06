using System.Collections.Generic;
using RealLight.Lighting;
using UnityEngine;

namespace RealLight.UI
{
    /// <summary>
    /// The Look row's presets (Presets tab, beside Quality; the player's own are <see cref="MyPresets"/>):
    /// Natural is the author's look, the defaults; Cinematic moves the same rows -- the sun's strength,
    /// the light in the shade and its blue, the air and its haze -- and its own (the sunset, the sky, the lights).
    /// (2026-11-22, the author kept two looks, Natural and this one -- named Cinematic 2026-11-23 -- and retired Vivid, Soft, the old
    /// Cinematic (3) and Real, their numbers kept and never reused; a file holding one reads as the look its rows match, else
    /// Custom, its values kept: <see cref="FromRetired"/>.)
    /// (The sky's colour and brightness rows went on 2026-11-14: the sky is the model's own in every look.)
    /// Picking one sets them; changing any of them by hand shows Custom (<see cref="Sync"/>, after every
    /// change in either UI). (<see cref="Presets"/>'s pattern, for sliders.)
    /// </summary>
    /// <remarks>
    /// Only rows that change how the light LOOKS, never what it costs or which features run (that is
    /// Quality's), and never the picture's own curve (step 9's picture is fitted, its sliders held).
    ///   Natural   -- the author's (their LightAndShade.xml of 2026-11-15, the defaults): the real shade, no
    ///                haze, clear air, a light tone and definition.
    ///   Cinematic     -- (2026-11-19) a reference city's screenshots as measured (docs\cinematic\reference.md):
    ///                a high-key day with a neutral, light shade and blue far air; the city a silhouette
    ///                at sunset (Dusk and dawn brightness); Cinematic's way with lights (LightStyle, no row) and
    ///                a blue hour after sunset (BlueHour, no row: the violet sky, light and tone from sunset
    ///                to 6 degrees down, gone by 12); its night a dark sky with the city's light neutral
    ///                (2026-11-20: Cinematic's sky, SkyStyle, no row: the twilight sky through a contrast curve,
    ///                the purple light after sunset, a navy night sky; the blue hour's violet floor no longer drawn)
    ///                (Night light colour 50%: the night reference picture, 2026-11-19). LowSun and the visibility left as
    ///                they are (NaN).
    /// Values in each setting's stored units (a percent row as a fraction, km as km); NaN: not that
    /// look's row. The sun's disc, the moon, sharpening and materials are no look's; of the night, every
    /// look puts back the defaults of the violet rows (Night light colour, the night air, Dusk and night tone,
    /// NightSky), which no look sets now.
    /// </remarks>
    public static class LookPresets
    {
        private sealed class Entry
        {
            public FloatSetting Float;

            // Natural, Cinematic; NaN: left as it is.
            public float[] Values;
        }

        private static readonly int[] Looks =
        {
            Settings.LookNatural, Settings.LookCinematic,
        };

        private const float Keep = float.NaN;

        private static Entry[] _entries;

        private static Entry[] Entries
        {
            get
            {
                if (_entries == null)
                {
                    _entries = new[]
                    {
                        //                                    Natural (the defaults)               Cinematic
                        Slider(Settings.ClearSun,      Settings.Defaults.ClearSun,      Cine.ClearSun),
                        Slider(Settings.LowSun,        Settings.Defaults.LowSun,        Keep),
                        Slider(Settings.ShadeFill,     Settings.Defaults.ShadeFill,     Cine.ShadeFill),
                        Slider(Settings.ShadeBlue,     Settings.Defaults.ShadeBlue,     Cine.ShadeBlue),
                        Slider(Settings.Visibility,    Settings.Defaults.Visibility,    Keep),
                        Slider(Settings.AirHaze,       Settings.Defaults.AirHaze,       Cine.AirHaze),
                        Slider(Settings.AirStart,      Settings.Defaults.AirStart,      Cine.AirStart),
                        Slider(Settings.HazeColour,    Settings.Defaults.HazeColour,    0f),
                        Slider(Settings.ToneStrength,  Settings.Defaults.ToneStrength,  Cine.ToneStrength),
                        Slider(Settings.ToneColour,    Settings.Defaults.ToneColour,    Cine.ToneColour),
                        Slider(Settings.Definition,    Settings.Defaults.Definition,    Cine.Definition),
                        Slider(Settings.GlareStrength, Settings.Defaults.GlareStrength, Cine.GlareStrength),
                        // The ground's light and the low sun's shadows: a city's ground (15%), the full
                        // shadow at any height, in every look (Real's, the path tracer's, since 2026-10-29).
                        Same(Settings.GroundBounce,    Settings.Defaults.GroundBounce),
                        Same(Settings.LowSunShadows,   Settings.Defaults.LowSunShadows),
                        // the reference's own rows (2026-11-19): every other look puts back the default, so none
                        // leaves Cinematic's sunset and lights behind it.
                        CinematicOnly(Settings.DuskLight,    Settings.Defaults.DuskLight,    Cine.DuskLight),
                        CinematicOnly(Settings.LightStyle,   Settings.Defaults.LightStyle,   Cine.LightStyle),
                        CinematicOnly(Settings.BlueHour,     Settings.Defaults.BlueHour,     Cine.BlueHour),
                        CinematicOnly(Settings.SkyStyle,     Settings.Defaults.SkyStyle,     Cine.SkyStyle),
                        CinematicOnly(Settings.SunShafts,    Settings.Defaults.SunShafts,    Cine.SunShafts),
                        CinematicOnly(Settings.NightColour,  Settings.Defaults.NightColour,  Cine.NightColour),
                        // The rest of the night, every look at the default -- Cinematic too (see Cine): picking any look
                        // still puts back a violet left by hand or by an older Cinematic.
                        Same(Settings.NightAir,        Settings.Defaults.NightAir),
                        Same(Settings.DuskTone,        Settings.Defaults.DuskTone),
                        Same(Settings.NightSky,        Settings.Defaults.NightSky),
                        // Every street lamp's shadow: every look at the default -- 100% since 2026-11-23 (the author: "it's made a huge
                        // difference at night"; the walk made cheaper and softer that day), so no look turns it off.
                        Same(Settings.StreetLampShadows, Settings.Defaults.StreetLampShadows),
                    };
                }

                return _entries;
            }
        }

        /// <summary>
        /// Cinematic (2026-11-19, docs\cinematic\reference.md: the reference screenshots measured): each
        /// value computed from the pure light and picture code against the pictures' numbers, not set by eye.
        /// </summary>
        private static class Cine
        {
            // The day (sun 55 degrees; a white wall whose sunlit face reads the reference's white building, Y 0.63):
            // sunlit : shaded on screen 2.2 : 1 (the reference 1.57; Natural 13.9 : 1), 3.9 : 1 for a wall whose
            // sunlit face reads Y 0.32 (the reference 2.8; Natural 29.9); a white card in full sun #F4F4F1 (never
            // clipped, -0.15 stops; the reference's brightest tenth #DE..#F3); a 2% surface in shade Y 0.033 (Cinematic's
            // darkest tenth #23..#3C); the shade .35/.33/.32 (the reference .345/.335/.320). The tone, its colour, the
            // definition and the glare stay Natural's: a stronger tone (100%) reached the ratio too but
            // darkened the sky's own pixels by 7-9%.
            public const float ClearSun = 0.5f;
            public const float ShadeFill = 2.4f;
            public const float ShadeBlue = 0.2f;
            public const float ToneStrength = 0.45f;
            public const float ToneColour = 0.45f;
            public const float Definition = 0.6f;
            public const float GlareStrength = 0.04f;

            // The far air: a shaded facade (Y 0.12 near) 1.9 times as bright 4 km away, .25/.29/.46 (Cinematic
            // x2, .286/.323/.392), the visibility left as it is.
            public const float AirHaze = 1.5f;
            public const float AirStart = 0.5f;

            // The sunset: an unlit downtown wall (15%) at sun 0 Y 0.017, level ground 0.059 (Cinematic's city
            // 0.020; Natural's wall 0.032).
            public const float DuskLight = 0.3f;

            // The night (2026-11-19, the author's night reference picture, measured: the sky as dark as ours, Y 0.006 for
            // 0.004; unlit walls at our level or a little under; the unlit city NEUTRAL with a hint of magenta,
            // .36/.26/.38, where ours is warm from the city glow, .44/.34/.22): the night light's colour half way to
            // violet lands on it (.36/.28/.36). The brightness, the night sky (NightSky), the night air and the dusk
            // tone stay Natural's.
            public const float NightColour = 0.5f;

            // The street lamps' pools: NOT a look row (2026-11-22). the reference's pools read near-white (red : blue 55-59 : 41-45,
            // picture 16), but Lamp colour takes the colour out of EVERY lamp on surfaces (Lamps.shader: signs and signals
            // too, which the reference keeps vivid, docs\cinematic\lights.md), and ours were measured on an aerial frame only (a tan apron:
            // its albedo and the light's colour mixed). Wait for a street-level frame of ours.

            // The blue hour (Lighting/BlueHour.cs; the author's reference picture just after sunset): the violet sky, the
            // night light's colour at 100% and the dusk tone at 100% from sunset to 6 degrees down, gone by 12. No row.
            public const float BlueHour = 1f;

            // Cinematic's sky (2026-11-20, Lighting/SkyStyle.cs; four reference pictures measured, docs\cinematic\match-2026-11-20.md): the
            // twilight sky drawn through a contrast curve held at a level toward the sun, the purple light just after sunset,
            // a navy night sky brighter toward the horizon. The blue hour then draws no violet sky floor (its light and tone
            // stay). No row.
            public const float SkyStyle = 1f;

            // Cinematic's light shafts (2026-11-20, Lighting/SunGlare.cs: picture 4, a low sun through trees): built, HELD at 0 --
            // in the editor they flicker by 11% of their light between two TAA frames half a pixel apart: the overseer's call.
            // (The other reason given then, the glare drawn into the camera's own target under Dynamic Resolution, was an
            // artefact of swapping the target at onPreCull: drawn the mods' way it lands right, tools\test-dr-camera.ps1, 12-02.)
            // No row.
            public const float SunShafts = 0f;

            // Cinematic's way with lights (2026-11-19, docs\cinematic\lights.md): narrow spots wash the walls they graze far down
            // (Lamps.Wash), and Light Maker's glows and warning lights take the same style (_RLLightStyle). No row.
            public const float LightStyle = 1f;
        }

        private static Entry Slider(FloatSetting setting, float natural, float cine)
        {
            return new Entry { Float = setting, Values = new[] { natural, cine } };
        }

        /// <summary>A row every look sets alike.</summary>
        private static Entry Same(FloatSetting setting, float value)
        {
            return Slider(setting, value, value);
        }

        /// <summary>A row Cinematic alone moves: Natural its default.</summary>
        private static Entry CinematicOnly(FloatSetting setting, float natural, float cine)
        {
            return Slider(setting, natural, cine);
        }

        /// <summary>Whether a stored Look is one this version retired (Vivid, Soft, Cinematic, Real: 2026-11-22; Reference, Signature: 2026-10-29).</summary>
        public static bool IsRetired(int look)
        {
            return look != Settings.LookCustom && IndexOf(look) < 0;
        }

        /// <summary>
        /// At a load: a retired look stored in the file reads as the look its rows match, else Custom (its rows' values
        /// kept: nothing is put back to Natural). True when the Look row changed.
        /// </summary>
        public static bool FromRetired()
        {
            if (Settings.Look == null || !IsRetired(Settings.Look.value))
                return false;
            int was = Settings.Look.value;
            Settings.Look.value = Current();
            Log.Msg("settings: the look " + was + " is retired (only Natural and Cinematic since 2026-11-22) -- reads " + Name(Settings.Look.value) +
                    ", every row kept as the file has it");
            return true;
        }

        /// <summary>The index into each entry's values for a look, or -1 (Custom, or a number this version doesn't know).</summary>
        private static int IndexOf(int look)
        {
            for (int i = 0; i < Looks.Length; i++)
            {
                if (Looks[i] == look)
                    return i;
            }

            return -1;
        }

        /// <summary>A slider's value as the preset's: within a hair of it (a percent row is stored as display / 100).</summary>
        private static bool Same(float value, float want)
        {
            return Mathf.Abs(value - want) <= 0.0005f + 0.0001f * Mathf.Abs(want);
        }

        /// <summary>
        /// The look most covered rows match (the first on a tie: Natural), never Custom. A settings file written before the
        /// reset icons' look was remembered (no LookBase line, 2026-12-02) takes it as LookBase (SettingsXml's load), so
        /// a look customised from Cinematic resets to Cinematic, not Natural.
        /// </summary>
        public static int Closest()
        {
            int best = 0, bestCount = -1;
            for (int i = 0; i < Looks.Length; i++)
            {
                int count = 0;
                foreach (Entry e in Entries)
                {
                    if (!float.IsNaN(e.Values[i]) && e.Float != null && Same(e.Float.value, e.Values[i]))
                        count++;
                }

                if (count > bestCount)
                {
                    best = i;
                    bestCount = count;
                }
            }

            return Looks[best];
        }

        /// <summary>The look every covered row matches, else Custom.</summary>
        public static int Current()
        {
            for (int i = 0; i < Looks.Length; i++)
            {
                bool all = true;
                foreach (Entry e in Entries)
                {
                    if (float.IsNaN(e.Values[i]))
                        continue;

                    if (e.Float == null || !Same(e.Float.value, e.Values[i]))
                    {
                        all = false;
                        break;
                    }
                }

                if (all)
                    return Looks[i];
            }

            return Settings.LookCustom;
        }

        /// <summary>
        /// PURE. The rows a look carries that a settings file did not hold, at a load: for each entry (its setting's
        /// name, whether it has NO row in either UI, its value in each look), when <paramref name="look"/> is a look this
        /// version knows (not Custom), a HIDDEN entry ABSENT from the file and that look's value for it (NaN: none).
        /// A shown row is never filled in (a file without it leaves it as it was, as every other row), and a hidden row
        /// the file holds is taken as written. 2026-11-19: NightSky came after the author had picked Cinematic -- a file
        /// with Look 8 and no NightSky must mean Cinematic's sky, not none of it.
        /// </summary>
        public static List<KeyValuePair<string, float>> HiddenFromLook(int look, IList<string> names, IList<bool> hidden,
            IList<float[]> values, ICollection<string> absent)
        {
            var carried = new List<KeyValuePair<string, float>>();
            int index = IndexOf(look);
            if (index < 0 || absent == null)
                return carried;

            for (int i = 0; i < names.Count; i++)
            {
                if (!hidden[i] || names[i] == null || !absent.Contains(names[i]))
                    continue;
                float value = values[i][index];
                if (!float.IsNaN(value))
                    carried.Add(new KeyValuePair<string, float>(names[i], value));
            }

            return carried;
        }

        /// <summary>
        /// At a load of the settings file (SettingsXml, after its values are in): the hidden look rows the file did not
        /// hold take the stored look's values (<see cref="HiddenFromLook"/>). Returns the rows set (their hooks are the
        /// caller's), one log line each.
        /// </summary>
        public static List<Row> FillHiddenFromLook(ICollection<string> absent)
        {
            var set = new List<Row>();
            int look = Settings.Look == null ? Settings.LookCustom : Settings.Look.value;
            var names = new List<string>();
            var hidden = new List<bool>();
            var values = new List<float[]>();
            var rows = new List<Row>();
            foreach (Entry e in Entries)
            {
                Row row = null;
                foreach (Row r in SettingsCatalog.Rows)
                {
                    if (r.Float != null && r.Float == e.Float)
                    {
                        row = r;
                        break;
                    }
                }

                names.Add(row != null ? row.Name : null);
                hidden.Add(row != null && !row.Held && row.Panel == PanelPage.None && row.Options == OptionsPage.None);
                values.Add(e.Values);
                rows.Add(row);
            }

            foreach (KeyValuePair<string, float> c in HiddenFromLook(look, names, hidden, values, absent))
            {
                Row row = rows[names.IndexOf(c.Key)];
                if (Same(row.Float.value, c.Value))
                    continue; // already the look's (a default): nothing to say
                row.Float.value = c.Value;
                set.Add(row);
                Log.Msg("settings: the look " + Name(look) + " carries " + c.Key + " " + c.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                        " (not in the file: taken from the look)");
            }

            return set;
        }

        /// <summary>The Look row shows what the rows now are (no row is changed); a look matched becomes the reset icons' look.</summary>
        public static void Sync()
        {
            if (Settings.Look == null)
                return;

            int now = Current();
            if (Settings.Look.value != now)
                Settings.Look.value = now;

            KeepBase(now);
        }

        /// <summary>A look (not Custom) is remembered as the one the reset icons put back (Settings.LookBase).</summary>
        private static void KeepBase(int look)
        {
            if (Settings.LookBase != null && IndexOf(look) >= 0 && Settings.LookBase.value != look)
            {
                Settings.LookBase.value = look;
                Log.Msg("setting: the reset icons now put back the " + Name(look) + " look's values");
            }
        }

        /// <summary>
        /// The value a row's reset icon puts back for <paramref name="setting"/>: the remembered look's
        /// (Settings.LookBase; Natural when it holds none this version knows), when that look covers the row.
        /// </summary>
        public static bool ResetTarget(FloatSetting setting, out float value)
        {
            value = 0f;
            int index = IndexOf(Settings.LookBase != null ? Settings.LookBase.value : Settings.LookNatural);
            if (index < 0)
                index = IndexOf(Settings.LookNatural);

            foreach (Entry e in Entries)
            {
                if (e.Float != setting)
                    continue;
                if (float.IsNaN(e.Values[index]))
                    return false;
                value = e.Values[index];
                return true;
            }

            return false;
        }

        /// <summary>The Look row's hook: the look's values into its rows, each row's own hook after.</summary>
        public static void Apply()
        {
            int look = Settings.Look == null ? Settings.LookCustom : Settings.Look.value;
            int index = IndexOf(look);
            if (index < 0)
            {
                // Custom is what the rows are; picking it changes nothing.
                Sync();
                return;
            }

            foreach (Entry e in Entries)
            {
                float want = e.Values[index];
                if (float.IsNaN(want) || e.Float == null || Same(e.Float.value, want))
                    continue;

                e.Float.value = want;

                foreach (Row row in SettingsCatalog.Rows)
                {
                    if (row.Float == e.Float)
                    {
                        if (row.AfterChange != null)
                            row.AfterChange();
                        break;
                    }
                }
            }

            Log.Msg("setting: look preset = " + Name(look));
            KeepBase(look);
            LightController.SettingsChanged();
        }

        public static string Name(int look)
        {
            switch (look)
            {
                case Settings.LookNatural: return "Natural";
                case Settings.LookCinematic: return "Cinematic";
                default: return "Custom";
            }
        }
    }
}
