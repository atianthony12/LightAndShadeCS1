using System.Collections.Generic;
using RealLight.Lighting;
using UnityEngine;

namespace RealLight.UI
{
    /// <summary>
    /// The Look row's presets (Presets tab, beside Quality; the player's own are <see cref="MyPresets"/>):
    /// Natural is the author's look, the defaults; Cinematic is Natural's base with its own style on top (0.1.3, the author
    /// 2026-12-12: "Cinematic and Natural should both have the same bases -- where they differ is Cinematic has that purple-ish
    /// haze and tone, the city glow dome, etc. like GTA 6"): the haze, the sunset's silhouette, the night light's violet, the
    /// blue hour, its sky (the twilight grade, the purple light, the navy night, the city's glow dome) and its way with lights.
    /// (2026-11-22, the author kept two looks, Natural and this one -- named Cinematic 2026-11-23 -- and retired Vivid, Soft, the old
    /// Cinematic (3) and Real, their numbers kept and never reused; a file holding one reads as the look its rows match, else
    /// Custom, its values kept: <see cref="FromRetired"/>.)
    /// The sunlit surfaces' detail (SunlitDetail, 2026-12-27) is both looks' since 2026-12-28; until then it had a look of its own
    /// beside Natural, Natural Sunlit (9), never released.
    /// (The sky's colour and brightness rows went on 2026-11-14: the sky is the model's own in every look.)
    /// Picking one sets them; changing any of them by hand shows Custom (<see cref="Sync"/>, after every
    /// change in either UI). (<see cref="Presets"/>'s pattern.)
    /// </summary>
    /// <remarks>
    /// A LOOK IS EVERY LIGHT ROW (0.1.2, 2026-12-08, the author: "a lot of options like Specular BRDF are not tied to the Preset,
    /// but we need to make that the case. Preset = everything, so RL 1 would be Natural+High. Low preset can adjust those values
    /// as needed"): a look owns every row a player's preset holds (MyPresets.Covers: the Lighting, Atmosphere and
    /// Post-FX tabs and the Quick settings tab's picture rows since 12-09, but the master switch and held rows) that the quality tier does not (<see cref="Presets.Covers"/>: each
    /// row has ONE owner, so Natural + High is every default and Low never shows the look as Custom), and the look's rows with
    /// no UI (<see cref="HiddenRows"/>). Natural's value for each is the row's own default; Cinematic's is Natural's but for
    /// <see cref="CinematicRows"/>. (Before 0.1.2 a look held 24 rows and Cinematic kept the visibility and the low sun as
    /// they were: both now Natural's.) The Camera, Performance and Unlock tabs are no look's.
    ///   Natural   -- the author's (their LightAndShade.xml of 2026-11-15, the defaults; 0.1.2 their preset "RL 1": the
    ///                ground's glint 15% at roughness 50%, the stars 175%; its back-scatter lobe 50% went back to off 12-09).
    ///   Cinematic -- (2026-11-19) a reference city's screenshots as measured (docs\cinematic\reference.md):
    ///                a high-key day with a neutral, light shade and blue far air; the city a silhouette
    ///                at sunset (Dusk and dawn brightness); Cinematic's way with lights (LightStyle, no row) and
    ///                a blue hour after sunset (BlueHour, no row: the violet sky, light and tone from sunset
    ///                to 6 degrees down, gone by 12); its night a dark sky with the city's light neutral
    ///                (2026-11-20: Cinematic's sky, SkyStyle, no row: the twilight sky through a contrast curve,
    ///                the purple light after sunset, a navy night sky; the blue hour's violet floor no longer drawn)
    ///                (Night light colour 50%: the night reference picture, 2026-11-19).
    ///                0.1.3 (2026-12-12): the day's light is Natural's (its high-key day -- the clear sun 50%, the light
    ///                in the shade 240%, its blue 20% -- and its sun shafts off went), the style rows stay (<see cref="CinematicRows"/>).
    ///                0.1.4 (2026-12-20): the author's night -- the city's dome 20% over the densest blocks, the stars 400%.
    /// Values in each setting's stored units (a percent row as a fraction, km as km; a switch 0 or 1, a choice its number).
    /// </remarks>
    public static class LookPresets
    {
        private sealed class Entry
        {
            public Row Row;

