using ModsLibCS1.UI;

namespace RealLight.UI
{
    /// <summary>
    /// The panels' look: the "Panel look" row (Settings.PanelSkin) read as a ModsLibCS1 skin, and a
    /// Builder for it. The F10 panel, the camera popup and the HUD button all draw through
    /// ModsLibCS1; a change of look rebuilds them. (Real Glass's and Volumetric Weather's.)
    /// </summary>
    internal static class PanelLook
    {
        private static bool _sinkSet;

        /// <summary>
        /// Always Frosted glass in the alpha, no choice. 2026-12-02 the author first asked for Vanilla only ("disable theme
        /// selection and only allow Vanilla theme"), then, the same day, after seeing it: "the vanilla panel is not good
        /// at all, especially because none of the sections can be collapsed. Let's bring back that Frosted glass" (its
        /// headings fold). Settings.PanelSkin stays in the file, read and kept, but has no row and changes nothing; to
        /// give the choice back, return its value here again (each known Skin, else the default) and put
        /// "Options = OptionsPage.General" back on its catalog row.
        /// </summary>
        public static Skin Skin
        {
            get { return Skin.Frosted; }
        }

        /// <summary>A Builder for the picked skin: Vanilla's, logged, if the library's sprites can't be had.</summary>
        public static Builder NewBuilder()
        {
            if (!_sinkSet)
            {
                _sinkSet = true;
                LibLog.Sink = Log.Msg;
            }

            Builder builder = Builder.For(Skin);
            Log.Msg("panel look: " + builder.Skin + (builder.Skin != Skin ? " (asked for " + Skin + ")" : ""));
            return builder;
        }
    }
}
