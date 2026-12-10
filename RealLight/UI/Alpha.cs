using ColossalFramework.UI;
using UnityEngine;

namespace RealLight.UI
{
    /// <summary>
    /// THE ALPHA (2026-12-02, the author: "make it CLEAR to the user, with icons if needed, that this mod is in
    /// alpha"). Where it shows: the mods list (<see cref="RealLight.Mod.Name"/>), the panel's title (its amber
    /// triangle-alert icon went 2026-12-09, the author's call) and the options page's first heading, in plain
    /// words (<see cref="OptionsUI"/>). The Presets tab's amber "unvalidated" line went 2026-12-04 (the author's
    /// call). To take it away at a
    /// release: <see cref="On"/> false, and the Alpha.* texts go with it.
    /// </summary>
    internal static class Alpha
    {
        public const bool On = true;

        /// <summary>Appended to the mod's name and the panel's title.</summary>
        public const string Tag = "ALPHA";

        /// <summary>The notice's amber (as the game's own warnings).</summary>
        public static readonly Color32 Colour = new Color32(255, 176, 32, 255);
    }
}
