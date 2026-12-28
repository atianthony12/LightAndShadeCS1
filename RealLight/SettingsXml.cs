using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ColossalFramework.IO;
using RealLight.UI;
using UnityEngine;

namespace RealLight
{
    /// <summary>
    /// LightAndShade.xml, next to the log: every setting, in a file a player can open and edit --
    /// with the game running, too. (Real Glass's settings file, with this mod's rows.)
    /// </summary>
    /// <remarks>
    /// The catalog is the list: one element per row that holds a value, in catalog order, under a
    /// heading for the tab it is on. Numbers are written the way the slider shows them, so a
    /// percentage is 47, not 0.47 -- the number someone reads off the screen is the number they
    /// look for in the file.
    ///
    /// When it is read:
    /// - at startup;
    /// - within a second of it changing on disk (<see cref="Tick"/>), applied exactly as if each
    ///   changed row had been moved in the UI (AfterChange runs, both UIs refresh).
    /// When it is written:
    /// - a switch, a key or a reset: at once (<see cref="SaveNow"/>). A switch is a decision; "I
    ///   ticked it and it was off next time" must never happen;
    /// - a slider: a second after the last change, so a drag is one write, not sixty;
    /// - on quitting, and when the mod is disabled.
    /// It is written to a temporary file that then replaces it, so a crash never leaves half a
    /// file, and not at all when the text would be the same.
    ///
    /// A value that is out of range is pulled into it, one that cannot be read is ignored, an
    /// unknown name is ignored, a missing one keeps its current value -- each said once in the
    /// log. A file that cannot be read AT ALL is never saved over: it may hold an afternoon of
    /// tuning with one bracket missing.
    /// </remarks>
    public static class SettingsXml
    {
        public const string FileName = "LightAndShade.xml";

        private const float SaveDelay = 1f;
        private const float FileCheckInterval = 1f;

        private static string _path;

        // Set from the setters, which only ever run on the main thread; volatile anyway, since
        // nothing here is worth a torn read.
        private static volatile bool _dirty;
        private static volatile int _changeStamp;
        private static int _seenStamp;
        private static float _quietSince;
        private static float _nextFileCheck;

        /// <summary>True while values are being taken FROM the file: those are not changes to save.</summary>
        private static bool _loading;

        /// <summary>
        /// While the benchmark (Benchmark.cs) switches rows: nothing is written and the file is not
        /// read back, so a crash mid-run leaves the player's file as it was.
        /// </summary>
        public static bool Held;

        /// <summary>The file exists and cannot be read. Nothing is written until it can.</summary>
        private static bool _broken;
        private static bool _warnedBrokenSave;

        /// <summary>What is on disk as far as this session knows; null when unknown.</summary>
        private static string _diskText;
        private static DateTime _seenTime;
        private static long _seenLength = -1;

        private static int _savedKey;
        private static bool _replaceFailed;
        private static string _lastSaveError;
        private static GameObject _saver;

        public static string Path
        {
            get
            {
                if (_path == null)
                    _path = System.IO.Path.Combine(DataLocation.localApplicationData, FileName);

                return _path;
            }
        }

        private static string TempPath
        {
            get { return Path + ".tmp"; }
        }

        /// <summary>The settings file and the presets folder under the mod's name before Light and Shade (2026-12-05).</summary>
        private const string OldFileName = "RealLight.xml";
        private const string OldPresetsFolder = "RealLight presets";

        /// <summary>
        /// The mod was "Real Light" until 2026-12-05 (nothing released under that name; the author's own tuning is in the
        /// old file). With no settings file of the new name yet, the old one is COPIED over, and so are the saved presets:
        /// the old files stay, so an older build still finds its own.
        /// </summary>
        private static void FromOldName()
        {
            try
            {
                string folder = System.IO.Path.GetDirectoryName(Path);
                string old = System.IO.Path.Combine(folder, OldFileName);
                if (!File.Exists(Path) && !File.Exists(TempPath) && File.Exists(old))
                {
                    File.Copy(old, Path);
                    Log.Msg("settings: " + FileName + " made from " + OldFileName + " (the mod's settings under its old name, kept as it is)");
                }

                string oldPresets = System.IO.Path.Combine(folder, OldPresetsFolder);
                string presets = UI.MyPresets.Folder;
                if (!Directory.Exists(presets) && Directory.Exists(oldPresets))
                {
                    Directory.CreateDirectory(presets);
                    int copied = 0;
                    foreach (string file in Directory.GetFiles(oldPresets, "*.xml"))
                    {
                        File.Copy(file, System.IO.Path.Combine(presets, System.IO.Path.GetFileName(file)));
                        copied++;
                    }
                    Log.Msg("presets: " + copied + " copied from '" + OldPresetsFolder + "' to '" + UI.MyPresets.FolderName + "'");
                }
            }
            catch (Exception e)
            {
                Log.Warn("settings: the files under the mod's old name could not be copied (" + e.Message + "); starting from " + FileName + " as it is");
            }
        }

        /// <summary>A value changed. Saved a second after the last one; see <see cref="Tick"/>.</summary>
        public static void MarkDirty()
        {
            if (_loading)
                return;

            _dirty = true;
            _changeStamp++;
        }

        // ---- startup --------------------------------------------------------------------------

        /// <summary>Called once, at the end of Settings.Init, with every setting constructed.</summary>
        public static void Load()
        {
            StartSaver();
            WarnAboutRowlessSettings();
            FromOldName();

            try
            {
                if (File.Exists(Path))
                {
                    LoadAtStartup(Path, "loaded");
                }
                else if (File.Exists(TempPath))
                {
                    // Only possible if the game died between writing the new file and moving it
                    // into place -- and then the temporary file IS the latest save.
                    Log.Warn("settings: " + FileName + " is missing but an unfinished save of it is there; using that");
                    LoadAtStartup(TempPath, "recovered");
                }
                else
                {
                    SaveNow();
                    Log.Msg("settings: no settings file yet; created " + Path + " with every default");
                }
            }
            catch (Exception e)
            {
                Log.Error("settings: could not load " + Path + "; running on the defaults", e);
            }

            // The picked profile read (never applied): does the settings file still match it (UI/Profiles.cs).
            Profiles.Startup();

            _savedKey = CurrentKey();
        }

