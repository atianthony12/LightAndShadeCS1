using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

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
    /// run), per mod: nothing when the mod is not enabled (tried again at the next load) or its flag
    /// (Settings.RealGlassProfileSet / WeatherProfileSet) is set. Otherwise:
    ///   1. the player's look is KEPT first: when it is in no profile, or its profile has unsaved changes, it is saved as a
    ///      new profile "Before Light and Shade" (Add; a number after it if taken). A failed save stops here, nothing changed.
    ///   2. Volumetric Weather: its built-in "(new defaults)" is picked first, so it lets go of any file ("Light and Shade.xml"
    ///      among them) before step 3 touches the folder.
    ///   3. a "Light and Shade.xml" already in the folder: Light and Shade's own from a try that did not finish is written over; any
    ///      other (the author's own of 2026-11-19, a player's) is renamed "Light and Shade old".
    ///   4. Each mod's profile is the author's own "Default" profile, byte for byte (the author, 2026-12-04: "make the
    ///      Default profile the Light and Shade profile for Volumetric Weather"), embedded and written, then picked:
    ///      Resources/Profiles/RealGlass-RealLight.xml (Real Glass) and VolumetricClouds-RealLight.xml (Volumetric
    ///      Weather, its file of 2026-11-30: volumetric fog ON, as the author plays). Until 2026-12-04 Volumetric
    ///      Weather's was "(new defaults)" with only the author's 48 colour and brightness rows written in.
    ///   5. picked: the flag is set, never again, whatever the player picks after. Not picked: tried again at the next load.
    ///      "Reset all" keeps the flags (SettingsCatalog.ResetAll); only deleting LightAndShade.xml (or the line) brings it back.
    /// Nothing is put back when Light and Shade goes: the player picks "Before Light and Shade" (README says so).
    /// Every step logged ("profiles: ..."); any failure leaves the other mod as it is and Light and Shade running.
    /// </remarks>
    internal static class SisterProfiles
    {
        public const string Profile = "Light and Shade";
        private const string Before = "Before Light and Shade";
        private const string Old = "Light and Shade old";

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
                Run("Real Glass", "realglass", "RealGlass.Profiles", Settings.RealGlassProfileSet, false);
            }
            catch (Exception e)
            {
                Log.Error("profiles: Real Glass's threw; it is left as it is", e);
            }

            try
            {
                Run("Volumetric Weather", "volumetricclouds", "VolumetricClouds.Profiles", Settings.WeatherProfileSet, true);
            }
            catch (Exception e)
            {
                Log.Error("profiles: Volumetric Weather's threw; it is left as it is", e);
            }
        }

        private static void Run(string mod, string assembly, string typeName, BoolSetting done, bool weather)
        {
            if (done == null || done.value)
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
            string previous = api.Selected ?? string.Empty;

            // 1. The player's look kept.
            bool keep = previous.Length == 0
                ? (weather ? !api.BuiltInPicked : !api.LookIsDefaults)
                : api.HasUnsavedChanges;
            if (weather && api.BuiltInPicked && !api.HasUnsavedChanges)
                keep = false;

            string kept = null;
            if (keep)
            {
                kept = Unique(api, Before);
                string error;
                if (!api.Add(kept, out error))
                {
                    Log.Warn("profiles: " + mod + ": the player's look could not be kept as '" + kept + "' (" + error +
                             "); nothing changed, tried again at the next load");
                    return;
                }
            }

            // 2. Volumetric Weather lets go of any file first: "(new defaults)" picked.
            if (weather)
            {
                string newDefaults = api.NewDefaults;
                if (newDefaults == null || !api.Select(newDefaults))
                {
                    Log.Warn("profiles: Volumetric Weather: its \"(new defaults)\" could not be picked; no Light and Shade profile made" +
                             " (tried again at the next load)");
                    return;
                }
            }

            // 3. A "Light and Shade.xml" already there: one of Light and Shade's own (an earlier try that did not finish) is written
            //    over; any other (the author's, a player's) is kept under another name.
            string path = Path.Combine(folder, Profile + ".xml");
            string resource = weather ? WeatherResource : RealGlassResource;
            string renamed = null;
            if (File.Exists(path))
            {
                if (IsOurs(path, resource))
                {
                    File.Delete(path);
                }
                else
                {
                    renamed = Unique(api, Old);
                    File.Move(path, Path.Combine(folder, renamed + ".xml"));
                }
            }

            // 4. The author's Default, written and picked (Select reads the file).
            File.WriteAllBytes(path, Resource(resource));
            bool picked = api.Select(Profile);

            // 5. Once picked, never again (whatever the player picks after); a failure is tried again at the next load.
            if (picked)
            {
                done.value = true;
                SettingsXml.SaveNow();
            }

            Log.Msg("profiles: " + mod + " " + (picked ? "now on '" + Profile + "'" : "NOT switched (see its log; tried again at the next load)") +
                    " -- was " + (previous.Length > 0 ? "'" + previous + "'" : "no profile") +
                    (kept != null ? "; the look before kept as '" + kept + "'" : "; the look before is in its profile already") +
                    (renamed != null ? "; an older " + Profile + ".xml renamed '" + renamed + "'" : "") +
                    (picked ? ". Done once: never again." : "."));
        }

        private const string RealGlassResource = "RealLight.Resources.RealGlass-RealLight.xml";
        private const string WeatherResource = "RealLight.Resources.VolumetricClouds-RealLight.xml";

        /// <summary>A "Light and Shade.xml" Light and Shade wrote (an earlier try whose pick failed): the embedded profile, byte for byte.</summary>
        private static bool IsOurs(string path, string resource)
        {
            byte[] ours = Resource(resource), there = File.ReadAllBytes(path);
            if (ours.Length != there.Length)
                return false;
            for (int i = 0; i < ours.Length; i++)
            {
                if (ours[i] != there[i])
                    return false;
            }

            return true;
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
