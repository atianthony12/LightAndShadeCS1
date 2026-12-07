using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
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
    ///   3. a "Light and Shade.xml" already in the folder: Light and Shade's own from a try that did not finish is written over; any
    ///      other (a player's) is renamed "Light and Shade old".
    ///   4. Real Glass: Resources/Profiles/RealGlass-RealLight.xml (the author's Default, byte for byte) written and picked.
    ///      Volumetric Weather (<see cref="MakeWeather"/>): "(new defaults)" saved as "Light and Shade" (Add: every row the
    ///      installed version's own default, in its own format), then ONLY the brightness rows (<see cref="WeatherBrightness"/>)
    ///      written in, then picked again. The author, 2026-12-07: "We'll do a profile instead based on the new defaults, with
    ///      just the brightness adjusted" -- 0.1.0's profile (the author's whole Default: volumetric fog, dynamic fog, dynamic
    ///      distant clouds, more and denser clouds) cost players too much.
    ///   5. picked: the flag is set, never again, whatever the player picks after. Not picked: tried again at the next load.
    ///      "Reset all" keeps the flags (SettingsCatalog.ResetAll); only deleting LightAndShade.xml (or the line) brings it back.
    /// Nothing is put back when Light and Shade goes: the player picks "Before Light and Shade" (README says so).
    ///
    /// THE 0.1.0 MIGRATION (Volumetric Weather; <see cref="MigrateWeather"/>): 0.1.0 wrote the author's whole Default as
    /// "Light and Shade" and set WeatherProfileSet. While WeatherProfileLean is not set, a "Light and Shade.xml" that is
    /// STILL 0.1.0's file byte for byte (<see cref="Profile010Sha256"/>; a player who saved over it keeps theirs) is renamed
    /// "Light and Shade 0.1.0" (kept for whoever liked it) and the lean profile is made in its place:
    ///   - picked (the usual case): unsaved changes kept as "Before Light and Shade" first; the player ends on the lean one.
    ///   - another profile picked, with no unsaved changes: the lean one is made, then the player's own pick is picked
    ///     again, so their sky is as it was.
    ///   - no profile picked, or unsaved changes on another: nothing now (their sky could not be put back); tried again
    ///     at the next load.
    /// No such file (renamed, removed, saved over): nothing to do, the flag is set.
    /// Every step logged ("profiles: ..."); any failure leaves the other mod as it is and Light and Shade running.
    /// </remarks>
    internal static class SisterProfiles
    {
        public const string Profile = "Light and Shade";
        private const string Before = "Before Light and Shade";
        private const string Old = "Light and Shade old";
        private const string Profile010 = "Light and Shade 0.1.0";

        /// <summary>
        /// SHA-256 of the Volumetric Weather profile 0.1.0 wrote (its embedded RealLight.Resources.VolumetricClouds-RealLight.xml,
        /// 22526 bytes: the author's Default of 2026-11-30, CRLF; read from the released DLL C46544CB on 2026-12-07).
        /// </summary>
        private const string Profile010Sha256 = "1B88756653C8F72B4F4F36685079804FF9C481BCA40451DA7CFF9A31E88EDB49";

        /// <summary>
        /// Volumetric Weather: the ONLY rows Light and Shade's profile changes from "(new defaults)", at the values of the
        /// author's Default profile (2026-11-30, as that file writes them): the clouds' brightness, the light inside them, the
        /// sunset light, the glow under them at night, the rain curtains' brightness and the fog's brightness (the fog itself
        /// stays the defaults': off). No switch, amount, density, shape, colour or tint. A row the installed version does not
        /// write is skipped (logged).
        /// </summary>
        internal static readonly string[,] WeatherBrightness =
        {
            { "CloudLight", "200" }, { "CloudLightSunset", "185" }, { "CloudLightNight", "65" },
            { "CloudLightOvercast", "60" }, { "CloudLightSunsetOvercast", "40" }, { "CloudLightNightOvercast", "40" },
            { "LightInsideClouds", "75" }, { "LightInsideCloudsSunset", "70" }, { "LightInsideCloudsNight", "70" },
            { "LightInsideCloudsOvercast", "100" }, { "LightInsideCloudsSunsetOvercast", "165" }, { "LightInsideCloudsNightOvercast", "115" },
            { "SunsetLight", "120" },
            { "NightGlow", "80" },
            { "RainCurtainLight", "30" }, { "RainCurtainLightSunset", "30" }, { "RainCurtainLightNight", "30" },
            { "FogBrightness", "80" }, { "FogBrightnessSunset", "55" }, { "FogBrightnessNight", "20" },
            { "FogBrightnessOvercast", "65" }, { "FogBrightnessSunsetOvercast", "60" }, { "FogBrightnessNightOvercast", "20" },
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
            BoolSetting lean = Settings.WeatherProfileLean;
            if (done == null || (weather && lean == null))
                return;
            if (done.value && (!weather || lean.value))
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

            // 0.1.0 made its whole-Default profile already: moved over to the lean one (once).
            if (done.value)
            {
                MigrateWeather(api, folder, lean);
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

            // 3. A "Light and Shade.xml" already there: one of Light and Shade's own (an earlier try that did not finish) is
            //    written over; any other (a player's) is kept under another name.
            string path = Path.Combine(folder, Profile + ".xml");
            string renamed = null;
            if (File.Exists(path))
            {
                if (IsOurs(path, weather))
                {
                    File.Delete(path);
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
                    lean.value = true;
                SettingsXml.SaveNow();
            }

            Log.Msg("profiles: " + mod + " " + (picked ? "now on '" + Profile + "'" : "NOT switched (see its log; tried again at the next load)") +
                    " -- was " + (previous.Length > 0 ? "'" + previous + "'" : "no profile") +
                    (kept != null ? "; the look before kept as '" + kept + "'" : "; the look before is in its profile already") +
                    (renamed != null ? "; an older " + Profile + ".xml renamed '" + renamed + "'" : "") +
                    (picked ? ". Done once: never again." : "."));
        }

        /// <summary>The 0.1.0 migration (see the class). <paramref name="lean"/> is set once it is done or has nothing to do.</summary>
        private static void MigrateWeather(Api api, string folder, BoolSetting lean)
        {
            string path = Path.Combine(folder, Profile + ".xml");
            if (!File.Exists(path) || !Is010(path))
            {
                lean.value = true;
                SettingsXml.SaveNow();
                Log.Msg("profiles: Volumetric Weather: " + (File.Exists(path)
                            ? "'" + Profile + "' is not 0.1.0's file any more (saved over): left as the player has it"
                            : "no '" + Profile + "' profile from 0.1.0 is left") +
                        "; nothing to move over. Done once: never again.");
                return;
            }

            string previous = api.Selected ?? string.Empty;
            bool ours = string.Equals(previous, Profile, StringComparison.OrdinalIgnoreCase);
            bool unsaved = api.HasUnsavedChanges;

            // Another pick that could not be put back exactly: nothing now.
            if (!ours && (previous.Length == 0 || unsaved))
            {
                Log.Msg("profiles: Volumetric Weather: 0.1.0's '" + Profile + "' is to be replaced by the lighter one, but the sky now is " +
                        (previous.Length == 0 ? "in no profile" : "'" + previous + "' with unsaved changes") +
                        " and could not be put back after: tried again at the next load");
                return;
            }

            string kept = null;
            if (ours && unsaved && !Keep(api, "Volumetric Weather", out kept))
                return;

            if (!PickNewDefaults(api))
                return;

            string renamed = Unique(api, Profile010);
            string renamedPath = Path.Combine(folder, renamed + ".xml");
            File.Move(path, renamedPath);

            if (!MakeWeather(api, path))
            {
                // Put back as it was (0.1.0's file under its name, the player's pick), so the next load tries again.
                bool restored = PickNewDefaults(api);
                if (restored)
                {
                    if (File.Exists(path))
                        File.Delete(path);
                    File.Move(renamedPath, path);
                    restored = api.Select(kept ?? previous);
                }

                Log.Warn("profiles: Volumetric Weather: the lighter '" + Profile + "' could NOT be made (see its log); " +
                         (restored ? "0.1.0's put back and '" + (kept ?? previous) + "' picked again" : "0.1.0's left as '" + renamed + "'") +
                         "; tried again at the next load");
                return;
            }

            bool back = ours || api.Select(previous);
            lean.value = true;
            SettingsXml.SaveNow();

            Log.Msg("profiles: Volumetric Weather: 0.1.0's '" + Profile + "' renamed '" + renamed + "'; '" + Profile +
                    "' made again from \"(new defaults)\" with only the brightness rows" +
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

        /// <summary>
        /// A "Light and Shade.xml" Light and Shade wrote (an earlier try whose pick failed): Real Glass's byte for byte; Volumetric
        /// Weather's with every brightness row at Light and Shade's value, or 0.1.0's file.
        /// </summary>
        private static bool IsOurs(string path, bool weather)
        {
            if (!weather)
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

            if (Is010(path))
                return true;

            string text = File.ReadAllText(path);
            for (int i = 0; i < WeatherBrightness.GetLength(0); i++)
            {
                string name = WeatherBrightness[i, 0];
                if (text.IndexOf("<" + name + ">" + WeatherBrightness[i, 1] + "</" + name + ">", StringComparison.Ordinal) < 0)
                    return false;
            }

            return true;
        }

        /// <summary>The file is 0.1.0's Volumetric Weather profile, byte for byte.</summary>
        private static bool Is010(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length != 22526)
                return false;

            byte[] hash;
            using (SHA256 sha = SHA256.Create())
                hash = sha.ComputeHash(bytes);
            return string.Equals(BitConverter.ToString(hash).Replace("-", ""), Profile010Sha256, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// "(new defaults)" is the pick already: saved as "Light and Shade" (VW's own Add, so every row is the installed
        /// version's default in its own format), the brightness rows written in, picked again (Select reads the file anew).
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
            Log.Msg("profiles: Volumetric Weather: '" + Profile + "' = \"(new defaults)\" + " + set + " brightness rows" +
                    (missing.Count > 0 ? " (not in this version: " + string.Join(", ", missing.ToArray()) + ")" : ""));

            return api.Select(Profile);
        }

        /// <summary>Each brightness row's element in a VW profile's text set to Light and Shade's value (pure).</summary>
        internal static string SetRows(string text, List<string> missing, ref int set)
        {
            for (int i = 0; i < WeatherBrightness.GetLength(0); i++)
            {
                string name = WeatherBrightness[i, 0];
                var element = new Regex("<" + name + ">[^<]*</" + name + ">");
                if (!element.IsMatch(text))
                {
                    missing.Add(name);
                    continue;
                }

                text = element.Replace(text, "<" + name + ">" + WeatherBrightness[i, 1] + "</" + name + ">", 1);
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
