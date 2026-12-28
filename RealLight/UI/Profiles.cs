using System;
using System.Collections.Generic;
using System.IO;
using ColossalFramework.IO;

namespace RealLight.UI
{
    /// <summary>
    /// PROFILES (0.1.2, the author: "it should behave how profiles behave in VW/RealGlass. If an update pushes changes to
    /// the default settings, and the user has custom settings, it shows (unsaved profile) and prompts the user to save or
    /// revert"): Volumetric Weather's Profiles.cs, rule for rule, on Light and Shade's settings. Picked on the Presets
    /// tab's profile bar (<see cref="ProfileBar"/>), in place of 0.1.1's Look row and its "User presets" / "Save preset
    /// as" rows.
    /// </summary>
    /// <remarks>
    /// THE MODEL (VW's): a profile is a SAVED look. Picking one puts its values in; what is changed after that belongs to
    /// the settings (LightAndShade.xml, as always) until "Save" writes it into the picked profile. "+" saves the settings
    /// as they are as a new profile and picks it; "-" deletes the picked one's file, the settings staying as they are.
    /// While the settings differ from the picked profile the bar says "Unsaved changes" (Save and Revert lit), and
    /// picking another profile then asks first: it would throw those changes away. With none picked the bar shows
    /// "(unsaved profile)".
    ///
    /// WHAT A PROFILE HOLDS: every row a look owns (LookPresets.Owns: the Lighting, Atmosphere and Post-FX tabs' rows
    /// but the quality tier's nine, plus the looks' hidden rows). The quality tier stays its own row, as VW's quality
    /// preset does. A file that lacks a row (one saved by 0.1.1, which held no hidden row) leaves that row as it is when
    /// picked, and the row never counts as unsaved -- unlike VW, where a missing row goes back to its default: a 0.1.1
    /// preset saved on Cinematic would otherwise lose Cinematic's sky. The day tone and the sunlit detail are 0 for a file without them (SettingsXml). Rows an old preset holds that no look owns (the
    /// tier's) are not put in. Save writes the whole set.
    ///
    /// THE BUILT-IN PROFILES: the looks, Natural and Cinematic (LookPresets), as VW's "(new defaults)" / "(old
    /// defaults)": picked like any profile, kept in &lt;Profile&gt; as "(natural)" / "(cinematic)" (names a player
    /// cannot make: ProfileName refuses a name in parentheses), shown as the looks' names. No file, cannot be saved
    /// over (Save names a new profile, as "+" does) nor deleted. A file in the folder with one of these names is not
    /// listed.
    ///
    /// Each profile is "LightAndShade presets\&lt;name&gt;.xml" beside the settings file: 0.1.1's user presets are
    /// these profiles now, untouched. The settings file stays the whole truth across a restart; &lt;Profile&gt; only
    /// names the pick. At startup the picked profile's file is READ, never applied: only to know whether the settings
    /// still match it. (VW also watches the picked file for hand edits each second; not here: a hand-edited profile is
    /// read again when picked.)
    ///
    /// THE UPDATE (SettingsXml's load, a file from before 0.1.2 has no &lt;Profile&gt;): the look the panel last showed
    /// becomes the pick, so a player who tuned rows on Natural sees Natural with "Unsaved changes" (Save keeps them as a
    /// new profile, Revert gives 0.1.2's Natural); one on Custom sees "(unsaved profile)". Nothing is thrown away.
    ///
    /// ERROR-PROOF: every file operation is caught, logged with the file and what was being done, and leaves the
    /// settings working.
    /// </remarks>
    public static class Profiles
    {
        /// <summary>The built-in Natural profile, as &lt;Profile&gt; keeps it. Never renamed.</summary>
        public const string NaturalId = "(natural)";

        /// <summary>The built-in Cinematic profile, as &lt;Profile&gt; keeps it. Never renamed.</summary>
        public const string CinematicId = "(cinematic)";

        /// <summary>The built-in profiles, in the list's order.</summary>
        public static readonly string[] BuiltIns = { NaturalId, CinematicId };

        private const string Extension = ".xml";

        public enum Status
        {
            /// <summary>No profile picked: the settings file alone.</summary>
            None,

            /// <summary>Picked, and what it holds known.</summary>
            Selected,

            /// <summary>Picked, but its file cannot be read: left alone until it can, or until Save.</summary>
            Unreadable,
        }

        /// <summary>The built-in profile in force (its id), null when the pick is a file or none.</summary>
        private static string _builtIn;

