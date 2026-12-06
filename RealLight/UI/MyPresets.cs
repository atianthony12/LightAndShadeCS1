using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ColossalFramework.IO;
using ColossalFramework.UI;

namespace RealLight.UI
{
    /// <summary>
    /// The player's own presets (the author, 2026-10-29: "add the option for players to save their
    /// presets"): every light row of the panel's Light, Sky and Picture tabs saved under a name, one
    /// file each in "LightAndShade presets" next to LightAndShade.xml, written as LightAndShade.xml is -- a preset
    /// is shared by copying its file into another player's folder.
    /// </summary>
    /// <remarks>
    /// The Look and Performance rows are not saved: they follow the rows (each shows what the loaded
    /// rows match). Loading sets every row the file holds as if moved in the panel, its hook run; a
    /// row it lacks (a preset from an older version) is left as it is, and LightAndShade.xml is saved.
    /// </remarks>
    public static class MyPresets
    {
        public const string FolderName = "LightAndShade presets";

        /// <summary>The longest name: one the panel's list shows whole.</summary>
        public const int MostName = 40;

        private const string Extension = ".xml";

        /// <summary>The preset picked in the panel's list (the last one loaded or saved), or null.</summary>
        public static string Picked;

        /// <summary>Raised by every save and delete, so the panel's list reads the folder again.</summary>
        private static int _version;

        public static string Folder
        {
            get { return Path.Combine(DataLocation.localApplicationData, FolderName); }
        }

        /// <summary>The rows a preset holds: every light row the panel draws, but the master switch and the two presets.</summary>
        public static bool Covers(Row row)
        {
            if (row.Held || row.Master)
                return false;

            if (row.Panel != PanelPage.Light && row.Panel != PanelPage.Sky && row.Panel != PanelPage.Picture)
                return false;

            if (row.Int != null)
                return row.Int != Settings.Look && row.Int != Settings.Performance;

            return row.Float != null || row.Bool != null;
        }

        /// <summary>
        /// What the folder holds now, as a number that changes with it: a save, a delete, or a file
        /// put there by hand (the folder's own time moves). Cheap: the panel asks four times a second.
        /// </summary>
        public static long Stamp
        {
            get
            {
                try
                {
                    string folder = Folder;
                    return _version + (Directory.Exists(folder) ? Directory.GetLastWriteTimeUtc(folder).Ticks : 0L);
                }
                catch (Exception)
                {
                    return _version;
                }
            }
        }

        /// <summary>The saved presets' names, A to Z.</summary>
        public static string[] Names()
        {
            var names = new List<string>();
            try
            {
                string folder = Folder;
                if (Directory.Exists(folder))
                {
                    foreach (string file in Directory.GetFiles(folder, "*" + Extension))
                        names.Add(Path.GetFileNameWithoutExtension(file));
                }
            }
            catch (Exception e)
            {
                Log.Warn("presets: could not list " + Folder + ": " + e.Message);
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names.ToArray();
        }

        /// <summary>A name as a file can carry it: no path characters, trimmed, at most <see cref="MostName"/>.</summary>
        public static string Clean(string name)
        {
            if (name == null)
                return string.Empty;

            var text = new StringBuilder();
            char[] bad = Path.GetInvalidFileNameChars();
            foreach (char c in name)
            {
                if (Array.IndexOf(bad, c) < 0)
                    text.Append(c);
            }

            string clean = text.ToString().Trim().TrimEnd('.');
            if (clean.Length > MostName)
                clean = clean.Substring(0, MostName).Trim();

            return clean;
        }

        private static string FileOf(string name)
        {
            return Path.Combine(Folder, name + Extension);
        }

        /// <summary>
        /// The settings now under <paramref name="name"/> (an empty one: "My preset N", the first
        /// free). Asks before replacing a preset of that name.
        /// </summary>
        public static void Save(string name)
        {
            string clean = Clean(name);
            if (clean.Length == 0)
                clean = FreeName();

            if (!File.Exists(FileOf(clean)))
            {
                Write(clean);
                return;
            }

            Ask(Localization.Get("MyPresets.Replace", clean), () => Write(clean));
        }

        private static string FreeName()
        {
            for (int i = 1; ; i++)
            {
                string name = Localization.Get("MyPresets.NewName", i);
                if (!File.Exists(FileOf(Clean(name))))
                    return Clean(name);
            }
        }

        private static void Write(string name)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(FileOf(name), SettingsXml.ComposePreset(Covers), new UTF8Encoding(false));
                Picked = name;
                _version++;
                Log.Msg("presets: saved '" + name + "' to " + FileOf(name));
            }
            catch (Exception e)
            {
                Log.Warn("presets: could not save '" + name + "': " + e.Message);
                Notice(Localization.Get("MyPresets.NotSaved", name, e.Message));
            }

            SettingsCatalog.RefreshAllUIs();
        }

        /// <summary>Every row the preset holds, as if moved in the panel.</summary>
        public static void Load(string name)
        {
            if (string.IsNullOrEmpty(name))
                return;

            string text, error = null;
            try
            {
                text = File.ReadAllText(FileOf(name));
            }
            catch (Exception e)
            {
                text = null;
                error = e.Message;
            }

            string changes = text != null ? SettingsXml.ApplyPreset(text, Covers, out error) : null;
            if (changes == null)
            {
                Log.Warn("presets: could not load '" + name + "': " + error);
                Notice(Localization.Get("MyPresets.NotLoaded", name, error));
                _version++;
                return;
            }

            Picked = name;
            Log.Msg("presets: loaded '" + name + "' -- " + changes);
        }

        /// <summary>The preset's file gone, after asking.</summary>
        public static void Delete(string name)
        {
            if (string.IsNullOrEmpty(name))
                return;

            Ask(Localization.Get("MyPresets.DeleteConfirm", name), () =>
            {
                try
                {
                    File.Delete(FileOf(name));
                    Log.Msg("presets: deleted '" + name + "'");
                }
                catch (Exception e)
                {
                    Log.Warn("presets: could not delete '" + name + "': " + e.Message);
                }

                if (Picked == name)
                    Picked = null;

                _version++;
                SettingsCatalog.RefreshAllUIs();
            });
        }

        private static void Ask(string question, Action yes)
        {
            try
            {
                ConfirmPanel.ShowModal(Mod.DisplayName, question, (component, result) =>
                {
                    if (result == 1)
                        yes();
                });
            }
            catch (Exception e)
            {
                Log.Warn("presets: could not ask '" + question + "' (" + e.Message + "); nothing done");
            }
        }

        private static void Notice(string message)
        {
            try
            {
                ExceptionPanel panel = UIView.library.ShowModal<ExceptionPanel>("ExceptionPanel");
                panel.SetMessage(Mod.DisplayName, message, false);
            }
            catch (Exception e)
            {
                Log.Warn("presets: could not show its message: " + e.Message);
            }
        }
    }
}