            // Natural, Cinematic (the order of Looks).
            public float[] Values;
        }

        private static readonly int[] Looks =
        {
            Settings.LookNatural, Settings.LookCinematic,
        };

        private static Entry[] _entries;

        /// <summary>The look's rows with no UI (no panel page, no options control): they are the looks' alone.</summary>
        private static IEnumerable<FloatSetting> HiddenRows
        {
            get
            {
                yield return Settings.NightSky;
                yield return Settings.BlueHour;
                yield return Settings.SkyStyle;
                yield return Settings.LightStyle;
            }
        }

        /// <summary>
        /// Cinematic's own values (<see cref="Cine"/>), its style; every other row a look owns is Natural's, the default, in
        /// Cinematic too (0.1.3: the base is the same in both looks, so whatever goes into Natural goes into Cinematic): the
        /// sun, the shade, the materials, the shadows, the tone, the glare, the sun shafts, the lamps.
        /// </summary>
        private static IEnumerable<KeyValuePair<FloatSetting, float>> CinematicRows
        {
            get
            {
                yield return Cinematic(Settings.AirHaze,       Cine.AirHaze);
                yield return Cinematic(Settings.AirStart,      Cine.AirStart);
                // the reference's own rows (2026-11-19)
                yield return Cinematic(Settings.DayTone,       Cine.DayTone);
                yield return Cinematic(Settings.DuskLight,     Cine.DuskLight);
                yield return Cinematic(Settings.LightStyle,    Cine.LightStyle);
                yield return Cinematic(Settings.BlueHour,      Cine.BlueHour);
                yield return Cinematic(Settings.SkyStyle,      Cine.SkyStyle);
                yield return Cinematic(Settings.NightColour,   Cine.NightColour);
                yield return Cinematic(Settings.CityDomeBrightness, Cine.CityDomeBrightness);
                yield return Cinematic(Settings.CityDomeSpread, Cine.CityDomeSpread);
                yield return Cinematic(Settings.StarBrightness, Cine.StarBrightness);
                yield return Cinematic(Settings.StarTwinkle,   Cine.StarTwinkle);
            }
        }

        private static KeyValuePair<FloatSetting, float> Cinematic(FloatSetting setting, float value)
        {
            return new KeyValuePair<FloatSetting, float>(setting, value);
        }

        /// <summary>Whether the looks set this row (see the class): one owner per row, the quality tier's rows never a look's.</summary>
        public static bool Owns(Row row)
        {
            if (row == null || row.Held || row.Master || Presets.Covers(row))
                return false;

            if (MyPresets.Covers(row))
                return true;

            if (row.Float == null || row.Panel != PanelPage.None || row.Options != OptionsPage.None)
                return false;

            foreach (FloatSetting hidden in HiddenRows)
            {
                if (hidden != null && hidden == row.Float)
                    return true;
            }

            return false;
        }

        /// <summary>Every row a look owns, each setting once, in the catalog's order; built at the first ask (the catalog built).</summary>
        private static Entry[] Entries
        {
            get
            {
                if (_entries == null)
                {
                    var cinematic = new Dictionary<FloatSetting, float>();
                    foreach (KeyValuePair<FloatSetting, float> c in CinematicRows)
                    {
                        if (c.Key != null)
                            cinematic[c.Key] = c.Value;
                    }

                    var seen = new HashSet<object>();
                    var list = new List<Entry>();
                    foreach (Row row in SettingsCatalog.Rows)
                    {
                        object setting = (object)row.Float ?? (object)row.Bool ?? row.Int;
                        if (setting == null || !Owns(row) || !seen.Add(setting))
                            continue;

                        float natural = DefaultOf(row), cine;
                        if (row.Float == null || !cinematic.TryGetValue(row.Float, out cine))
                            cine = natural;
                        list.Add(new Entry { Row = row, Values = new[] { natural, cine } });
                    }

                    _entries = list.ToArray();
                }

                return _entries;
            }
        }