        private static void LoadAtStartup(string file, string verb)
        {
            string text = File.ReadAllText(file);
            if (file == Path)
                Remember(text);

            string error;
            Result result = Apply(text, out error, null, true);
            if (result == null)
            {
                _broken = true;
                Log.Warn("settings: " + file + " cannot be read (" + error + "). Running on the defaults, " +
                         "and NOT saving over it: fix it or delete it, and it is read again within a second.");
                return;
            }

            Log.Msg("settings: " + verb + " " + result.Applied + " values from " + file + result.Describe());
            result.LogProblems();

            // Lists every setting, with its comment: a file from an older version gains the new
            // ones, and a clamped value is written as it now is. Skipped when nothing differs.
            SaveNow();
        }

        // ---- the running game -----------------------------------------------------------------

        /// <summary>Every frame, from <see cref="SettingsSaver"/>, at the main menu and in a city.</summary>
        public static void Tick()
        {
            if (!Settings.IsInitialised || Held)
                return;

            float now = Time.realtimeSinceStartup;

            if (_dirty)
            {
                int stamp = _changeStamp;
                if (stamp != _seenStamp)
                {
                    _seenStamp = stamp;
                    _quietSince = now;
                }
                else if (now - _quietSince >= SaveDelay)
                {
                    SaveNow();
                }
            }

            if (now < _nextFileCheck)
                return;

            _nextFileCheck = now + FileCheckInterval;

            // Unified UI holds our key too; anything that sets it bypasses every UI path.
            if (CurrentKey() != _savedKey)
                MarkDirty();

            CheckFile();
        }

        /// <summary>Writes a pending change now: quitting, the mod being disabled.</summary>
        public static void Flush()
        {
            if (_dirty)
                SaveNow();
        }

        /// <summary>From Mod.OnDisabled.</summary>
        public static void Shutdown()
        {
            Flush();

            if (_saver != null)
                UnityEngine.Object.Destroy(_saver);

            _saver = null;
        }

        /// <summary>Starts <see cref="SettingsSaver"/> unless it is running. Safe to call again.</summary>
        public static void StartSaver()
        {
            if (_saver != null)
                return;

            _saver = new GameObject("RealLightSettings");
            UnityEngine.Object.DontDestroyOnLoad(_saver);
            _saver.AddComponent<SettingsSaver>();
        }

        private static void CheckFile()
        {
            FileInfo info;
            try
            {
                info = new FileInfo(Path);
                if (!info.Exists)
                {
                    if (_diskText != null || _broken)
                    {
                        Log.Msg("settings: " + FileName + " was deleted while the game runs; writing it again from " +
                                "the settings in use (delete it with the game closed to go back to the defaults)");
                    }

                    _diskText = null;
                    _broken = false;
                    SaveNow();
                    return;
                }

                if (info.LastWriteTimeUtc == _seenTime && info.Length == _seenLength)
                    return;
            }
            catch (Exception e)
            {
                Log.Detail("settings: could not look at " + Path + ": " + e.Message);
                return;
            }

            Reload();
        }

        /// <summary>The file changed on disk and it was not us: take what it says.</summary>
        private static void Reload()
        {
            string text;
            try
            {
                text = File.ReadAllText(Path);
            }
            catch (Exception)
            {
                return; // an editor is still writing it or holds it; look again in a second
            }

            // Saved again unchanged, or only its date moved: nothing to take.
            bool same = text == _diskText;
            Remember(text);
            if (same)
                return;

            string error;
            var changed = new List<Row>();
            Result result = Apply(text, out error, changed);
            if (result == null)
            {
                _broken = true;
                _diskText = null;
                Log.Warn("settings: " + FileName + " was edited and cannot be read (" + error + "). Nothing was " +
                         "taken from it, and it will not be saved over until it can be read again.");
                return;
            }

            bool wasBroken = _broken;
            _broken = false;
            _warnedBrokenSave = false;

            Log.Msg("settings: " + FileName + " was edited" + (wasBroken ? " and can be read again" : "") + " -- " +
                    (changed.Count == 0 ? "no value changed" : changed.Count + " changed: " + result.Changes()) +
                    result.Describe());
            result.LogProblems();

            // As if each row had been moved in the UI, in catalog order.
            foreach (Row row in changed)
            {
                if (row.AfterChange == null)
                    continue;

                try
                {
                    row.AfterChange();
                }
                catch (Exception e)
                {
                    Log.Error("settings: applying '" + row.Name + "' from the file failed", e);
                }
            }

            _savedKey = CurrentKey();
            SettingsCatalog.RefreshAllUIs();
        }

        // ---- saving ---------------------------------------------------------------------------

        /// <summary>Writes the file now, if what it would hold differs from what is there.</summary>
        public static void SaveNow()
        {
            // The benchmark's switches are not the player's: kept dirty, written once it gives them back.
            if (Held)
                return;

            _dirty = false;
            _seenStamp = _changeStamp;

            if (!Settings.IsInitialised)
                return;

            if (_broken)
            {
                if (!_warnedBrokenSave)
                {
                    _warnedBrokenSave = true;
                    Log.Warn("settings: NOT saved -- " + FileName + " cannot be read, and saving would throw away " +
                             "whatever is in it. Fix it or delete it; the mod reads it again within a second.");
                }

                return;
            }

            try
            {
                string text = Compose();
                _savedKey = CurrentKey();

                if (text == _diskText && File.Exists(Path))
                    return;

                WriteReplacing(text);
                Remember(text);
                _lastSaveError = null;

                if (Log.Detailed)
                    Log.Detail("settings: saved " + Path);
            }
            catch (Exception e)
            {
                // Once per distinct failure: this runs every second while the file is missing.
                if (e.Message != _lastSaveError)
                {
                    _lastSaveError = e.Message;
                    Log.Warn("settings: could not save " + Path + ": " + e.Message);
                }
            }
        }

