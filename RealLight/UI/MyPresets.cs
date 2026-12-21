using System.IO;
using ColossalFramework.IO;

namespace RealLight.UI
{
    /// <summary>
    /// The folder the player's saved looks live in, and which rows one holds. Since 0.1.2 these files are the PROFILES
    /// (UI/Profiles.cs, UI/ProfileBar.cs: Volumetric Weather's model); 0.1.1's "User presets" list, Load, Delete and "Save
    /// preset as" rows are gone, and its files are listed as profiles, untouched.
    /// </summary>
    public static class MyPresets
    {
        public const string FolderName = "LightAndShade presets";

        public static string Folder
        {
            get { return Path.Combine(DataLocation.localApplicationData, FolderName); }
        }

        /// <summary>
        /// Every light row the panel draws on the Quick settings (its picture rows), Lighting, Atmosphere and Post-FX tabs, but the master switch: what a
        /// look owns, with the hidden rows (LookPresets.Owns, which then leaves out the quality tier's ten, UI/Presets.cs).
        /// </summary>
        public static bool Covers(Row row)
        {
            if (row.Held || row.Master)
                return false;

            // The cubemap sky (2026-12-12): a player's choice of sky source, not a look: no look or profile sets it.
            if (row.Bool != null && row.Bool == Settings.CubemapSky)
                return false;

            // The anti-aliasing, its sliders and the sharpening (2026-12-21, the author: "AA should be decoupled from profiles",
            // then the sharpening too): the player's own, as the quality tier is; no look or profile sets them, and changing
            // them never makes a look read Custom.
            if (IsAntialiasing(row))
                return false;

            // The Quick settings tab's own rows too (2026-12-09, the author: "these quick settings do go in the profiles"): its
            // picture sliders (the anti-aliasing and sharpening no longer, above); its Profile bar and Quality tier are no setting a look holds (below).
            if (row.Panel != PanelPage.Light && row.Panel != PanelPage.Sky && row.Panel != PanelPage.Picture && row.Panel != PanelPage.Presets)
                return false;

            if (row.Int != null)
                return row.Int != Settings.Look && row.Int != Settings.Performance;

            return row.Float != null || row.Bool != null;
        }

        /// <summary>
        /// The Quick settings' anti-aliasing group: the choice, the sliders that tune it, and the sharpening switch and its
        /// strength (2026-12-21, the author: "let's also decouple Sharpening from profiles").
        /// </summary>
        public static bool IsAntialiasing(Row row)
        {
            if (row == null)
                return false;
            if (row.Int != null)
                return row.Int == Settings.AntialiasingMode;
            if (row.Bool != null)
                return row.Bool == Settings.Sharpening;
            return row.Float != null && (row.Float == Settings.AntialiasingMotion || row.Float == Settings.FsrStrength ||
                                         row.Float == Settings.FsrMotion || row.Float == Settings.FsrTrails ||
                                         row.Float == Settings.SharpeningStrength);
        }
    }
}
