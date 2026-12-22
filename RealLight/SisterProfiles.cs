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
    ///
    /// VOLUMETRIC WEATHER 1.7 AND LATER (the author, 2026-12-22: "instead of making a new profile, if the mod detects L&S is
    /// installed, mod defaults becomes" this look; "People already on the L&S profile or their own custom profile or even
    /// unsaved profile, let them keep their profile, only the mod defaults are affected"): its own defaults have this look under
    /// this mod's sky (<see cref="HasOwnDefaults"/>, <see cref="WeatherLink"/>), so NO profile is made there any more, nothing is
    /// picked, and no look kept as "Before Light and Shade". A profile made before stays, with the split below put in once.
    /// All the steps above are for 1.6.1 and older.
    ///
    /// THE SPLIT (Volumetric Weather 1.7, 2026-12-15; <see cref="WeatherSplit"/>, <see cref="UpdateSplit"/>): by day VW can
    /// give its clouds' shade less of the light Light and Shade's sky lends them, so they keep their detail, but that makes
    /// them darker, so the profile's clouds have to be brighter. Both go in together: the mark CloudsForLightAndShade, which
    /// VW reads and acts on, and the brighter rows. A VW without the mark (1.6.1) gets neither, and VW without this profile
    /// (the player updated only VW, or has their own profile) splits nothing: whichever mod updates first, no sky changes.
    ///   - a profile made before: changed ONCE (WeatherProfileSplit), in place and only those rows, and only while its three
    ///     brightness rows are still the ones Light and Shade wrote. With unsaved changes on it: at a later load. The same
    ///     change brings what VW 1.7 moved in its own defaults (<see cref="WeatherMoved"/>).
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
        /// Three of them change again on a VW with the split (<see cref="WeatherSplit"/>).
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

        /// <summary>The mark Volumetric Weather 1.7 reads: this look's clouds are lit for Light and Shade's sky.</summary>
        internal const string SplitMark = "CloudsForLightAndShade";

        /// <summary>
        /// On a Volumetric Weather that knows <see cref="SplitMark"/>, over <see cref="WeatherLook"/>: the mark, and the three
        /// rows that go with it (picked 2026-12-10 on VW's cloud bench against real-life ratios, then by the author in the
        /// game; checked again 2026-12-22 on VW 1.7's new clouds, Auto and Classic; tools\sister-profiles\vw-light-and-shade-2026-12-10.xml). Without the mark they wash the clouds out.
        /// VW 1.7's own defaults under this mod's sky hold the same (its LightAndShadeDefaults.Rows): change both together.
        /// </summary>
        internal static readonly string[,] WeatherSplit =
        {
            { "CloudLight", "300" }, { "CloudLightOvercast", "200" }, { "LightInsideClouds", "100" },
            { SplitMark, "true" },
        };

        /// <summary>
        /// What Volumetric Weather 1.7 moved in its own defaults, as a profile made by 0.1.2 to 0.1.4 holds it, and as those
        /// defaults have it now (2026-12-22): its soft horizon in place of clouds curving down to it under an overcast
        /// sky, and its distant clouds on. Put in with <see cref="WeatherSplit"/>, all of them or none: one that is different is
        /// the player's own choice. Name, before, now.
        /// </summary>
        internal static readonly string[,] WeatherMoved =
        {
            { "CurvedCloudsOvercast", "150", "0" }, { "CurvedCloudsSunsetOvercast", "150", "0" },
            { "CurvedCloudsNightOvercast", "150", "0" }, { "DynamicDistantClouds", "false", "true" },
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
            BoolSetting update = Settings.WeatherProfileOf012, split = Settings.WeatherProfileSplit;
            if (done == null || (weather && (update == null || split == null)))
                return;
            if (done.value && (!weather || (update.value && split.value)))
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

            // Volumetric Weather 1.7 and later: its own defaults have this look.
            bool own = weather && HasOwnDefaults(found);

            // Made already: the split's rows once (1.7); before 1.7, one by 0.1.0 / 0.1.1 made again once (0.1.2).
            if (done.value)
            {
                if (own)
                    UpdateSplit(api, folder, update, split);
                else if (!update.value)
                    UpdateWeather(api, folder, update, split);
                else
                    Log.Msg("profiles: Volumetric Weather " + found.GetName().Version + " lights its clouds under Light and Shade's sky " +
                            "the older way: its '" + Profile + "' profile stays as it is until a version with " + SplitMark + " (1.7)");
                return;
            }

            if (own)
            {
                Log.Msg("profiles: Volumetric Weather " + found.GetName().Version + " has this look in its own defaults under Light and " +
                        "Shade's sky: no profile is made there, and the sky the player has is theirs");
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

        /// <summary>
        /// True when this Volumetric Weather has this look in its own defaults under this mod's sky (1.7 and later); it knows
        /// <see cref="SplitMark"/> too then.
        /// </summary>
        internal static bool HasOwnDefaults(Assembly weather)
        {
            Type profiles = weather.GetType("VolumetricClouds.Profiles");
            return profiles != null && profiles.GetProperty("HasLightAndShadeDefaults", BindingFlags.Public | BindingFlags.Static) != null;
        }

        /// <summary>
        /// The split's rows put once into the "Light and Shade" an earlier version made (see the class). Only that file: the player's pick
        /// and their sky change only when it is the pick, and then all of it at once. <paramref name="split"/> is set once it
        /// is done or has nothing to do.
        /// </summary>
        private static void UpdateSplit(Api api, string folder, BoolSetting update, BoolSetting split)
        {
            string path = Path.Combine(folder, Profile + ".xml");
            string text = File.Exists(path) ? File.ReadAllText(path) : null;
            bool ours = string.Equals(api.Selected ?? string.Empty, Profile, StringComparison.OrdinalIgnoreCase);

            string why = null, marked = null;
            if (text == null)
                why = "there is none (the player removed it)";
            else
                marked = MarkSplit(text, out why);

            if (marked == null)
            {
                update.value = split.value = true;
                SettingsXml.SaveNow();
                Log.Msg("profiles: Volumetric Weather: the '" + Profile + "' profile is not changed for its new cloud light: " + why +
                        ". Done once: never again.");
                return;
            }

            // Picking the file again would throw the player's unsaved changes away.
            if (ours && api.HasUnsavedChanges)
            {
                Log.Msg("profiles: Volumetric Weather: '" + Profile + "' is to take its new cloud light, but has unsaved changes: " +
                        "tried again at the next load");
                return;
            }

            File.WriteAllText(path, marked, new UTF8Encoding(false));
            if (ours && !api.Select(Profile))
            {
                File.WriteAllText(path, text, new UTF8Encoding(false));
                Log.Warn("profiles: Volumetric Weather: the changed '" + Profile + "' could NOT be picked again (see its log); " +
                         "put back as it was, tried again at the next load");
                return;
            }

            update.value = split.value = true;
            SettingsXml.SaveNow();
            Log.Msg("profiles: Volumetric Weather: '" + Profile + "' now has " + SplitMark + " and the cloud brightness that goes with it" +
                    (ours ? "; it is the pick" : "; '" + api.Selected + "' stays the pick, its sky as it was") +
                    ". Done once: never again.");
        }

        /// <summary>
        /// A "Light and Shade" profile's text with <see cref="WeatherSplit"/> in it, the mark added where the file was written
        /// by a version without it; null, and why, when it has the mark set or its three rows are no longer
        /// <see cref="WeatherLook"/>'s (the player's own brightness). Nothing else in the text changes (pure).
        /// </summary>
        internal static string MarkSplit(string text, out string why)
        {
            why = null;
            if (text.Contains("<" + SplitMark + ">true</" + SplitMark + ">"))
            {
                why = "it has it already";
                return null;
            }

            for (int i = 0; i < WeatherSplit.GetLength(0); i++)
            {
                string name = WeatherSplit[i, 0];
                for (int k = 0; k < WeatherLook.GetLength(0); k++)
                {
                    if (WeatherLook[k, 0] == name && !text.Contains("<" + name + ">" + WeatherLook[k, 1] + "</" + name + ">"))
                    {
                        why = "its " + name + " is the player's own";
                        return null;
                    }
                }
            }

            if (text.IndexOf("<" + SplitMark + ">", StringComparison.Ordinal) < 0)
            {
                int end = text.LastIndexOf("</", StringComparison.Ordinal);
                if (end < 0)
                {
                    why = "it is not a profile file";
                    return null;
                }

                text = text.Insert(end, "  <" + SplitMark + ">false</" + SplitMark + ">" + (text.Contains("\r\n") ? "\r\n" : "\n"));
            }

            int set = 0;
            text = SetRows(text, WeatherSplit, new List<string>(), ref set);

            for (int i = 0; i < WeatherMoved.GetLength(0); i++)
            {
                if (!text.Contains("<" + WeatherMoved[i, 0] + ">" + WeatherMoved[i, 1] + "</" + WeatherMoved[i, 0] + ">"))
                    return text;
            }

            for (int i = 0; i < WeatherMoved.GetLength(0); i++)
                text = text.Replace("<" + WeatherMoved[i, 0] + ">" + WeatherMoved[i, 1] + "</", "<" + WeatherMoved[i, 0] + ">" + WeatherMoved[i, 2] + "</");
            return text;
        }

        /// <summary>The 0.1.2 update (see the class). <paramref name="update"/> is set once it is done or has nothing to do.</summary>
        private static void UpdateWeather(Api api, string folder, BoolSetting update, BoolSetting split)
        {
            string path = Path.Combine(folder, Profile + ".xml");
            if (!File.Exists(path))
            {
                split.value = true;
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
            text = SetRows(text, WeatherLook, missing, ref set);

            File.WriteAllText(path, text, new UTF8Encoding(false));
            Log.Msg("profiles: Volumetric Weather: '" + Profile + "' = \"(new defaults)\" + " + set + " look rows" +
                    (missing.Count > 0 ? " (not in this version: " + string.Join(", ", missing.ToArray()) + ")" : ""));

            return api.Select(Profile);
        }

        /// <summary>The element of each of <paramref name="rows"/> in a VW profile's text set to its value there (pure).</summary>
        internal static string SetRows(string text, string[,] rows, List<string> missing, ref int set)
        {
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                string name = rows[i, 0];
                var element = new Regex("<" + name + ">[^<]*</" + name + ">");
                if (!element.IsMatch(text))
                {
                    missing.Add(name);
                    continue;
                }

                text = element.Replace(text, "<" + name + ">" + rows[i, 1] + "</" + name + ">", 1);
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
