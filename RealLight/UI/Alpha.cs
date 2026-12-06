using ColossalFramework.UI;
using UnityEngine;

namespace RealLight.UI
{
    /// <summary>
    /// THE ALPHA (2026-12-02, the author: "make it CLEAR to the user, with icons if needed, that this mod is in
    /// alpha"). Where it shows: the mods list (<see cref="RealLight.Mod.Name"/>), the panel's title with an amber
    /// triangle-alert icon beside it (<see cref="AddBadge"/>) and the options page's first heading, in plain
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

        /// <summary>The icon: Lucide's triangle-alert, in Resources/PanelIcons (THIRD-PARTY-NOTICES.md).</summary>
        private const string Icon = "icon-triangle-alert";

        private const float IconSize = 20f;

        /// <summary>
        /// The amber icon in a title bar <paramref name="barHeight"/> tall, its right edge at
        /// <paramref name="right"/>. Null, logged, when the library's sheet lacks it (the title still says ALPHA).
        /// </summary>
        public static UISprite AddBadge(UIComponent parent, float right, float barHeight)
        {
            UITextureAtlas atlas = ModsLibCS1.UI.Atlas.Ours;
            if (atlas == null || atlas[Icon] == null)
            {
                Log.Msg("alpha: the badge's icon is not in the atlas (" + (ModsLibCS1.UI.Atlas.Problem ?? "no " + Icon) + "): the title alone says it");
                return null;
            }

            UISprite sprite = parent.AddUIComponent<UISprite>();
            sprite.atlas = atlas;
            sprite.spriteName = Icon;
            sprite.size = new Vector2(IconSize, IconSize);
            sprite.color = Colour;
            sprite.isInteractive = false;
            sprite.relativePosition = new Vector3(Mathf.Round(right - IconSize), Mathf.Round((barHeight - IconSize) * 0.5f));
            return sprite;
        }
    }
}