        private static void WriteReplacing(string text)
        {
            File.WriteAllText(TempPath, text, new UTF8Encoding(false));

            if (!File.Exists(Path))
            {
                File.Move(TempPath, Path);
                return;
            }

            if (!_replaceFailed)
            {
                try
                {
                    File.Replace(TempPath, Path, null);
                    return;
                }
                catch (Exception e)
                {
                    _replaceFailed = true;
                    Log.Msg("settings: File.Replace failed (" + e.Message + "); copying over the file from now on");
                }
            }

            File.Copy(TempPath, Path, true);
            File.Delete(TempPath);
        }

        /// <summary>What is now on disk, so our own write is not mistaken for an edit.</summary>
        private static void Remember(string text)
        {
            _diskText = text;

            try
            {
                var info = new FileInfo(Path);
                _seenTime = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue;
                _seenLength = info.Exists ? info.Length : -1;
            }
            catch (Exception)
            {
                _seenLength = -1;
            }
        }

        private static string Compose()
        {
            // The comments are in the player's language (Localization); the names are not.
            return SettingsXmlFormat.Write(Entries(null), Localization.Get("File.Header"));
        }

        /// <summary>Every row's line (or those <paramref name="which"/> takes), in the file's order.</summary>
        private static List<SettingsXmlFormat.Entry> Entries(Func<Row, bool> which)
        {
            var entries = new List<SettingsXmlFormat.Entry>();
            var seen = new HashSet<object>();

            // The rows held off in this version (Scope) last, in a section of their own, each tab's
            // under a heading (a tab's first row may have no group of its own).
            foreach (bool held in new[] { false, true })
            {
                PanelPage tab = PanelPage.None;
                foreach (Row row in SettingsCatalog.Rows)
                {
                    if (row.Held != held)
                        continue;

                    object setting = SettingOf(row);
                    if (setting == null || (which != null && !which(row)) || !seen.Add(setting))
                        continue;

                    string group = row.GroupTitle;
                    if (held && row.Panel != tab)
                    {
                        tab = row.Panel;
                        if (group == null)
                            group = SettingsCatalog.TabName(tab);
                    }

                    entries.Add(new SettingsXmlFormat.Entry
                    {
                        Section = SectionOf(row),
                        Group = group,
                        Name = row.Name,
                        Value = ValueText(row),
                        Comment = CommentFor(row),
                    });
                }
            }

            return entries;
        }

        // ---- the player's presets (UI/MyPresets.cs) -------------------------------------------

        /// <summary>The rows <paramref name="which"/> takes, as this file writes them: a preset's file.</summary>
        public static string ComposePreset(Func<Row, bool> which)
        {
            return SettingsXmlFormat.Write(Entries(which), Localization.Get("File.PresetHeader"));
        }

        /// <summary>
        /// A preset's values for the rows <paramref name="which"/> takes, each changed row's hook run
        /// as if moved in the panel (in catalog order), then this file saved and both UIs refreshed.
        /// Null (and why) if the text is not a settings file; else what changed, for the log.
        /// </summary>
        public static string ApplyPreset(string text, Func<Row, bool> which, out string error)
        {
            var changed = new List<Row>();
            Result result = Apply(text, out error, changed, false, which);
            if (result == null)
                return null;

            foreach (Row row in changed)
            {
                if (row.AfterChange == null)
                    continue;

                try
                {
                    row.AfterChange();
                }
                catch (Exception e)
                {
                    Log.Error("settings: applying '" + row.Name + "' from a preset failed", e);
                }
            }

            result.LogProblems();
            SaveNow();
            Lighting.LightController.SettingsChanged();
            SettingsCatalog.RefreshAllUIs();

            return (changed.Count == 0 ? "no value changed" : changed.Count + " changed: " + result.Changes()) + result.Describe();
        }

        // ---- profiles (UI/Profiles.cs) --------------------------------------------------------

        /// <summary>
        /// What a profile's file holds for the rows a look owns (LookPresets.Owns), as the looks hold values (a slider's
        /// own value, clamped to its range; a switch 0 or 1; a choice its number), read WITHOUT putting anything in.
        /// A row the file lacks is not in it (an older file: such a row is left alone when the profile is picked, and
        /// never counts as unsaved), but the day tone: 0. Rows it holds that no look owns (an old preset's quality-tier rows) are not in it.
        /// Null, and why, if the text is not a settings file.
        /// </summary>
        public static Dictionary<Row, float> ProfileValuesOf(string text, out string error)
        {
            error = null;
            Dictionary<string, string> values;
            try
            {
                int version;
                values = SettingsXmlFormat.Parse(text, out version, new List<string>());
            }
            catch (FormatException e)
            {
                error = e.Message;
                return null;
            }

            var kept = new Dictionary<Row, float>();
            foreach (Row row in LookPresets.OwnedRows)
            {
                string value;
                float raw;
                if (values.TryGetValue(row.Name, out value) && TryRaw(row, value, out raw))
                    kept[row] = raw;
                else if (IsDayRow(row) && !values.ContainsKey(row.Name))
                    kept[row] = 0f; // a profile from before the row holds none (Apply puts 0 in)
            }

            return kept;
        }

        /// <summary>The two rows of 2026-12-27's day, the day tone and the sunlit detail: a profile without one was saved before it, and keeps its day.</summary>
        private static bool IsDayRow(Row row)
        {
            return row.Float != null && (row.Float == Settings.DayTone || row.Float == Settings.SunlitDetail);
        }