        private static Status _state;
        private static string _problem;

        /// <summary>
        /// The settings as they were last known to be kept -- in the picked profile (what picking it puts in) -- row by
        /// row as the looks hold values; null when they are kept nowhere (a profile gone, or unreadable). What "unsaved
        /// changes" is measured against. Kept when the pick is let go (Reset all).
        /// </summary>
        private static Dictionary<Row, float> _kept;

        private static string _lastListError;
        private static bool _loggedOddFile;
        private static bool _loggedBuiltInFile;

        /// <summary>0.1.1's user presets' folder, beside LightAndShade.xml.</summary>
        public static string Folder
        {
            get { return Path.Combine(DataLocation.localApplicationData, MyPresets.FolderName); }
        }

        /// <summary>The picked profile's name (a built-in one's id); empty for none.</summary>
        public static string Selected
        {
            get { return Settings.Profile != null ? Settings.Profile.value : string.Empty; }
        }

        public static Status State
        {
            get { return _state; }
        }

        /// <summary>A built-in profile is the pick.</summary>
        public static bool BuiltInPicked
        {
            get { return _builtIn != null; }
        }

        /// <summary>One of the built-in profiles, by any case.</summary>
        public static bool IsBuiltIn(string name)
        {
            return BuiltInOf(name) != null;
        }

        /// <summary>The built-in profile a name is, by any case, as its id is written; null for any other.</summary>
        private static string BuiltInOf(string name)
        {
            foreach (string id in BuiltIns)
            {
                if (ProfileName.Same(name, id))
                    return id;
            }

            return null;
        }

        private static int LookOf(string id)
        {
            switch (BuiltInOf(id))
            {
                case CinematicId: return Settings.LookCinematic;
                default: return Settings.LookNatural;
            }
        }

        /// <summary>The built-in profile of a look; null for Custom.</summary>
        public static string IdOf(int look)
        {
            if (look == Settings.LookNatural) return NaturalId;
            if (look == Settings.LookCinematic) return CinematicId;
            return null;
        }

        /// <summary>The name the list shows for a pick: a built-in profile's look name in the player's language.</summary>
        public static string Shown(string name)
        {
            switch (BuiltInOf(name))
            {
                case NaturalId: return Localization.Get("Look.Natural");
                case CinematicId: return Localization.Get("Look.Cinematic");
                default: return name;
            }
        }

        /// <summary>
        /// The settings are not what the picked profile holds -- or, with none picked, kept nowhere: what lights up Save,
        /// and what picking a profile would throw away.
        /// </summary>
        public static bool HasUnsavedChanges
        {
            get
            {
                if (_kept == null)
                    return true;

                foreach (KeyValuePair<Row, float> pair in _kept)
                {
                    if (!LookPresets.RowHolds(pair.Key, pair.Value))
                        return true;
                }

                return false;
            }
        }

        /// <summary>
        /// What a row's reset icon puts back: the value the picked profile holds for it (VW's rule: "reset the setting
        /// back to how it is in the user's profile"); false with none picked, its file unreadable, or a row it does not
        /// hold -- the look's then (LookPresets.ResetTarget).
        /// </summary>
        public static bool KeptValueOf(Row row, out float value)
        {
            value = 0f;
            if (_state != Status.Selected || Selected.Length == 0 || _kept == null || row == null)
                return false;

            foreach (KeyValuePair<Row, float> pair in _kept)
            {
                if ((row.Float != null && pair.Key.Float == row.Float) || (row.Bool != null && pair.Key.Bool == row.Bool) ||
                    (row.Int != null && pair.Key.Int == row.Int))
                {
                    value = pair.Value;
                    return true;
                }
            }

            return false;
        }

        public static string PathOf(string name)
        {
            return Path.Combine(Folder, name + Extension);
        }

        /// <summary>For the log: which profile, and whether the settings still match it.</summary>
        public static string Describe()
        {
            switch (_state)
            {
                case Status.Selected:
                    return "'" + Selected + "'" + (HasUnsavedChanges ? " (the settings have changes not saved in it)" : "");
                case Status.Unreadable:
                    return "'" + Selected + "' (its file cannot be read: " + _problem + ")";
                default:
                    return "none" + (HasUnsavedChanges ? " (unsaved profile)" : "");
            }
        }

        // ---- the folder ------------------------------------------------------------------------