        /// <summary>How many rows a look sets (the log).</summary>
        public static int Count
        {
            get { return Entries.Length; }
        }

        private static float ValueOf(Row row)
        {
            if (row.Float != null) return row.Float.value;
            if (row.Bool != null) return row.Bool.value ? 1f : 0f;
            return row.Int != null ? row.Int.value : 0f;
        }

        private static float DefaultOf(Row row)
        {
            if (row.Float != null) return row.DefaultFloat;
            if (row.Bool != null) return row.DefaultBool ? 1f : 0f;
            return row.DefaultInt;
        }

        /// <summary>The row holds the look's value: a slider within a hair (<see cref="Same(float, float)"/>), a switch or a choice exactly.</summary>
        private static bool Holds(Row row, float want)
        {
            if (row.Float != null)
                return Same(row.Float.value, want);
            return ValueOf(row) == want;
        }

        private static void Set(Row row, float want)
        {
            if (row.Float != null) row.Float.value = want;
            else if (row.Bool != null) row.Bool.value = want != 0f;
            else if (row.Int != null) row.Int.value = (int)want;
        }

        /// <summary>
        /// Cinematic (2026-11-19, docs\cinematic\reference.md: the reference screenshots measured): each
        /// value computed from the pure light and picture code against the pictures' numbers, not set by eye.
        /// </summary>
        private static class Cine
        {
            // The day: Natural's since 0.1.3 (2026-12-12, the same base in both looks). Until then Cinematic's own high-key day,
            // fitted 2026-11-19 (sun 55 degrees, a white wall whose sunlit face reads the reference's white building, Y 0.63):
            // sunlit : shaded on screen 2.2 : 1 (the reference 1.57; Natural 13.9 : 1) from the clear sun 50%, the light in the
            // shade 240% and its blue 20% (Cinematic012 keeps them for the move of an untouched 0.1.2 Cinematic).

            // Its own day over that base (2026-12-27, Tone.DayTable): lavender in the darker midtones, ivory in the bright ones.
            // Fitted with the sunlit surfaces' detail on (Natural's).
            public const float DayTone = 1f;

            // The far air: a shaded facade (Y 0.12 near) 1.9 times as bright 4 km away, .25/.29/.46 (Cinematic
            // x2, .286/.323/.392), the visibility left as it is.
            public const float AirHaze = 1.5f;
            public const float AirStart = 0.5f;

            // The sunset: an unlit downtown wall (15%) at sun 0 Y 0.017, level ground 0.059 (Cinematic's city
            // 0.020; Natural's wall 0.032), fitted at 30% with the light in the shade at 240%. The dusk's light is DuskLight x
            // the shade's fill under the sky (LightFrame: FillUnderCloud, 1 + (ShadeFill - 1) x the beam's gain, 2.4 at a clear
            // sunset then): with Natural's shade (100%, 0.1.3) 72% keeps it as it was fitted under a clear sky (0.3 x 2.4);
            // 30% would have darkened it to under half. Under cloud the old fill was less, so it is a little brighter there now.
            public const float DuskLight = 0.72f;

            // The night (2026-11-19, the author's night reference picture, measured: the sky as dark as ours, Y 0.006 for
            // 0.004; unlit walls at our level or a little under; the unlit city NEUTRAL with a hint of magenta,
            // .36/.26/.38, where ours is warm from the city glow, .44/.34/.22): the night light's colour half way to
            // violet lands on it (.36/.28/.36). The brightness, the night sky (NightSky), the night air and the dusk
            // tone stay Natural's.
            public const float NightColour = 0.5f;