        /// <summary>A file's text for one row as the looks hold the value; false when it would be ignored on a read.</summary>
        private static bool TryRaw(Row row, string text, out float raw)
        {
            raw = 0f;
            if (row.Float != null)
            {
                double number;
                if (!SettingsXmlFormat.TryParseNumber(text, out number))
                    return false;

                if (row.Max > row.Min)
                    number = Math.Max(row.Min, Math.Min(row.Max, number));
                raw = row.Kind == RowKind.Percent ? (float)number / 100f : (float)number;
                return true;
            }

            if (row.Bool != null)
            {
                bool flag;
                if (!SettingsXmlFormat.TryParseBool(text, out flag))
                    return false;

                raw = flag ? 1f : 0f;
                return true;
            }

            if (row.Int != null && row.ChoiceValues != null)
            {
                // A listed choice or a hidden one (Row.HiddenChoiceValues: the Ultra tier since 2026-12-10).
                int choice;
                if (!row.TryChoice(text, out choice))
                    return false;

                raw = choice;
                return true;
            }

            if (row.Int != null)
            {
                double value;
                if (!SettingsXmlFormat.TryParseNumber(text.Trim(), out value))
                    return false;

                if (row.Max > row.Min)
                    value = Math.Max(row.Min, Math.Min(row.Max, value));
                raw = (int)Math.Round(value);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Picks a profile's file: the rows a look owns that it holds are put in, each changed row's hook run, this file
        /// saved and both UIs refreshed. A row it lacks is left as it is. Null (and why) if the text is not a settings
        /// file; else what changed, for the log.
        /// </summary>
        public static string ApplyProfile(string text, out string error)
        {
            return ApplyPreset(text, LookPresets.Owns, out error);
        }

        /// <summary>A profile's file: every row a look owns (the hidden ones too), as they are now.</summary>
        public static string ComposeProfile()
        {
            return ComposePreset(LookPresets.Owns);
        }

        /// <summary>
        /// Writes a profile's file through a temporary one, so a game that dies half way never leaves a broken file in
        /// the folder. Throws on failure (the caller logs it).
        /// </summary>
        public static void WriteProfile(string path, string text)
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            if (File.Exists(path))
                File.Delete(path);
            File.Move(temp, path);
        }

        // ---- applying values ------------------------------------------------------------------

        /// <summary>What one read of the file did, for the log.</summary>
        private sealed class Result
        {
            public int Applied;
            public readonly List<string> Missing = new List<string>();
            public readonly List<string> OlderFile = new List<string>();
            public readonly List<string> Unknown = new List<string>();
            public readonly List<string> Problems = new List<string>();
            public readonly List<string> ChangeList = new List<string>();
            public List<string> Duplicates = new List<string>();
            public int Version;

            public string Describe()
            {
                string text = "";
                if (Missing.Count > 0)
                    text += "; " + Missing.Count + " not in it, left as they were: " + List(Missing);
                if (OlderFile.Count > 0)
                    text += "; written before these existed, so set to what an older file means: " + List(OlderFile);
                if (Unknown.Count > 0)
                    text += "; ignored names the mod does not know: " + List(Unknown);
                if (Duplicates.Count > 0)
                    text += "; written twice, the last one taken: " + List(Duplicates);
                if (Version > SettingsXmlFormat.Version)
                    text += "; the file is from a NEWER version of the mod (format " + Version + ")";

                return text;
            }

            public string Changes()
            {
                return List(ChangeList);
            }

            public void LogProblems()
            {
                if (Problems.Count > 0)
                    Log.Warn("settings: not taken as written -- " + string.Join("; ", Problems.ToArray()));
            }

            private static string List(List<string> items)
            {
                const int Shown = 12;
                if (items.Count <= Shown)
                    return string.Join(", ", items.ToArray());

                return string.Join(", ", items.GetRange(0, Shown).ToArray()) + " and " + (items.Count - Shown) + " more";
            }
        }

        /// <summary>
        /// Takes every value the text holds. Null (and why) if it is not a settings file.
        /// <paramref name="startup"/>: the file as the game starts, where a row with an
        /// <see cref="Row.OlderFileInt"/> that the file lacks was added after it was written.
        /// <paramref name="which"/>: only those rows (a preset's), the rest neither read nor missed.
        /// </summary>
        private static Result Apply(string text, out string error, List<Row> changedRows = null, bool startup = false,
            Func<Row, bool> which = null)
        {
            error = null;
            var result = new Result();

            Dictionary<string, string> values;
            try
            {
                values = SettingsXmlFormat.Parse(text, out result.Version, result.Duplicates);
            }
            catch (FormatException e)
            {
                error = e.Message;
                return null;
            }

            var seen = new HashSet<object>();
            _loading = true;
            try
            {
                foreach (Row row in SettingsCatalog.Rows)
                {
                    object setting = SettingOf(row);
                    if (setting != null && which != null && !which(row))
                    {
                        // A real setting this read does not take (an old preset's quality-tier rows, picked as a profile):
                        // passed over quietly, not reported as unknown.
                        values.Remove(row.Name);
                        continue;
                    }

                    if (setting == null || !seen.Add(setting))
                        continue;

                    string value;
                    if (!values.TryGetValue(row.Name, out value))
                    {
                        // A row whose default is not what an existing player had: a file without
                        // it is older than the row and means that value, not the default. (A hand
                        // edit that deletes the element later is read as "unchanged", like any
                        // other.)
                        if (startup && row.OlderFileInt.HasValue && row.Int != null)
                        {
                            row.Int.value = row.OlderFileInt.Value;
                            result.OlderFile.Add(row.Name + " " + ValueText(row));
                        }
                        else
                        {
                            result.Missing.Add(row.Name);
                        }
                        continue;
                    }

                    values.Remove(row.Name);
                    result.Applied++;

                    string before = ValueText(row);
                    string problem = ApplyText(row, value);
                    if (problem != null)
                        result.Problems.Add(row.Name + " '" + value + "' " + problem);

                    string after = ValueText(row);
                    if (after != before)
                    {
                        result.ChangeList.Add(row.Name + " " + before + " -> " + after);
                        if (changedRows != null)
                            changedRows.Add(row);
                    }
                }
            }
            finally
            {
                _loading = false;
            }

            // A hidden look row (no row in either UI: NightSky) the file did not hold takes the stored look's value
            // (LookPresets.FillHiddenFromLook): a file written before the row existed means that look whole. Only
            // rows this read covered can be missing, so a preset (which covers no hidden row) never fills one. Set
            // after the loading flag, so the file is due to be saved with it.
            // Never for a profile (which != null, 0.1.2: a profile covers the hidden rows): a row its file lacks is left
            // as it is (UI/Profiles.cs), not set to the look picked before it.
            foreach (Row row in which == null ? LookPresets.FillHiddenFromLook(result.Missing) : new List<Row>())
            {
                result.Missing.Remove(row.Name);
                result.ChangeList.Add(row.Name + " (from the look) " + ValueText(row));
                if (changedRows != null)
                    changedRows.Add(row);
                MarkDirty();
            }

            // But the day's two rows (IsDayRow): left as they are, a visit to Cinematic (100%) would stay in every older profile
            // picked after it.
            foreach (Row row in SettingsCatalog.Rows)
            {
                if (which == null || !IsDayRow(row) || row.Float.value == 0f || !result.Missing.Remove(row.Name))
                    continue;
                row.Float.value = 0f;
                result.ChangeList.Add(row.Name + " (none in a profile from before it) " + ValueText(row));
                if (changedRows != null)
                    changedRows.Add(row);
                MarkDirty();
            }

            // A row the quality tier covers that the file did not hold (2026-12-09: TextureAniso, new) takes the stored tier's
            // value when the stored Performance is a tier (Presets.FillMissingFromTier), so a Low player stays Low rather than
            // reading Custom for a row they never saw; on Custom it keeps its default. Never for a profile (which != null:
            // a profile holds no tier row). Before PerformanceBase's closest tier below, which then counts the row.
            foreach (Row row in which == null ? Presets.FillMissingFromTier(result.Missing) : new List<Row>())
            {
                result.Missing.Remove(row.Name);
                result.ChangeList.Add(row.Name + " (from the quality tier) " + ValueText(row));
                if (changedRows != null)
                    changedRows.Add(row);
                MarkDirty();
            }

            // 2026-12-09: the Quick settings' switch "Antialiasing" (a bool, in the 12-09 18:00 build only) became the choice
            // AntialiasingMode: a file or profile with the old one and not the new reads true = Light and Shade's, false = the game's.
            string oldAa;
            bool oldAaOn;
            if (Settings.AntialiasingMode != null && result.Missing.Contains("AntialiasingMode") && values.TryGetValue("Antialiasing", out oldAa) &&
                SettingsXmlFormat.TryParseBool(oldAa, out oldAaOn))
            {
                result.Missing.Remove("AntialiasingMode");
                Settings.AntialiasingMode.value = oldAaOn ? Settings.AaTemporal : Settings.AaGame;
                result.ChangeList.Add("AntialiasingMode (from the retired Antialiasing " + oldAa + ") " + Settings.AntialiasingMode.value);
                if (which == null)
                    MarkDirty();
            }

            // 2026-12-25: "Horizon softness" became the width of a band instead of a strength (Horizon.SoftWeight): the old numbers say
            // nothing about it (10% was the default), so a file or profile with the old row takes the new default; 0% stays 0%.
            string oldSoft;
            double oldSoftness;
            if (Settings.HorizonBlend != null && result.Missing.Contains("HorizonBlend") && values.TryGetValue("HorizonSoftness", out oldSoft) &&
                SettingsXmlFormat.TryParseNumber(oldSoft, out oldSoftness))
            {
                result.Missing.Remove("HorizonBlend");
                Settings.HorizonBlend.value = oldSoftness > 0.0 ? Settings.Defaults.HorizonBlend : 0f;
                result.ChangeList.Add("HorizonBlend (from the retired HorizonSoftness " + oldSoft + ") " + Settings.HorizonBlend.value);
                if (which == null)
                    MarkDirty();
            }

            // The Performance tab's switches over several parts (2026-12-27, PerfSettings.Align). A file without them is from
            // before the allocation probe left the tab: left on, it is switched off once, as nothing in the panel could.
            if (which == null && Settings.FasterProps != null)
            {
                bool before = result.Missing.Contains("FasterProps");
                foreach (BoolSetting group in new[] { Settings.FasterProps, Settings.FasterTrees, Settings.FasterBuildings })
                {
                    bool missing = result.Missing.Remove(group.name);
                    if (Performance.PerfSettings.Align(group, missing))
                        result.ChangeList.Add(group.name + (missing ? " (from its parts) " : " (its parts follow it) ") + (group.value ? "true" : "false") +
                                              ": " + Performance.PerfSettings.DescribeParts(group));
                    if (missing)
                        MarkDirty();
                }

                if (before && Settings.AllocProbe.value)
                {
                    Settings.AllocProbe.value = false;
                    result.ChangeList.Add("AllocProbe (no longer on the Performance tab) true -> false");
                }
            }

            // The Full detail distance and its three sliders agree (2026-12-27). A file from before them reads as Game default.
            if (which == null && Settings.DetailDistance != null && Performance.DetailDistance.Align(result.Missing.Contains("DetailDistance")))
            {
                result.ChangeList.Add("DetailDistance (with its distances) " + Performance.DetailDistance.Describe());
                MarkDirty();
            }

            // A retired look (2026-11-22: only Natural and Cinematic) reads as the look its rows match, else Custom; no
            // row is changed. After the fill above, so a hidden row the file lacked counts as the look's.
            if (!_loading && LookPresets.FromRetired())
                MarkDirty();

            // A file written before the reset icons' look and tier were remembered (2026-12-02): they become the look and
            // the tier the rows are closest to, so a look customised from Cinematic still resets to Cinematic.
            if (result.Missing.Remove("LookBase") && Settings.LookBase != null)
            {
                Settings.LookBase.value = LookPresets.Closest();
                result.ChangeList.Add("LookBase (the closest look) " + Settings.LookBase.value);
                MarkDirty();
            }

            // A file from before 0.1.2 (no NaturalOf012): Natural became the author's "RL 1" (2026-12-08). A player still on
            // the old Natural with every look row as it was (the author: "If they are still on Natural, and they didn't
            // make any changes, yes") takes the new one; anyone else keeps their rows (the panel then reads Custom).
            if (result.Missing.Remove("NaturalOf012") && Settings.NaturalOf012 != null)
            {
                foreach (Row row in LookPresets.MoveToNewNatural())
                {
                    result.ChangeList.Add(row.Name + " (0.1.2's Natural) " + ValueText(row));
                    if (changedRows != null)
                        changedRows.Add(row);
                }

                // Shadow caster culling: on by default before 0.1.2, off since (the author, 2026-12-09: "it really
                // brings down the shadow quality" -> "Yes, switch it off" for players upgrading). A file this old
                // cannot tell the old default from a choice, so the row is turned off once, here; the player can
                // tick it again.
                foreach (Row row in SettingsCatalog.Rows)
                {
                    if (!ReferenceEquals(row.Bool, Settings.ShadowBudget) || row.Bool == null || !row.Bool.value)
                        continue;

                    row.Bool.value = false;
                    result.ChangeList.Add(row.Name + " (0.1.2: off by default) " + ValueText(row));
                    if (changedRows != null)
                        changedRows.Add(row);
                    break;
                }

                Settings.NaturalOf012.value = true;
                // MoveToNewNatural's table already holds the later versions' rows: nothing more to move.
                result.Missing.Remove("NaturalOf013");
                result.Missing.Remove("NaturalOf014");
                if (Settings.NaturalOf013 != null)
                    Settings.NaturalOf013.value = true;
                if (Settings.NaturalOf014 != null)
                    Settings.NaturalOf014.value = true;
                MarkDirty();
            }

            // A file from 0.1.2 (no NaturalOf013): Natural's sun shafts went 0 -> 50% (the author, 2026-12-10), and Cinematic
            // took Natural's base (the author, 2026-12-12: "Cinematic and Natural should both have the same bases"). A player on
            // the built-in Natural or Cinematic with every look row as 0.1.2 had it takes the new one; anyone else keeps theirs.
            if (result.Missing.Remove("NaturalOf013") && Settings.NaturalOf013 != null)
            {
                foreach (Row row in LookPresets.MoveToNatural013())
                {
                    result.ChangeList.Add(row.Name + " (0.1.3's Natural) " + ValueText(row));
                    if (changedRows != null)
                        changedRows.Add(row);
                }

                foreach (Row row in LookPresets.MoveToCinematic013())
                {
                    result.ChangeList.Add(row.Name + " (0.1.3's Cinematic) " + ValueText(row));
                    if (changedRows != null)
                        changedRows.Add(row);
                }

                Settings.NaturalOf013.value = true;
                // The move above went to today's values (0.1.4's anti-aliasing with them).
                result.Missing.Remove("NaturalOf014");
                if (Settings.NaturalOf014 != null)
                    Settings.NaturalOf014.value = true;
                MarkDirty();
            }

            // A file from 0.1.3 (no NaturalOf014): Cinematic's night changed (the author, 2026-12-20). A player on the
            // built-in Cinematic with every look row as 0.1.3 had it takes it; anyone else keeps their own (Natural: nothing to move).
            if (result.Missing.Remove("NaturalOf014") && Settings.NaturalOf014 != null)
            {
                foreach (Row row in LookPresets.MoveTo014())
                {
                    result.ChangeList.Add(row.Name + " (0.1.4's look) " + ValueText(row));
                    if (changedRows != null)
                        changedRows.Add(row);
                }

                Settings.NaturalOf014.value = true;
                MarkDirty();
            }

            // A file from before the day tone (2026-12-27): an untouched built-in Cinematic takes it, anyone else
            // keeps their day. After the moves above, which bring an older untouched Cinematic to today's with both in it.
            if (which == null && result.Missing.Contains("DayTone"))
            {
                foreach (Row row in LookPresets.MoveToDayTone())
                {
                    result.Missing.Remove(row.Name);
                    result.ChangeList.Add(row.Name + " (Cinematic's day) " + ValueText(row));
                    if (changedRows != null)
                        changedRows.Add(row);
                    MarkDirty();
                }
            }

            // Any file from before 0.1.4 (no FsrForAll): SMAA + FSR 3.1 for everyone, once, whatever the look, profile or
            // anti-aliasing picked before (the author, 2026-12-21: "SMAA + FSR should become the default for everyone"; the
            // anti-aliasing is no look's or profile's row since, MyPresets.IsAntialiasing). The player can pick another after.
            // Where FSR cannot run the choice falls back to SMAA + Temporal by itself (TemporalAA.UseFsr).
            if (which == null && result.Missing.Remove("FsrForAll") && Settings.FsrForAll != null)
            {
                if (Settings.AntialiasingMode != null && Settings.AntialiasingMode.value != Settings.AaFsr)
                {
                    Settings.AntialiasingMode.value = Settings.AaFsr;
                    foreach (Row row in SettingsCatalog.Rows)
                    {
                        if (row.Int != Settings.AntialiasingMode)
                            continue;
                        result.ChangeList.Add(row.Name + " (0.1.4: SMAA + FSR 3.1 for everyone) " + ValueText(row));
                        if (changedRows != null)
                            changedRows.Add(row);
                        break;
                    }
                }

                Settings.FsrForAll.value = true;
                MarkDirty();
            }

            // A file from before the profiles (0.1.2, UI/Profiles.cs: no <Profile>): the look the panel last showed is the
            // pick, so a player who tuned rows on it sees "Unsaved changes" (Save keeps them as a profile, Revert gives the
            // look); one on Custom has none picked: "(unsaved profile)". No value changes: nothing is thrown away.
            if (result.Missing.Remove("Profile") && Settings.Profile != null && Settings.Look != null)
            {
                // On Custom, a file of the player's own that holds exactly these values is the pick instead (0.1.1's
                // "Load" left the panel on Custom). Such a file holds no sunlit detail either: compared at 0, as a profile without it reads.
                if (Profiles.IdOf(Settings.Look.value) == null && result.Missing.Contains("SunlitDetail") && Settings.SunlitDetail != null)
                    Settings.SunlitDetail.value = 0f;
                Settings.Profile.value = Profiles.IdOf(Settings.Look.value) ?? Profiles.FileMatchingNow() ?? string.Empty;
                result.ChangeList.Add("Profile (the look last shown) '" + Settings.Profile.value + "'");
                MarkDirty();
            }

            // A file from before the sunlit detail (0.1.5 and older): the row stands at its default, Natural's 100% (the author,
            // 2026-12-28: "update Natural"). Who does not follow Natural or an untouched look keeps the day they had. After the
            // looks' moves and the pick above, which say who that is.
            if (startup && which == null && result.Missing.Remove("SunlitDetail") && Settings.SunlitDetail != null)
            {
                bool keeps = LookPresets.KeepsOldDaylight();
                if (keeps)
                {
                    Settings.SunlitDetail.value = 0f;
                    LookPresets.Sync();
                }

                Log.Msg("setting: the sunlit surfaces' detail, new since this file: " +
                        (keeps ? "0%, the daylight as it was (a profile or a look of the player's own)" : "100%, the look's"));
                result.ChangeList.Add("SunlitDetail " + (keeps ? "(the day kept) 0" : "(the look's) 100"));
                MarkDirty();
            }

            if (result.Missing.Remove("PerformanceBase") && Settings.PerformanceBase != null)
            {
                Settings.PerformanceBase.value = Presets.Closest();
                result.ChangeList.Add("PerformanceBase (the closest tier) " + Settings.PerformanceBase.value);
                MarkDirty();
            }

            foreach (string name in values.Keys)
            {
                if (Array.IndexOf(Retired, name) < 0)
                    result.Unknown.Add(name);
            }

            return result;
        }

        /// <summary>
        /// Names of rows this version removed on purpose: a file or a preset that still holds them
        /// loads quietly (they are dropped, not reported as unknown), and the next save leaves them
        /// out. 2026-11-14: the sky's look went -- the sky is the model's own colour at the
        /// model's own brightness, its haze a constant (RealSky.SkyHaze), the LUT always kept off it.
        /// </summary>
        private static readonly string[] Retired =
        {
            "SkyBlue", "SkyHue", "SkyHorizonBlue", "SkyHorizonBrightness", "SkySunsetGlow", "SkyBrightness", "SkyTurbidity",
            "SkyHaze", "SkyWithoutLut",
            // 2026-11-15: wet streets and puddles moved to Volumetric Weather, which draws them.
            "WetStreets",
            // 0.1.2: 0.1.1's lean-profile flag; WeatherProfileOf012 makes every player's VW profile again once (SisterProfiles).
            "WeatherProfileLean",
            // 2026-12-09: the shadow-flicker hunt's debug switches (the jitter after culling and the lamps' white noise are
            // now the only way).
            "DebugTaaJitter", "DebugTaaBypass", "DebugFrameHeld", "DebugJitterAfterCull", "DebugLampNoise",
            // 2026-12-09: the Quick settings' anti-aliasing switch became the choice AntialiasingMode (read once above).
            "Antialiasing",
            // 2026-12-25: a strength until 0.1.5, HorizonBlend's width since (read once above).
            "HorizonSoftness",
            // 2026-12-27: the hitch probe and its stack sampler are Frame Doctor's now.
            "StutterProbe", "StutterSampler",
        };

        /// <summary>Stores one value written as text. Returns what went wrong, or null.</summary>
        private static string ApplyText(Row row, string text)
        {
            if (row.Float != null)
            {
                double number;
                if (!SettingsXmlFormat.TryParseNumber(text, out number))
                    return "ignored: not a number (decimals take a dot: 0.5)";

                return ApplyDisplay(row, number);
            }

            if (row.Bool != null)
            {
                bool flag;
                if (!SettingsXmlFormat.TryParseBool(text, out flag))
                    return "ignored: not true or false";

                row.Bool.value = flag;
                return null;
            }

            if (row.Int != null)
                return ApplyInt(row, text);

            if (row.Text != null)
            {
                row.Text.value = text.Trim();
                return null;
            }

            if (row.Key != null)
            {
                int encoded;
                if (!SettingsXmlFormat.TryParseKey(text, out encoded))
                    return "ignored: not a key (F8, Ctrl+Shift+G, None)";

                row.Key.value = encoded;
                return null;
            }

            return null;
        }

        /// <summary>A number in slider units, pulled into the slider's range.</summary>
        private static string ApplyDisplay(Row row, double display)
        {
            string problem = null;

            if (row.Max > row.Min && (display < row.Min || display > row.Max))
            {
                double clamped = Math.Max(row.Min, Math.Min(row.Max, display));
                problem = "pulled into its range " + SettingsXmlFormat.FormatNumber(row.Min) + " to " +
                          SettingsXmlFormat.FormatNumber(row.Max) + ": " + SettingsXmlFormat.FormatNumber(clamped);
                display = clamped;
            }

            row.Store((float)display);
            return problem;
        }

        private static string ApplyInt(Row row, string text)
        {
            string trimmed = text.Trim();

            if (row.ChoiceValues != null)
            {
                // A listed choice or a hidden one (Row.HiddenChoiceValues: the Ultra tier since 2026-12-10).
                int choice;
                if (row.TryChoice(trimmed, out choice))
                {
                    row.Int.value = choice;
                    return null;
                }

                return "ignored: not one of " + ChoiceList(row);
            }

            double value;
            if (!SettingsXmlFormat.TryParseNumber(trimmed, out value))
                return "ignored: not a number";

            string problem = null;
            if (row.Max > row.Min && (value < row.Min || value > row.Max))
            {
                value = Math.Max(row.Min, Math.Min(row.Max, value));
                problem = "pulled into its range: " + SettingsXmlFormat.FormatNumber(value);
            }

            row.Int.value = (int)Math.Round(value);
            return problem;
        }

        // ---- rows -----------------------------------------------------------------------------

        private static object SettingOf(Row row)
        {
            if (row.Float != null) return row.Float;
            if (row.Bool != null) return row.Bool;
            if (row.Int != null) return row.Int;
            if (row.Text != null) return row.Text;
            if (row.Key != null) return row.Key;
            return null;
        }

        private static int CurrentKey()
        {
            return Settings.PanelKey != null ? (int)Settings.PanelKey.value : 0;
        }

        /// <summary>The value exactly as the file holds it.</summary>
        private static string ValueText(Row row)
        {
            if (row.Float != null)
                return SettingsXmlFormat.FormatNumber(row.Display);
            if (row.Bool != null)
                return SettingsXmlFormat.FormatBool(row.Bool.value);
            if (row.Int != null)
                return row.Int.value.ToString(CultureInfo.InvariantCulture);
            if (row.Text != null)
                return row.Text.value;
            if (row.Key != null)
                return SettingsXmlFormat.FormatKey(row.Key.value);

            return string.Empty;
        }

        private static string SectionOf(Row row)
        {
            if (row.Held)
                return Localization.Get("File.Section.Held");
            if (row.Panel != PanelPage.None)
                return Localization.Get("File.Section.Panel", SettingsCatalog.TabName(row.Panel));
            if (row.Options == OptionsPage.General)
                return Localization.Get("File.Section.Options");

            return Localization.Get("File.Section.None");
        }

        /// <summary>"Visibility. 10 to 100 (slider: 10 km to 100 km), default 30."</summary>
        private static string CommentFor(Row row)
        {
            string label = row.Label;
            string text;

            if (row.Float != null)
            {
                string fallback = SettingsXmlFormat.FormatNumber(row.Kind == RowKind.Percent ? row.DefaultFloat * 100f : row.DefaultFloat);
                string min = SettingsXmlFormat.FormatNumber(row.Min);
                string max = SettingsXmlFormat.FormatNumber(row.Max);

                if (!(row.Max > row.Min))
                    text = Localization.Get("File.AnyNumber", label, fallback);
                else if (row.Kind == RowKind.Percent)
                    text = Localization.Get("File.Percent", label, min, max, fallback);
                else
                    text = Localization.Get("File.Number", label, min, max, Readout(row), fallback);
            }
            else if (row.Bool != null)
            {
                text = Localization.Get("File.Toggle", label, SettingsXmlFormat.FormatBool(row.DefaultBool));
            }
            else if (row.Int != null)
            {
                string fallback = row.DefaultInt.ToString(CultureInfo.InvariantCulture);
                text = row.ChoiceValues != null
                    ? Localization.Get("File.Choice", label, ChoiceList(row), fallback)
                    : Localization.Get("File.AnyNumber", label, fallback);
            }
            else if (row.Text != null)
            {
                text = Localization.Get("File.Text", label);
            }
            else
            {
                text = Localization.Get("File.Key", label, SettingsXmlFormat.FormatKey(row.DefaultKey));
            }

            if (row.Confirm)
                text += " " + Localization.Get("File.Confirm");

            if (row.HasNote)
                text += " " + row.Note;

            return text;
        }

        /// <summary>
        /// What the slider shows at its ends, where that is not just the number, with the space in
        /// front of it (a language file cannot hold a leading space: its texts are trimmed).
        /// </summary>
        private static string Readout(Row row)
        {
            string low = row.FormatDisplay(row.Min);
            string high = row.FormatDisplay(row.Max);

            if (low == SettingsXmlFormat.FormatNumber(row.Min) && high == SettingsXmlFormat.FormatNumber(row.Max))
                return string.Empty;

            return " " + Localization.Get("File.Readout", low, high);
        }

        private static string ChoiceList(Row row)
        {
            var parts = new List<string>();
            for (int i = 0; i < row.ChoiceValues.Length; i++)
            {
                string value = row.ChoiceValues[i].ToString(CultureInfo.InvariantCulture);
                string name = row.Choices != null && i < row.Choices.Length ? row.Choices[i] : value;
                parts.Add(name == value ? value : value + " (" + name + ")");
            }

            // The values the panel hides but a file may hold (the Ultra tier since 2026-12-10).
            for (int i = 0; row.HiddenChoiceValues != null && i < row.HiddenChoiceValues.Length; i++)
            {
                string value = row.HiddenChoiceValues[i].ToString(CultureInfo.InvariantCulture);
                string name = row.HiddenChoiceKeys != null && i < row.HiddenChoiceKeys.Length ? Localization.Get(row.HiddenChoiceKeys[i]) : value;
                parts.Add(name == value ? value : value + " (" + name + ")");
            }

            return string.Join(", ", parts.ToArray());
        }

        /// <summary>
        /// A setting with no catalog row is never saved. Said once, always, so it is found the
        /// first time anyone reads a log.
        /// </summary>
        private static void WarnAboutRowlessSettings()
        {
            var inCatalog = new HashSet<object>();
            foreach (Row row in SettingsCatalog.Rows)
            {
                object setting = SettingOf(row);
                if (setting != null)
                    inCatalog.Add(setting);
            }

            var missing = new List<string>();
            foreach (Setting setting in Setting.All)
            {
                if (!inCatalog.Contains(setting))
                    missing.Add(setting.name);
            }

            if (missing.Count > 0)
            {
                Log.Warn("settings: no row in SettingsCatalog, so NEVER saved: " +
                         string.Join(", ", missing.ToArray()));
            }
        }
    }

    /// <summary>
    /// Drives <see cref="SettingsXml.Tick"/>. Lives for the whole session, main menu included: the
    /// options page changes settings there too.
    /// </summary>
    internal sealed class SettingsSaver : MonoBehaviour
    {
        private bool _failed;

        private void Update()
        {
            try
            {
                SettingsXml.Tick();
            }
            catch (Exception e)
            {
                // Once: this runs every frame, and a repeating error would bury the log.
                if (!_failed)
                    Log.Error("settings: the saver failed; changes may not reach " + SettingsXml.FileName, e);

                _failed = true;
            }
        }

        private void OnApplicationQuit()
        {
            SettingsXml.Flush();
        }

        private void OnDestroy()
        {
            SettingsXml.Flush();
        }
    }
}