        /// <summary>
        /// Every profile in the folder, by name, sorted without regard to case; empty when there is no folder yet. Never
        /// throws: a folder that cannot be read is logged (once per reason) and lists nothing.
        /// </summary>
        public static List<string> List()
        {
            var names = new List<string>();

            try
            {
                if (!Directory.Exists(Folder))
                    return names;

                foreach (string path in Directory.GetFiles(Folder, "*" + Extension))
                {
                    // "*.xml" also matches "a.xmlx" on Windows (its rule for three-letter extensions).
                    if (!string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string name = Path.GetFileNameWithoutExtension(path);
                    if (!ProfileName.IsListable(name))
                    {
                        if (!_loggedOddFile)
                        {
                            _loggedOddFile = true;
                            Log.Msg("profiles: '" + TextCut.Whole(Path.GetFileName(path)) + "' in " + Folder + " is not listed: its name is " +
                                    "empty, starts or ends with a space, holds a control character or half of a character, " +
                                    "and could not be kept as the picked profile (rename the file)");
                        }

                        continue;
                    }

                    if (IsBuiltIn(name))
                    {
                        if (!_loggedBuiltInFile)
                        {
                            _loggedBuiltInFile = true;
                            Log.Msg("profiles: '" + Path.GetFileName(path) + "' in " + Folder + " is not listed: " + name +
                                    " is a built-in profile's name (rename the file to see it)");
                        }

                        continue;
                    }

                    names.Add(name);
                }

                _lastListError = null;
            }
            catch (Exception e)
            {
                if (e.Message != _lastListError)
                {
                    _lastListError = e.Message;
                    Log.Warn("profiles: could not list " + Folder + ": " + e.Message);
                }
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        /// <summary>The name as the folder spells it, when a profile of that name is there; else null.</summary>
        private static string Listed(string name)
        {
            foreach (string listed in List())
            {
                if (ProfileName.Same(listed, name))
                    return listed;
            }

            return null;
        }

        // ---- the player's clicks ---------------------------------------------------------------

        /// <summary>
        /// Picks a profile from the list: every value it holds is put in, and the settings file records the pick. False
        /// when its file cannot be read, and then nothing has changed; the log says why. Never throws. Asking first about
        /// unsaved changes is the bar's business.
        /// </summary>
        public static bool Select(string name)
        {
            try
            {
                return IsBuiltIn(name) ? SelectBuiltIn(name, "picked in the panel") : SelectFrom(name, "picked in the panel");
            }
            catch (Exception e)
            {
                Log.Error("profile: picking '" + name + "' failed; the settings are left as they are", e);
                return false;
            }
        }

        /// <summary>A look's built-in profile: the look put in (LookPresets.Apply: every row it owns, each hook run).</summary>
        private static bool SelectBuiltIn(string name, string how)
        {
            if (Settings.Profile == null || Settings.Look == null)
                return false;

            string id = BuiltInOf(name) ?? NaturalId;
            int look = LookOf(id);
            string previous = Selected;

            Settings.Look.value = look;
            LookPresets.Apply();

            Settings.Profile.value = id;
            _builtIn = id;
            _state = Status.Selected;
            _problem = null;
            _kept = LookPresets.ValuesOf(look);

            Log.Msg("profile: picked " + id + " (" + how +
                    (previous.Length > 0 && previous != id ? "; was '" + previous + "'" + (IsBuiltIn(previous) ? "" : ", its file kept") : "") +
                    "); the quality tier and what a profile does not carry are left as they are");

            SettingsXml.SaveNow();
            SettingsCatalog.RefreshAllUIs();
            return true;
        }

        /// <summary>
        /// Lets the picked profile go. No value changes and its file stays: the settings file alone runs things. The
        /// caller saves.
        /// </summary>
        public static void Detach(string why)
        {
            string previous = Selected;
            if (previous.Length == 0)
                return;

            LetGo();
            Log.Msg("profile: no profile picked (" + why + ")" +
                    (!IsBuiltIn(previous) ? "; '" + previous + "' keeps its file" : "") + "; the settings stay as they are");
        }

        /// <summary>
        /// "+": a new profile of the settings as they are now, which is then the picked one. False when the name cannot
        /// be used or the file cannot be written -- <paramref name="error"/> is then a sentence for the player -- and
        /// nothing has changed. Never throws.
        /// </summary>
        public static bool Add(string typed, out string error)
        {
            try
            {
                return AddAs(typed, "made with +", out error);
            }
            catch (Exception e)
            {
                error = Localization.Get("Profiles.Failed");
                Log.Error("profile: making '" + typed + "' failed", e);
                return false;
            }
        }

        /// <summary>
        /// "Save": the settings as they are now into the picked profile's file, over what it held -- over a file that
        /// cannot be read, too: the player's own click. False when none (or a built-in one) is picked or the file cannot
        /// be written; the log says why. Never throws.
        /// </summary>
        public static bool SaveSelected()
        {
            string name = Selected;
            if (name.Length == 0 || _builtIn != null)
                return false;

            string path = PathOf(name);
            try
            {
                List<string> changes = ChangesSinceKept();
                bool wasUnreadable = _state == Status.Unreadable;

                if (!Directory.Exists(Folder))
                    Directory.CreateDirectory(Folder);

                SettingsXml.WriteProfile(path, SettingsXml.ComposeProfile());
                _state = Status.Selected;
                _problem = null;
                _kept = CurrentValues();

                Log.Msg("profile: saved '" + name + "' (" + _kept.Count + " values, the settings as they are) -> " + path +
                        " -- " + (wasUnreadable ? "over a file that could not be read"
                                  : changes.Count == 0 ? "no value changed"
                                  : changes.Count + " changed since it was saved: " + Joined(changes)));
                return true;
            }
            catch (Exception e)
            {
                Log.Warn("profile: could not save '" + name + "' (" + path + "): " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// "Revert": the picked profile put back, the changes made since thrown away -- picking it again, as the list
        /// would. False when none is picked or its file cannot be read, and then nothing has changed. The button is the
        /// player's own "throw them away", so the bar asks nothing. Never throws.
        /// </summary>
        public static bool Revert()
        {
            string name = Selected;
            if (name.Length == 0 || _state != Status.Selected)
                return false;

            try
            {
                if (_builtIn != null)
                    return SelectBuiltIn(_builtIn, "Revert: its values put back");

                return SelectFrom(name, "Revert: its saved values put back");
            }
            catch (Exception e)
            {
                Log.Error("profile: reverting to '" + name + "' failed; the settings are left as they are", e);
                return false;
            }
        }

        /// <summary>
        /// "-": deletes a profile's file. When it is the picked one it is let go, and the settings stay as they are (kept
        /// nowhere now, unless they are a look exactly: then that look is the pick). False when the file cannot be
        /// deleted; the log says why. Never throws.
        /// </summary>
        public static bool Remove(string name)
        {
            try
            {
                if (!ProfileName.IsFileName(name) || IsBuiltIn(name))
                    return false;

                string path = PathOf(name);
                bool had = File.Exists(path);
                if (had)
                    File.Delete(path);

                bool wasPicked = ProfileName.Same(Selected, name);
                string now = null;
                if (wasPicked)
                {
                    LetGo();
                    _kept = null;
                    now = TakeMatchingBuiltIn();
                }

                Log.Msg("profile: " + (had ? "removed '" + name + "' (" + path + ")" : "'" + name + "' had no file left to remove (" + path + ")") +
                        (wasPicked ? (now != null ? "; the settings are " + now + ", which is now the pick" : "; no profile picked, the settings stay as they are") : ""));

                SettingsXml.SaveNow();
                return true;
            }
            catch (Exception e)
            {
                Log.Warn("profile: could not remove '" + name + "' (" + PathOf(name) + "): " + e.Message);
                return false;
            }
        }

        /// <summary>After "Reset all": the settings are the defaults, so the built-in Natural is the pick, and kept.</summary>
        public static void AfterReset()
        {
            if (Settings.Profile == null)
                return;

            Settings.Profile.value = NaturalId;
            _builtIn = NaturalId;
            _state = Status.Selected;
            _problem = null;
            _kept = LookPresets.ValuesOf(Settings.LookNatural);
        }

        /// <summary>With no profile picked, settings that ARE a look are put on its built-in profile (no value changes); its id, or null. The caller saves.</summary>
        private static string TakeMatchingBuiltIn()
        {
            if (Settings.Profile == null || Selected.Length > 0)
                return null;

            int look = LookPresets.Current();
            string id = IdOf(look);
            if (id == null)
                return null;

            Settings.Profile.value = id;
            _builtIn = id;
            _state = Status.Selected;
            _problem = null;
            _kept = LookPresets.ValuesOf(look);
            return id;
        }

        /// <summary>
        /// The first profile file (in the list's order) whose every held value the settings hold now; null when none
        /// does or the folder cannot be read. For a 0.1.1 settings file on Custom (SettingsXml's load): a player who had
        /// loaded one of their presets keeps it as the pick. Never throws.
        /// </summary>
        public static string FileMatchingNow()
        {
            try
            {
                foreach (string name in List())
                {
                    string error;
                    Dictionary<Row, float> held = SettingsXml.ProfileValuesOf(File.ReadAllText(PathOf(name)), out error);
                    if (held == null || held.Count == 0)
                        continue;

                    bool all = true;
                    foreach (KeyValuePair<Row, float> pair in held)
                    {
                        if (!LookPresets.RowHolds(pair.Key, pair.Value))
                        {
                            all = false;
                            break;
                        }
                    }

                    if (all)
                        return name;
                }
            }
            catch (Exception e)
            {
                Log.Warn("profiles: could not compare the settings with the profiles in " + Folder + ": " + e.Message);
            }

            return null;
        }

        // ---- the settings file's side ----------------------------------------------------------

        /// <summary>
        /// Once, when the settings file has been read (SettingsXml.Load): the picked profile is READ -- never applied --
        /// to know whether the settings still match it. Gone: let go. Cannot be read: kept picked and left alone. Never
        /// throws.
        /// </summary>
        public static void Startup()
        {
            try
            {
                ReadAtStartup();
            }
            catch (Exception e)
            {
                Log.Error("profiles: could not read the picked profile at startup; running on the settings file", e);
            }
        }

        private static void ReadAtStartup()
        {
            _builtIn = null;
            _state = Status.None;
            _problem = null;
            _kept = null;

            string name = Selected;
            string where = Directory.Exists(Folder) ? List().Count + " in " + Folder : "no folder yet (" + Folder + ")";

            if (name.Length == 0)
            {
                string matching = TakeMatchingBuiltIn();
                if (matching != null)
                {
                    Log.Msg("profiles: " + where + "; none picked, and the settings are " + matching + ", which is now the pick");
                    SettingsXml.SaveNow();
                    return;
                }

                Log.Msg("profiles: " + where + "; none picked (unsaved profile)");
                return;
            }

            if (IsBuiltIn(name))
            {
                string id = BuiltInOf(name);
                if (name != id)
                    Settings.Profile.value = id;

                _builtIn = id;
                _state = Status.Selected;
                _kept = LookPresets.ValuesOf(LookOf(id));

                List<string> differ = ChangesSinceKept();
                Log.Msg("profiles: " + where + "; " + id + " picked -- " +
                        (differ.Count == 0 ? "the settings are the ones it holds"
                         : "the settings have " + differ.Count + " change(s) not saved in it: " + Joined(differ)));
                return;
            }

            if (!ProfileName.IsListable(name))
            {
                LetGo();
                Log.Warn("profiles: " + where + "; the settings file names '" + name + "', which cannot be a profile's file name; no profile picked");
                SettingsXml.SaveNow();
                return;
            }

            string listed = Listed(name);
            if (listed == null)
            {
                LetGo();
                Log.Msg("profiles: " + where + "; '" + name + "' was picked, but its file is gone (" + PathOf(name) + "); no profile picked");
                SettingsXml.SaveNow();
                return;
            }

            if (listed != name)
                Settings.Profile.value = listed;

            string text;
            try
            {
                text = File.ReadAllText(PathOf(listed));
            }
            catch (Exception e)
            {
                _state = Status.Unreadable;
                _problem = e.Message;
                Log.Warn("profiles: " + where + "; '" + listed + "' is picked, but its file cannot be opened (" + e.Message +
                         "); the settings are the settings file's, and the profile's file is left alone");
                return;
            }

            string error;
            Dictionary<Row, float> kept = SettingsXml.ProfileValuesOf(text, out error);
            if (kept == null)
            {
                _state = Status.Unreadable;
                _problem = error;
                Log.Warn("profiles: " + where + "; '" + listed + "' is picked, but its file cannot be read (" + error +
                         "); the settings are the settings file's, and the profile's file is left alone until Save");
                return;
            }

            _state = Status.Selected;
            _kept = kept;
            List<string> changes = ChangesSinceKept();
            Log.Msg("profiles: " + where + "; '" + listed + "' picked (" + kept.Count + " values) -- " +
                    (changes.Count == 0 ? "the settings are the ones it holds"
                     : "the settings have " + changes.Count + " change(s) not saved in it: " + Joined(changes)));
        }

        // ---- inside --------------------------------------------------------------------------

        private static bool SelectFrom(string name, string how)
        {
            if (Settings.Profile == null || !ProfileName.IsListable(name))
                return false;

            string path = PathOf(name);
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception e)
            {
                Log.Warn("profile: '" + name + "' cannot be opened (" + path + ": " + e.Message + "); nothing was changed");
                return false;
            }

            string error;
            Dictionary<Row, float> kept = SettingsXml.ProfileValuesOf(text, out error);
            if (kept == null)
            {
                Log.Warn("profile: '" + name + "' cannot be read (" + error + ", in " + path + "); nothing was changed, and the file is left as it is");
                return false;
            }

            string changes = SettingsXml.ApplyProfile(text, out error);
            if (changes == null)
            {
                Log.Warn("profile: '" + name + "' cannot be read (" + error + ", in " + path + "); nothing was changed, and the file is left as it is");
                return false;
            }

            string previous = Selected;
            Settings.Profile.value = name;
            _builtIn = null;
            _state = Status.Selected;
            _problem = null;
            _kept = kept;
            LookPresets.Sync();

            Log.Msg("profile: picked '" + name + "' (" + how + (previous.Length > 0 && previous != name ? "; was '" + previous + "'" : "") +
                    "; " + kept.Count + " values held, the rest left as they are) -- " + changes);

            // Records the pick. The profile's own file is left as it is: picking never writes it.
            SettingsXml.SaveNow();
            SettingsCatalog.RefreshAllUIs();
            return true;
        }

        private static bool AddAs(string typed, string how, out string error)
        {
            error = null;
            if (Settings.Profile == null)
            {
                error = Localization.Get("Profiles.Failed");
                return false;
            }

            string why = ProfileName.Why(typed);
            if (why != null)
            {
                error = Localization.Get(why);
                return false;
            }

            string name = ProfileName.Clean(typed);
            if (Listed(name) != null)
            {
                error = Localization.Get("Profiles.Invalid.Exists");
                return false;
            }

            string path = PathOf(name);
            try
            {
                if (!Directory.Exists(Folder))
                {
                    Directory.CreateDirectory(Folder);
                    Log.Msg("profiles: made the folder " + Folder);
                }

                // Made by someone else since the list was read: never write over a profile.
                if (File.Exists(path))
                {
                    error = Localization.Get("Profiles.Invalid.Exists");
                    return false;
                }

                SettingsXml.WriteProfile(path, SettingsXml.ComposeProfile());
            }
            catch (Exception e)
            {
                error = Localization.Get("Profiles.Failed");
                Log.Warn("profile: could not make '" + name + "' (" + path + "): " + e.Message);
                return false;
            }

            string previous = Selected;
            Settings.Profile.value = name;
            _builtIn = null;
            _state = Status.Selected;
            _problem = null;
            _kept = CurrentValues();

            Log.Msg("profile: added '" + name + "' (" + how + "; " + _kept.Count + " values, the settings as they are) -> " + path +
                    (previous.Length > 0 && previous != name ? "; '" + previous + "' is no longer picked" : "") + "; it is now the picked profile");

            SettingsXml.SaveNow();
            return true;
        }

        /// <summary>Every row a profile holds, as it is now.</summary>
        private static Dictionary<Row, float> CurrentValues()
        {
            var values = new Dictionary<Row, float>();
            foreach (Row row in LookPresets.OwnedRows)
                values[row] = LookPresets.RawValue(row);
            return values;
        }

        /// <summary>No profile picked. What the settings were kept as stays known (<see cref="_kept"/>).</summary>
        private static void LetGo()
        {
            if (Settings.Profile != null)
                Settings.Profile.value = string.Empty;

            _builtIn = null;
            _state = Status.None;
            _problem = null;
        }

        /// <summary>What differs from the kept values, for the log: "StarBrightness 1.75 -> 1".</summary>
        private static List<string> ChangesSinceKept()
        {
            var changes = new List<string>();
            if (_kept == null)
                return changes;

            foreach (KeyValuePair<Row, float> pair in _kept)
            {
                if (!LookPresets.RowHolds(pair.Key, pair.Value))
                    changes.Add(pair.Key.Name + " " + pair.Value.ToString("0.###") + " -> " + LookPresets.RawValue(pair.Key).ToString("0.###"));
            }

            return changes;
        }

        private static string Joined(List<string> items)
        {
            const int Shown = 12;
            if (items.Count <= Shown)
                return string.Join(", ", items.ToArray());

            return string.Join(", ", items.GetRange(0, Shown).ToArray()) + " and " + (items.Count - Shown) + " more";
        }
    }
}