            // The night sky, the author's own (2026-12-20, their profile "Cinematic (without dome)"): the city's glow dome down to a
            // fifth and over the densest blocks only, the stars brighter and livelier in its place. Until 0.1.3 Natural's values.
            public const float CityDomeBrightness = 0.2f;
            public const float CityDomeSpread = 0.1f;
            public const float StarBrightness = 4f;
            public const float StarTwinkle = 1.5f;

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

            // The sun shafts: Natural's since 0.1.3 (held at 0 here from 2026-11-20 for their TAA flicker, fixed 2026-12-10).

            // Cinematic's way with lights (2026-11-19, docs\cinematic\lights.md): narrow spots wash the walls they graze far down
            // (Lamps.Wash), and Light Maker's glows and warning lights take the same style (_RLLightStyle). No row.
            public const float LightStyle = 1f;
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
            Log.Msg("settings: the look " + was + " is retired (since 2026-11-22) -- reads " + Name(Settings.Look.value) +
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

        /// <summary>A look this version has (Natural, Cinematic): not Custom, not a retired one.</summary>
        public static bool IsLook(int look)
        {
            return IndexOf(look) >= 0;
        }

        /// <summary>
        /// What <paramref name="look"/> puts in, row by row (every row a look owns): what the profiles compare a built-in
        /// profile against (UI/Profiles.cs). Empty for Custom.
        /// </summary>
        public static Dictionary<Row, float> ValuesOf(int look)
        {
            var values = new Dictionary<Row, float>();
            int index = IndexOf(look);
            if (index < 0)
                return values;

            foreach (Entry e in Entries)
                values[e.Row] = e.Values[index];
            return values;
        }

        /// <summary>Every row a look owns, each setting once, in the catalog's order.</summary>
        public static IEnumerable<Row> OwnedRows
        {
            get
            {
                foreach (Entry e in Entries)
                    yield return e.Row;
            }
        }

        /// <summary>A row's value as the looks hold it: a slider's own value, a switch 0 or 1, a choice its number.</summary>
        public static float RawValue(Row row)
        {
            return ValueOf(row);
        }

        /// <summary>The row holds <paramref name="want"/> (a slider within a hair of it), as a look's match counts it.</summary>
        public static bool RowHolds(Row row, float want)
        {
            return Holds(row, want);
        }

        /// <summary>Sets a row to <paramref name="want"/> as a look does, its hook not run.</summary>
        public static void SetRaw(Row row, float want)
        {
            Set(row, want);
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
                    if (Holds(e.Row, e.Values[i]))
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
                    if (!Holds(e.Row, e.Values[i]))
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
                Row row = e.Row;
                names.Add(row.Name);
                hidden.Add(row.Float != null && !row.Held && row.Panel == PanelPage.None && row.Options == OptionsPage.None);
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
        /// The value a row's reset icon puts back for <paramref name="row"/>: the remembered look's (Settings.LookBase;
        /// Natural when it holds none this version knows), when the looks own the row (a switch 0 or 1, a choice its number).
        /// </summary>
        public static bool ResetTarget(Row row, out float value)
        {
            value = 0f;
            if (row == null)
                return false;

            // The picked profile's value first (0.1.2, Volumetric Weather's rule: a row resets to how the profile holds it).
            if (Profiles.KeptValueOf(row, out value))
                return true;

            int index = IndexOf(Settings.LookBase != null ? Settings.LookBase.value : Settings.LookNatural);
            if (index < 0)
                index = IndexOf(Settings.LookNatural);

            foreach (Entry e in Entries)
            {
                if ((row.Float != null && e.Row.Float == row.Float) || (row.Bool != null && e.Row.Bool == row.Bool) ||
                    (row.Int != null && e.Row.Int == row.Int))
                {
                    value = e.Values[index];
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Natural before 0.1.2, where it differs from today's (the defaults): the rows "RL 1" moved (2026-12-08).
        /// </summary>
        private static IEnumerable<KeyValuePair<FloatSetting, float>> OldNatural
        {
            get
            {
                yield return new KeyValuePair<FloatSetting, float>(Settings.MaterialGroundGlint, 1f);
                yield return new KeyValuePair<FloatSetting, float>(Settings.MaterialGroundRoughness, 0.6f);
                yield return new KeyValuePair<FloatSetting, float>(Settings.StarBrightness, 1f);
                yield return new KeyValuePair<FloatSetting, float>(Settings.MaterialScreenReflections, 0f);
                yield return new KeyValuePair<FloatSetting, float>(Settings.HeadlightShadows, 0f);
                yield return new KeyValuePair<FloatSetting, float>(Settings.SunShafts, 0f);
            }
        }

        /// <summary>
        /// Natural in 0.1.2, where it differs from today's: the sun shafts, 0 until the author picked 50% (2026-12-10).
        /// </summary>
        private static IEnumerable<KeyValuePair<FloatSetting, float>> Natural012
        {
            get
            {
                yield return new KeyValuePair<FloatSetting, float>(Settings.SunShafts, 0f);
            }
        }

        /// <summary>
        /// Cinematic in 0.1.2, where it differs from today's (0.1.3, 2026-12-12: Natural's base in both looks): its high-key
        /// day's three rows, the sun shafts it kept off, and the sunset's dusk light re-sized for Natural's shade.
        /// </summary>
        private static IEnumerable<KeyValuePair<FloatSetting, float>> Cinematic012
        {
            get
            {
                yield return Was(Settings.ClearSun, 0.5f);
                yield return Was(Settings.ShadeFill, 2.4f);
                yield return Was(Settings.ShadeBlue, 0.2f);
                yield return Was(Settings.SunShafts, 0f);
                yield return Was(Settings.DuskLight, 0.3f);
                foreach (KeyValuePair<FloatSetting, float> o in Cinematic013)
                    yield return o;
            }
        }

        /// <summary>Cinematic in 0.1.3 (and 0.1.2), where it differs from today's: the night sky's rows (2026-12-20, 0.1.4), and its day (0.1.6).</summary>
        private static IEnumerable<KeyValuePair<FloatSetting, float>> Cinematic013
        {
            get
            {
                yield return Was(Settings.CityDomeBrightness, 1f);
                yield return Was(Settings.CityDomeSpread, 0.5f);
                yield return Was(Settings.StarBrightness, 1.75f);
                yield return Was(Settings.StarTwinkle, 1f);
                foreach (KeyValuePair<FloatSetting, float> o in Cinematic015)
                    yield return o;
            }
        }

        /// <summary>
        /// Cinematic in 0.1.4 and 0.1.5, where it differs from today's: no day tone (2026-12-27; the row did not exist). Nor did the
        /// sunlit detail, but both looks have that one: a file without it is <see cref="KeepsOldDaylight"/>'s to answer.
        /// </summary>
        private static IEnumerable<KeyValuePair<FloatSetting, float>> Cinematic015
        {
            get
            {
                yield return Was(Settings.DayTone, 0f);
            }
        }

        /// <summary>
        /// The choices (int rows) both looks held in 0.1.2 where today's differ. None: the anti-aliasing, the one there was,
        /// is no look's row since 2026-12-21 (MyPresets.IsAntialiasing; every file moves to SMAA + FSR 3.1 once, SettingsXml's
        /// FsrForAll). Kept, empty, for tools\test-settings.ps1's check that a look's int row changed since 0.1.2 is listed.
        /// </summary>
        private static IEnumerable<KeyValuePair<IntSetting, int>> Choices012
        {
            get
            {
                yield break;
            }
        }

        /// <summary>The choices both looks held in 0.1.3 where today's differ: none (see <see cref="Choices012"/>).</summary>
        private static IEnumerable<KeyValuePair<IntSetting, int>> Choices013
        {
            get
            {
                yield break;
            }
        }

        private static KeyValuePair<FloatSetting, float> Was(FloatSetting setting, float value)
        {
            return new KeyValuePair<FloatSetting, float>(setting, value);
        }

        /// <summary>
        /// The switches <see cref="OldNatural"/> cannot hold: off in Natural before 0.1.2, on since (the author, 2026-12-09).
        /// </summary>
        private static IEnumerable<KeyValuePair<BoolSetting, bool>> OldNaturalSwitches
        {
            get
            {
                yield return new KeyValuePair<BoolSetting, bool>(Settings.CascadeTransition, false);
                yield return new KeyValuePair<BoolSetting, bool>(Settings.ShadeByPixelFast, false);
            }
        }

        /// <summary>A look row's value in Natural before 0.1.2, when it differs from today's.</summary>
        private static bool OldNaturalOf(Row row, Dictionary<FloatSetting, float> old, Dictionary<BoolSetting, bool> oldSwitches,
                                         Dictionary<IntSetting, int> oldChoices, out float was)
        {
            bool on;
            int choice;
            if (row.Float != null && old.TryGetValue(row.Float, out was))
                return true;
            if (row.Int != null && oldChoices.TryGetValue(row.Int, out choice))
            {
                was = choice;
                return true;
            }

            if (row.Bool != null && oldSwitches.TryGetValue(row.Bool, out on))
            {
                was = on ? 1f : 0f;
                return true;
            }

            was = 0f;
            return false;
        }

        /// <summary>
        /// A file from before 0.1.2 (SettingsXml's load): when it reads Natural and every row a look owns holds the OLD
        /// Natural's value (today's default, but <see cref="OldNatural"/>'s rows at theirs), those rows take today's
        /// Natural. Returns the rows changed (none: the player had changed something, or was on another look).
        /// </summary>
        public static List<Row> MoveToNewNatural()
        {
            return MoveLook(Settings.LookNatural, OldNatural, OldNaturalSwitches, new KeyValuePair<IntSetting, int>[0], "0.1.2's", "Natural");
        }

        /// <summary>
        /// A file from 0.1.2 (SettingsXml's load, no NaturalOf013): when its profile is the built-in Natural and every row
        /// a look owns holds 0.1.2's Natural (<see cref="Natural012"/>'s rows at theirs), those rows take today's. A player
        /// who picked a profile of their own, or changed a row, keeps theirs.
        /// </summary>
        public static List<Row> MoveToNatural013()
        {
            if (Settings.Profile != null && Settings.Profile.value != Profiles.NaturalId)
                return new List<Row>();
            return MoveLook(Settings.LookNatural, Natural012, new KeyValuePair<BoolSetting, bool>[0], Choices012, "0.1.4's", "Natural");
        }

        /// <summary>
        /// A file from 0.1.2 (SettingsXml's load, no NaturalOf013), the same for Cinematic (0.1.3, 2026-12-12: Natural's base in
        /// both looks): when its profile is the built-in Cinematic and every row a look owns holds 0.1.2's Cinematic
        /// (<see cref="Cinematic012"/>'s rows at theirs), those rows take today's. Anyone else keeps theirs.
        /// </summary>
        public static List<Row> MoveToCinematic013()
        {
            if (Settings.Profile != null && Settings.Profile.value != Profiles.CinematicId)
                return new List<Row>();
            return MoveLook(Settings.LookCinematic, Cinematic012, new KeyValuePair<BoolSetting, bool>[0], Choices012, "0.1.4's", "Cinematic");
        }

        /// <summary>
        /// A file from 0.1.3 (SettingsXml's load, no NaturalOf014): when its profile is the built-in Natural or Cinematic and
        /// every row that look owns holds 0.1.3's value, Cinematic takes its night sky's rows (<see cref="Cinematic013"/>);
        /// Natural has nothing to move. Anyone else keeps theirs. (The anti-aliasing moves for everyone: SettingsXml's FsrForAll.)
        /// </summary>
        public static List<Row> MoveTo014()
        {
            string profile = Settings.Profile == null ? null : Settings.Profile.value;
            int look = Settings.Look == null ? Settings.LookCustom : Settings.Look.value;
            if ((look != Settings.LookNatural && look != Settings.LookCinematic) || (profile != null && profile != Profiles.IdOf(look)))
                return new List<Row>();
            return MoveLook(look, look == Settings.LookCinematic ? Cinematic013 : new KeyValuePair<FloatSetting, float>[0], new KeyValuePair<BoolSetting, bool>[0], Choices013, "0.1.4's", Name(look));
        }

        /// <summary>
        /// A file from before the day tone (SettingsXml's load, no DayTone): when its profile is the built-in Cinematic and every
        /// other row the look owns holds today's value, it takes the day tone. A tuned look keeps its day as it was.
        /// </summary>
        public static List<Row> MoveToDayTone()
        {
            if (Settings.Profile != null && Settings.Profile.value != Profiles.CinematicId)
                return new List<Row>();
            return MoveLook(Settings.LookCinematic, Cinematic015, new KeyValuePair<BoolSetting, bool>[0], new KeyValuePair<IntSetting, int>[0], "0.1.6's", "Cinematic");
        }

        /// <summary>
        /// A settings file from before the sunlit detail (SettingsXml's load, no SunlitDetail; the row then stands at its default,
        /// Natural's): whether this player keeps the daylight they had, the row at 0. A player with Natural picked takes the new
        /// Natural, their own changes to it kept, and so does one whose rows are a look's (an untouched Cinematic). One with a
        /// profile of their own picked, with none, or with a Cinematic they tuned keeps their day.
        /// </summary>
        public static bool KeepsOldDaylight()
        {
            string profile = Settings.Profile == null ? string.Empty : Settings.Profile.value;
            if (profile == Profiles.NaturalId)
                return false;
            return (profile.Length > 0 && !Profiles.IsBuiltIn(profile)) || Current() == Settings.LookCustom;
        }

        private static List<Row> MoveLook(int look, IEnumerable<KeyValuePair<FloatSetting, float>> table,
                                          IEnumerable<KeyValuePair<BoolSetting, bool>> switches,
                                          IEnumerable<KeyValuePair<IntSetting, int>> choices, string which, string name)
        {
            var changed = new List<Row>();
            if (Settings.Look == null || Settings.Look.value != look)
                return changed;

            var old = new Dictionary<FloatSetting, float>();
            foreach (KeyValuePair<FloatSetting, float> o in table)
            {
                if (o.Key != null)
                    old[o.Key] = o.Value;
            }

            var oldSwitches = new Dictionary<BoolSetting, bool>();
            foreach (KeyValuePair<BoolSetting, bool> o in switches)
            {
                if (o.Key != null)
                    oldSwitches[o.Key] = o.Value;
            }

            var oldChoices = new Dictionary<IntSetting, int>();
            foreach (KeyValuePair<IntSetting, int> o in choices)
            {
                if (o.Key != null)
                    oldChoices[o.Key] = o.Value;
            }

            int index = IndexOf(look);
            if (index < 0)
                return changed;
            foreach (Entry e in Entries)
            {
                float was;
                float want = OldNaturalOf(e.Row, old, oldSwitches, oldChoices, out was) ? was : e.Values[index];
                if (!Holds(e.Row, want))
                    return changed;
            }

            foreach (Entry e in Entries)
            {
                float was;
                if (!OldNaturalOf(e.Row, old, oldSwitches, oldChoices, out was) || Holds(e.Row, e.Values[index]))
                    continue;

                Set(e.Row, e.Values[index]);
                changed.Add(e.Row);
            }

            if (changed.Count > 0)
                Log.Msg("setting: the old " + name + ", untouched: moved to " + which + " (" + changed.Count + " rows)");
            return changed;
        }

        /// <summary>The Look row's hook: the look's values into every row it owns, each changed row's own hook after.</summary>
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

            int changed = 0;
            foreach (Entry e in Entries)
            {
                float want = e.Values[index];
                if (Holds(e.Row, want))
                    continue;

                Set(e.Row, want);
                changed++;
                if (e.Row.AfterChange != null)
                    e.Row.AfterChange();
            }

            Log.Msg("setting: look preset = " + Name(look) + " (" + changed + " of its " + Entries.Length + " rows changed)");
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
