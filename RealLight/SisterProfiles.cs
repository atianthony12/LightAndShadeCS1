using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace RealLight
{
    /// <summary>
    /// Light and Shade picks a "Light and Shade" profile in Real Glass and in Volumetric Weather, ONCE (2026-12-02, the author: "make sure
    /// for subscribers when they enable RealLight, the profile is enabled in Real Glass ... Same for Volumetric Weather";
    /// "Light and Shade does it"). Through each mod's own public Profiles class (by reflection, nothing linked; both the Workshop's
    /// Real Glass of 2026-11-27 and Volumetric Weather 1.6.1 have it): Select(name), Add(name, out error), Selected,
    /// HasUnsavedChanges, Folder, List().
    /// </summary>
    /// <remarks>
    /// A few frames after each city load (a game, not an editor; <see cref="Runner"/>: every mod's own load and Start have
    /// run), per mod: nothing when the mod is not enabled (tried again at the next load) or its flag is set. Otherwise:
    ///   1. the player's look is KEPT first: when it is in no profile, or its profile has unsaved changes, it is saved as a
    ///      new profile "Before Light and Shade" (Add; a number after it if taken). A failed save stops here, nothing changed.
    ///   2. Volumetric Weather: its built-in "(new defaults)" is picked: the profile is made from it, and the pick lets go
    ///      of any file before step 3 touches the folder. Like any profile pick in VW, it puts the volumetric fog to the
    ///      defaults' (off).
    ///   3. a "Light and Shade.xml" already in the folder: Real Glass: Light and Shade's own from a try that did not finish
    ///      is written over; any other (a player's) is renamed "Light and Shade old". Volumetric Weather: WRITTEN OVER,
    ///      whatever it holds (the author, 2026-12-09: "do override the VW profile regardless, it's fine, as long as
    ///      performance isn't impacted"; on 12-08 it had been "don't override existing users' LS profiles").
    ///   4. Real Glass: Resources/Profiles/RealGlass-RealLight.xml (the author's Default, byte for byte) written and picked.
    ///      Volumetric Weather (<see cref="MakeWeather"/>): "(new defaults)" saved as "Light and Shade" (Add: every row the
    ///      installed version's own default, in its own format), then ONLY the look rows (<see cref="WeatherLook"/>) written
    ///      in, then picked again. The author, 2026-12-07: "We'll do a profile instead based on the new defaults, with just
    ///      the brightness adjusted" -- 0.1.0's profile (the author's whole Default: volumetric fog, dynamic fog, dynamic
    ///      distant clouds, more and denser clouds) cost players too much. 0.1.2's development builds wrote the whole Default
    ///      again (12-08); the author, 2026-12-09: "revert to the 0.1.1 profile because my default is too heavy on
    ///      performance. But try to match the colors to my default profile, especially rain curtain, cloud brightness, etc":
    ///      0.1.1's rows plus the Default's look rows that cost nothing (<see cref="WeatherLook"/>).
    ///   5. picked: the flag is set, never again, whatever the player picks after. Not picked: tried again at the next load.
    ///      "Reset all" keeps the flags (SettingsCatalog.ResetAll); only deleting LightAndShade.xml (or the line) brings it back.
    /// Nothing is put back when Light and Shade goes: the player picks "Before Light and Shade" (README says so).
    ///
    /// THE 0.1.2 UPDATE (Volumetric Weather; <see cref="UpdateWeather"/>): a player whose WeatherProfileSet is set (0.1.0's
    /// whole Default, 0.1.1's lean profile, or their own changes since) and whose WeatherProfileOf012 is not gets
    /// "Light and Shade" made again ONCE, as above, whatever it holds: "(new defaults)" + <see cref="WeatherLook"/>, never
    /// heavier than VW's own defaults.
    ///   - picked (the usual case): unsaved changes kept as "Before Light and Shade" first; the player ends on the new one.
    ///   - another profile picked, with no unsaved changes: the new one is made, then the player's own pick is picked
    ///     again, so their sky is as it was.
    ///   - no profile picked, or unsaved changes on another: nothing now (their sky could not be put back); tried again
    ///     at the next load.
    /// No "Light and Shade.xml" (the player removed it): nothing is made, the flag is set. 0.1.1's flag WeatherProfileLean
    /// (its move off 0.1.0's profile) is retired: this update covers it.
    /// Every step logged ("profiles: ..."); any failure leaves the other mod as it is and Light and Shade running.
    /// </remarks>
    internal static class SisterProfiles
    {
        public const string Profile = "Light and Shade";
        private const string Before = "Before Light and Shade";
        private const string Old = "Light and Shade old";

        /// <summary>The old "Light and Shade.xml" while the new one is made (not .xml: never listed as a profile).</summary>
        private const string Aside = ".before-0.1.2";

        /// <summary>
        /// Volumetric Weather: the ONLY rows Light and Shade's profile changes from "(new defaults)", at the values of the
        /// author's Default profile (2026-11-30, as that file writes them; tools\sister-profiles\vw-profile-0.1.0.xml). 0.1.1's
        /// 23: the clouds' brightness, the light inside them, the sunset light, the glow under them at night, the rain
        /// curtains' brightness and the fog's brightness. 0.1.2 (the author, 12-09: "match the colors to my default profile,
        /// especially rain curtain, cloud brightness"): how far the clouds hide the sky behind them (opacity: a blend), the
        /// brightness difference between soft clouds and heaps, the shadows' fullness under thin cloud, the rain curtains'
        /// density and the streaks' brightness (multipliers), the lightning's brightness and the fog's tint (the fog itself
        /// stays the defaults': off). Every one a number the shaders take as it is: none adds work to a frame.
        /// HELD UNTIL VOLUMETRIC WEATHER SHIPS ITS SPLIT of the cloud lift into sun and sky light (the author, 2026-12-12: "don't
        /// ship it now until VW itself is updated"): with the split, CloudLightOvercast 60 -> 200, CloudLight 200 -> 300 and
        /// LightInsideClouds 75 -> 100 (picked 2026-12-10 on VW's cloud bench against real-life ratios; the fixture
        /// tools\sister-profiles\vw-light-and-shade-2026-12-10.xml). Without it (VW 1.6.1) those values wash the clouds out.
        /// LEFT AT "(new defaults)" (where the cost is, or not a colour): every switch (volumetric fog, dynamic fog, dynamic
        /// distant clouds), the cloud amount, density, size, thickness, altitude and shapes, the rain streaks' count, the fog's
        /// own rows, the wind and the wet ground. A row the installed version does not write is skipped
        /// (logged).
        /// </summary>
        internal static readonly string[,] WeatherLook =
        {
            { "CloudLight", "200" }, { "CloudLightSunset", "185" }, { "CloudLightNight", "65" },
            { "CloudLightOvercast", "60" }, { "CloudLightSunsetOvercast", "40" }, { "CloudLightNightOvercast", "40" },
            { "LightInsideClouds", "75" }, { "LightInsideCloudsSunset", "70" }, { "LightInsideCloudsNight", "70" },
            { "LightInsideCloudsOvercast", "100" }, { "LightInsideCloudsSunsetOvercast", "165" }, { "LightInsideCloudsNightOvercast", "115" },
            { "SunsetLight", "120" },
            { "NightGlow", "80" },
            { "RainCurtainLight", "30" }, { "RainCurtainLightSunset", "30" }, { "RainCurtainLightNight", "10" },
            { "FogBrightness", "80" }, { "FogBrightnessSunset", "55" }, { "FogBrightnessNight", "20" },
            { "FogBrightnessOvercast", "65" }, { "FogBrightnessSunsetOvercast", "60" }, { "FogBrightnessNightOvercast", "20" },
            // 0.1.2: the Default's look rows that cost nothing.
            { "CloudDayOpacity", "100" }, { "CloudSunsetOpacity", "0" }, { "CloudNightOpacity", "100" },
            { "CloudDayOpacityOvercast", "100" }, { "CloudSunsetOpacityOvercast", "0" }, { "CloudNightOpacityOvercast", "100" },
            { "CloudLightGap", "0" },
            { "CloudShadowFullness", "8" },
            { "RainCurtains", "285" },
            { "RainStreakOpacity", "40" },
            { "LightningBrightness", "100" },
            { "FogTint", "-0.25" }, { "FogTintSunset", "-0.25" }, { "FogTintNight", "-0.1" },
            { "FogTintOvercast", "-0.25" }, { "FogTintSunsetOvercast", "-0.25" }, { "FogTintNightOvercast", "-0.7" },
            // 2026-12-09 22:51, the author's own "Light and Shade" profile ("update the profile on the mod level please so
            // subscribers get my exact settings"): rain curtains 285 (was 215), their night light 10 (was 30), and the lamps'
            // halos (smaller: no cost). With these the made profile = theirs, every row (test-sister-profiles).
            { "HaloRadius", "40" }, { "HaloFlareFar", "60" }, { "HaloFlareVehicles", "30" },
        };

        /// <summary>
        /// On the city's RealLightPerformance object (Loader, a game only): runs <see cref="AtLoad"/> once, ten frames after
        /// the load, when every mod's OnLevelLoaded and its controllers' Start have run (Real Glass and Volumetric Weather
        /// read their settings and profiles at OnEnabled, so this is a margin, not a need), then goes.
        /// </summary>
        internal sealed class Runner : UnityEngine.MonoBehaviour
        {
            private int _frames;

            private void Update()
            {
                if (++_frames < 10)
                    return;

                AtLoad();
                Destroy(this);
            }
        }

        /// <summary>Per mod, once (see the class). Never throws.</summary>
        public static void AtLoad()
        {
            try
            {
                Run("Real Glass", "realglass", "RealGlass.Profiles", false);
            }
            catch (Exception e)
            {
                Log.Error("profiles: Real Glass's threw; it is left as it is", e);
            }

            try
            {
                Run("Volumetric Weather", "volumetricclouds", "VolumetricClouds.Profiles", true);
            }
            catch (Exception e)
            {
                Log.Error("profiles: Volumetric Weather's threw; it is left as it is", e);
            }
        }

        private static void Run(string mod, string assembly, string typeName, bool weather)
        {
            BoolSetting done = weather ? Settings.WeatherProfileSet : Settings.RealGlassProfileSet;
            BoolSetting update = Settings.WeatherProfileOf012;
            if (done == null || (weather && update == null))
                return;
            if (done.value && (!weather || update.value))
                return;

            Assembly found = OtherMods.Find(assembly);
            if (found == null)
            {
                Log.Msg("profiles: " + mod + " is not enabled -- its Light and Shade profile waits for a load with it on");
                return;
            }

            Api api = Api.Of(found.GetType(typeName));
            if (api == null)
            {
                Log.Warn("profiles: " + mod + " (" + found.GetName().Version + ") has no profile API Light and Shade knows; left as it is");
                return;
            }

            string folder = api.Folder;
            if (string.IsNullOrEmpty(folder))
            {
                Log.Warn("profiles: " + mod + " names no profile folder; left as it is");
                return;
            }

            Directory.CreateDirectory(folder);

            // Made by 0.1.0 / 0.1.1 already: made again once (0.1.2).
            if (done.value)
            {
                UpdateWeather(api, folder, update);
                return;
            }

            string previous = api.Selected ?? string.Empty;

            // 1. The player's look kept.
            bool keep = previous.Length == 0
                ? (weather ? !api.BuiltInPicked : !api.LookIsDefaults)
                : api.HasUnsavedChanges;
            if (weather && api.BuiltInPicked && !api.HasUnsavedChanges)
                keep = false;

            string kept = null;
            if (keep && !Keep(api, mod, out kept))
                return;

            // 2. Volumetric Weather: "(new defaults)" picked (the profile is made from it; any file let go).
            if (weather && !PickNewDefaults(api))
                return;

            // 3. A "Light and Shade.xml" already there: Volumetric Weather's written over, whatever it holds; Real Glass's
            //    written over when it is Light and Shade's own (an earlier try that did not finish), else kept under another name.
            string path = Path.Combine(folder, Profile + ".xml");
            string renamed = null;
            bool replaced = false;
            if (File.Exists(path))
            {
                if (weather || IsOurs(path))
                {
                    File.Delete(path);
                    replaced = weather;
                }
                else
                {
                    renamed = Unique(api, Old);
                    File.Move(path, Path.Combine(folder, renamed + ".xml"));
                }
            }

            // 4. Written and picked.
            bool picked;
            if (weather)
            {
                picked = MakeWeather(api, path);
            }
            else
            {
                File.WriteAllBytes(path, Resource(RealGlassResource));
                picked = api.Select(Profile);
            }
            // 5. Once picked, never again (whatever the player picks after); a failure is tried again at the next load.
            if (picked)
            {
                done.value = true;
                if (weather)
                    update.value = true;
                SettingsXml.SaveNow();
            }

            Log.Msg("profiles: " + mod + " " + (picked ? "now on '" + Profile + "'" : "NOT switched (see its log; tried again at the next load)") +
                    " -- was " + (previous.Length > 0 ? "'" + previous + "'" : "no profile") +
                    (kept != null ? "; the look before kept as '" + kept + "'" : "; the look before is in its profile already") +
                    (renamed != null ? "; an older " + Profile + ".xml renamed '" + renamed + "'" : "") +
                    (replaced ? "; the '" + Profile + "' profile there was written over" : "") +
                    (picked ? ". Done once: never again." : "."));
        }

        /// <summary>The 0.1.2 update (see the class). <paramref name="update"/> is set once it is done or has nothing to do.</summary>
        private static void UpdateWeather(Api api, string folder, BoolSetting update)
        {
            string path = Path.Combine(folder, Profile + ".xml");
            if (!File.Exists(path))
            {
                update.value = true;
                SettingsXml.SaveNow();
                Log.Msg("profiles: Volumetric Weather: no '" + Profile + "' profile (the player removed it): none made. Done once: never again.");
                return;
            }

            string previous = api.Selected ?? string.Empty;
            bool ours = string.Equals(previous, Profile, StringComparison.OrdinalIgnoreCase);
            bool unsaved = api.HasUnsavedChanges;

            // Another pick that could not be put back exactly: nothing now.
            if (!ours && (previous.Length == 0 || unsaved))
            {
                Log.Msg("profiles: Volumetric Weather: '" + Profile + "' is to be made again (0.1.2), but the sky now is " +
                        (previous.Length == 0 ? "in no profile" : "'" + previous + "' with unsaved changes") +
                        " and could not be put back after: tried again at the next load");
                return;
            }

            string kept = null;
            if (ours && unsaved && !Keep(api, "Volumetric Weather", out kept))
                return;

            if (!PickNewDefaults(api))
                return;

            string aside = path + Aside;
            if (File.Exists(aside))
                File.Delete(aside);
            File.Move(path, aside);

            if (!MakeWeather(api, path))
            {
                // Put back as it was (the old file under its name, the player's pick), so the next load tries again.
                bool restored = PickNewDefaults(api);
                if (restored)
                {
                    if (File.Exists(path))
                        File.Delete(path);
                    File.Move(aside, path);
                    restored = api.Select(kept ?? previous);
                }

                Log.Warn("profiles: Volumetric Weather: the new '" + Profile + "' could NOT be made (see its log); " +
                         (restored ? "the old one put back and '" + (kept ?? previous) + "' picked again" : "the old one left as " + aside) +
                         "; tried again at the next load");
                return;
            }

            File.Delete(aside);
            bool back = ours || api.Select(previous);
            update.value = true;
            SettingsXml.SaveNow();

            Log.Msg("profiles: Volumetric Weather: '" + Profile + "' made again (0.1.2) from \"(new defaults)\" with the look rows, " +
                    "written over the one there" +
                    (kept != null ? "; the unsaved look kept as '" + kept + "'" : "") +
                    (ours ? "; it is the pick now"
                        : back ? "; '" + previous + "' picked again, as the player had it"
                        : "; '" + previous + "' could NOT be picked again (see its log): the sky is on '" + Profile + "'") +
                    ". Done once: never again.");
        }
        /// <summary>Step 1: the sky as it is saved as "Before Light and Shade" (a number after it if taken). False: nothing changed.</summary>
        private static bool Keep(Api api, string mod, out string kept)
        {
            kept = Unique(api, Before);
            string error;
            if (api.Add(kept, out error))
                return true;

            Log.Warn("profiles: " + mod + ": the player's look could not be kept as '" + kept + "' (" + error +
                     "); nothing changed, tried again at the next load");
            kept = null;
            return false;
        }

        /// <summary>Step 2: Volumetric Weather's built-in "(new defaults)" picked. False: logged, tried again at the next load.</summary>
        private static bool PickNewDefaults(Api api)
        {
            string newDefaults = api.NewDefaults;
            if (newDefaults != null && api.Select(newDefaults))
                return true;

            Log.Warn("profiles: Volumetric Weather: its \"(new defaults)\" could not be picked; no Light and Shade profile made" +
                     " (tried again at the next load)");
            return false;
        }

        private const string RealGlassResource = "RealLight.Resources.RealGlass-RealLight.xml";

        /// <summary>A Real Glass "Light and Shade.xml" Light and Shade wrote (an earlier try whose pick failed): byte for byte.</summary>
        private static bool IsOurs(string path)
        {
            byte[] ours = Resource(RealGlassResource), there = File.ReadAllBytes(path);
            if (ours.Length != there.Length)
                return false;
            for (int i = 0; i < ours.Length; i++)
            {
                if (ours[i] != there[i])
                    return false;
            }

            return true;
        }
        /// <summary>
        /// "(new defaults)" is the pick already: saved as "Light and Shade" (VW's own Add, so every row is the installed
        /// version's default in its own format), the look rows written in, picked again (Select reads the file anew).
        /// </summary>
        private static bool MakeWeather(Api api, string path)
        {
            string error;
            if (!api.Add(Profile, out error))
            {
                Log.Warn("profiles: Volumetric Weather: \"(new defaults)\" could not be saved as '" + Profile + "' (" + error + ")");
                return false;
            }

            string text = File.ReadAllText(path);
            var missing = new List<string>();
            int set = 0;
            text = SetRows(text, missing, ref set);

            File.WriteAllText(path, text, new UTF8Encoding(false));
            Log.Msg("profiles: Volumetric Weather: '" + Profile + "' = \"(new defaults)\" + " + set + " look rows" +
                    (missing.Count > 0 ? " (not in this version: " + string.Join(", ", missing.ToArray()) + ")" : ""));

            return api.Select(Profile);
        }

        /// <summary>Each look row's element in a VW profile's text set to Light and Shade's value (pure).</summary>
        internal static string SetRows(string text, List<string> missing, ref int set)
        {
            for (int i = 0; i < WeatherLook.GetLength(0); i++)
            {
                string name = WeatherLook[i, 0];
                var element = new Regex("<" + name + ">[^<]*</" + name + ">");
                if (!element.IsMatch(text))
                {
                    missing.Add(name);
                    continue;
                }

                text = element.Replace(text, "<" + name + ">" + WeatherLook[i, 1] + "</" + name + ">", 1);
                set++;
            }

            return text;
        }

        /// <summary><paramref name="name"/>, or with " 2", " 3"... after it: no profile of that name, any case, nor a file.</summary>
        private static string Unique(Api api, string name)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string listed in api.List())
                taken.Add(listed);

            for (int n = 1; ; n++)
            {
                string candidate = n == 1 ? name : name + " " + n;
                if (!taken.Contains(candidate) && !File.Exists(Path.Combine(api.Folder, candidate + ".xml")))
                    return candidate;
            }
        }

        private static byte[] Resource(string name)
        {
            using (Stream stream = typeof(SisterProfiles).Assembly.GetManifestResourceStream(name))
            {
                if (stream == null)
                    throw new InvalidOperationException(name + " is not embedded");
                var bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int n = stream.Read(bytes, read, bytes.Length - read);
                    if (n <= 0)
                        break;
                    read += n;
                }

                return bytes;
            }
        }

        /// <summary>The other mod's static Profiles class, by reflection.</summary>
        private sealed class Api
        {
            private Type _type;
            private MethodInfo _select, _add, _list;

            public static Api Of(Type type)
            {
                if (type == null)
                    return null;

                const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static;
                var api = new Api
                {
                    _type = type,
                    _select = type.GetMethod("Select", Flags, null, new[] { typeof(string) }, null),
                    _add = type.GetMethod("Add", Flags, null, new[] { typeof(string), typeof(string).MakeByRefType() }, null),
                    _list = type.GetMethod("List", Flags, null, Type.EmptyTypes, null),
                };

                if (api._select == null || api._add == null || api._list == null ||
                    type.GetProperty("Folder", Flags) == null || type.GetProperty("Selected", Flags) == null ||
                    type.GetProperty("HasUnsavedChanges", Flags) == null)
                    return null;

                return api;
            }

            private object Get(string property)
            {
                PropertyInfo info = _type.GetProperty(property, BindingFlags.Public | BindingFlags.Static);
                return info != null ? info.GetValue(null, null) : null;
            }

            public string Folder { get { return Get("Folder") as string; } }
            public string Selected { get { return Get("Selected") as string; } }
            public bool HasUnsavedChanges { get { return Get("HasUnsavedChanges") as bool? ?? true; } }

            /// <summary>Real Glass: no profile picked and the look is the mod's defaults (nothing to keep).</summary>
            public bool LookIsDefaults { get { return Get("LookIsDefaults") as bool? ?? false; } }

            /// <summary>Volumetric Weather: a built-in profile is the pick.</summary>
            public bool BuiltInPicked { get { return Get("BuiltInPicked") as bool? ?? false; } }

            /// <summary>Volumetric Weather's built-in "(new defaults)", or null.</summary>
            public string NewDefaults
            {
                get
                {
                    FieldInfo field = _type.GetField("NewDefaults", BindingFlags.Public | BindingFlags.Static);
                    return field != null ? field.GetValue(null) as string : null;
                }
            }

            public bool Select(string name)
            {
                return (bool)_select.Invoke(null, new object[] { name });
            }

            public bool Add(string name, out string error)
            {
                var args = new object[] { name, null };
                bool ok = (bool)_add.Invoke(null, args);
                error = args[1] as string;
                return ok;
            }

            public IEnumerable<string> List()
            {
                var list = _list.Invoke(null, null) as IEnumerable;
                if (list == null)
                    yield break;
                foreach (object o in list)
                {
                    if (o is string)
                        yield return (string)o;
                }
            }
        }
    }
}
