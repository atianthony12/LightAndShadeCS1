using System;
using System.Collections.Generic;
using System.Globalization;
using ColossalFramework;
using ColossalFramework.UI;
using RealLight.Lighting;
using UnityEngine;

namespace RealLight.UI
{
    public enum RowKind
    {
        /// <summary>A 0..1 (or multiplier) setting shown as a percentage.</summary>
        Percent,

        /// <summary>A slider in the setting's own units; <see cref="Row.Format"/> writes the readout.</summary>
        Value,

        Toggle,
        Key,
        Button,

        /// <summary>A line of text the UI keeps up to date. The panel only.</summary>
        Status,

        /// <summary>
        /// A choice over <see cref="Row.ChoiceValues"/>: in the panel a row of buttons, or a list when the
        /// names don't fit (Vanilla: a slider of names); a dropdown on the options page.
        /// </summary>
        Choice,

        /// <summary>The player's saved presets: a list of them, Load and Delete (UI/MyPresets.cs). The panel only.</summary>
        MyPresets,

        /// <summary>A name and Save: the settings now as one of the player's presets. The panel only.</summary>
        SavePreset,
    }

    /// <summary>
    /// Which tab of the in-game panel a row appears on. None = not in it. Unlock: what Light and Shade
    /// sets by default, handed back to the game's own settings and the player's other mods.
    /// </summary>
    /// <remarks>The tabs are drawn in this order (Presets first since 2026-11-15).</remarks>
    public enum PanelPage { None, Presets, Light, Sky, Picture, Camera, Performance, Unlock }

    /// <summary>General = the game's mod options page (no tabs). None = not on it.</summary>
    public enum OptionsPage { None, General }

    /// <summary>
    /// One setting, everything either UI needs to draw it, and its default. (Real Glass's row.)
    /// </summary>
    /// <remarks>
    /// A row holds no words. Its texts are in Localization/en.xml under its <see cref="Name"/>:
    /// "ShadeFill.Label", "Group.Shade", and so on, read in the player's language every time a
    /// UI asks. <see cref="SettingsCatalog.LogLayout"/> checks at startup that English has every key.
    /// </remarks>
    public class Row
    {
        public RowKind Kind;
        public PanelPage Panel;
        public OptionsPage Options;

        /// <summary>The name of a row with no setting (a button, a status line).</summary>
        public string Id;

        /// <summary>Non-null starts a new group here. Its title is "Group.&lt;Group&gt;" in the language files.</summary>
        public string Group;

        /// <summary>A line of text under the row ("&lt;Name&gt;.Note"), for what a tooltip would hide.</summary>
        public bool HasNote;

        /// <summary>
        /// Held off in this version (<see cref="Scope"/>): not in the panel, last in LightAndShade.xml,
        /// its value kept and unused.
        /// </summary>
        public bool Held;

        /// <summary>The master switch: drawn in the panel's title bar, over every tab, not on its <see cref="Panel"/> page.</summary>
        public bool Master;

        /// <summary>Toggles: ask "&lt;Name&gt;.Confirm" before switching ON. Never asked when switching off.</summary>
        public bool Confirm;

        public FloatSetting Float;
        public BoolSetting Bool;
        public IntSetting Int;
        public TextSetting Text;
        public SavedInputKey Key;

        // The SAME constants Settings.Init() constructs from.
        public float DefaultFloat;
        public bool DefaultBool;
        public int DefaultInt;
        public string DefaultText;
        public int DefaultKey;

        public float Min, Max, Step;

        /// <summary>Formats the slider readout. Null means "N%".</summary>
        public Func<float, string> Format;

        /// <summary>Choice rows: the language keys of the choices' names, one per value.</summary>
        public string[] ChoiceKeys;

        /// <summary>Choice rows whose names are made in code (the languages' own names): value -> name.</summary>
        public Func<int, string> ChoiceText;

        public int[] ChoiceValues;

        /// <summary>
        /// A row added after release whose default is NOT what an existing player had: the value a
        /// settings file that lacks it stands for. None yet: nothing is released.
        /// </summary>
        public int? OlderFileInt;

        /// <summary>Live-apply hook. Must be safe with no city loaded: the options page is.</summary>
        public Action AfterChange;

        public Func<string> StatusText;

        /// <summary>A status line in this colour instead of the look's (the alpha notice's amber), or null.</summary>
        public Color32? StatusColour;

        public Action OnClick;

        /// <summary>Greys the row out, e.g. every light row while the mod is off.</summary>
        public Func<bool> Enabled;

        /// <summary>
        /// Hides the row in the panel while false, the rows under it moving up (Real Glass's): an
        /// Unlock row with nothing it could hand over to.
        /// </summary>
        public Func<bool> Shown;

        /// <summary>True while this row's confirmation dialog is open.</summary>
        public bool Pending;

        /// <summary>The name this row is stored under in LightAndShade.xml and the log, and its key in the language files.</summary>
        public string Name
        {
            get
            {
                if (Float != null) return Float.name;
                if (Bool != null) return Bool.name;
                if (Int != null) return Int.name;
                if (Text != null) return Text.name;
                if (Key != null) return Key.name;
                return Id;
            }
        }

        // ---- the texts, in the player's language ----------------------------------------------

        public string Label
        {
            get { return Localization.Get(Name + ".Label"); }
        }

        public string Note
        {
            get { return HasNote ? Localization.Get(Name + ".Note") : null; }
        }

        public string ConfirmOn
        {
            get { return Confirm ? Localization.Get(Name + ".Confirm") : null; }
        }

        public string GroupTitle
        {
            get { return Group != null ? Localization.Get("Group." + Group) : null; }
        }

        public string[] Choices
        {
            get
            {
                if (ChoiceValues == null)
                    return null;

                var names = new string[ChoiceValues.Length];
                for (int i = 0; i < names.Length; i++)
                    names[i] = ChoiceName(i);

                return names;
            }
        }

        public string ChoiceName(int index)
        {
            if (ChoiceText != null)
                return ChoiceText(ChoiceValues[index]);

            if (ChoiceKeys != null && index < ChoiceKeys.Length)
                return Localization.Get(ChoiceKeys[index]);

            return ChoiceValues[index].ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Every language key this row needs, for the startup check.</summary>
        public IEnumerable<string> TextKeys()
        {
            if (Kind == RowKind.Status)
                yield break;

            yield return Name + ".Label";

            // No ".Tooltip": the alpha has none (2026-12-02, the author's call).

            if (HasNote)
                yield return Name + ".Note";

            if (Confirm)
                yield return Name + ".Confirm";

            if (Group != null)
                yield return "Group." + Group;

            if (ChoiceKeys != null)
            {
                foreach (string key in ChoiceKeys)
                    yield return key;
            }
        }

        // ---- values ---------------------------------------------------------------------------

        public bool IsEnabled
        {
            get { return Enabled == null || Enabled(); }
        }

        /// <summary>See <see cref="Shown"/>.</summary>
        public bool IsShown
        {
            get { return Shown == null || Shown(); }
        }

        /// <summary>
        /// A row with a setting of its own the panel's reset icon can put back: a slider, a switch,
        /// a choice or a key. (Real Glass's.)
        /// </summary>
        public bool CanReset
        {
            get { return Float != null || Bool != null || Int != null || Key != null; }
        }

        /// <summary>At its shipping default: what fades the row's reset icon.</summary>
        public bool IsAtDefault
        {
            get
            {
                if (Float != null && !Mathf.Approximately(Float.value, DefaultFloat)) return false;
                if (Bool != null && Bool.value != DefaultBool) return false;
                if (Int != null && Int.value != DefaultInt) return false;
                if (Key != null && Key.value != DefaultKey) return false;
                return true;
            }
        }

        /// <summary>The slider position: percent rows are stored as a fraction and shown x100.</summary>
        public float Display
        {
            get
            {
                if (Float == null)
                    return 0f;

                return Kind == RowKind.Percent ? Float.value * 100f : Float.value;
            }
        }

        public void Store(float display)
        {
            if (Float == null)
                return;

            Float.value = Kind == RowKind.Percent ? display / 100f : display;
        }

        public string FormatDisplay(float display)
        {
            if (Format != null)
                return Format(display);

            return Localization.Get("Unit.Percent", display.ToString("F0"));
        }

        /// <summary>The index into <see cref="Choices"/> that the stored value means.</summary>
        public int ChoiceIndex
        {
            get
            {
                if (Int == null || ChoiceValues == null)
                    return 0;

                for (int i = 0; i < ChoiceValues.Length; i++)
                {
                    if (ChoiceValues[i] == Int.value)
                        return i;
                }

                return ChoiceValues.Length - 1;
            }
        }

        /// <summary>Writes the shipping default back. Does not fire <see cref="AfterChange"/>.</summary>
        /// <summary>
        /// What this row's reset icon puts back (2026-12-02, the author: "they just reset the values to the selected preset
        /// (which by default is Natural)"): the picked look's value for a row a look covers (Settings.LookBase), the
        /// picked quality tier's for a row it covers (Settings.PerformanceBase), else the shipping default.
        /// </summary>
        public float ResetFloat
        {
            get
            {
                float look;
                return Float != null && LookPresets.ResetTarget(Float, out look) ? look : DefaultFloat;
            }
        }

        public bool ResetBool
        {
            get
            {
                int tier;
                return Bool != null && Presets.ResetTarget(Bool, null, out tier) ? tier != 0 : DefaultBool;
            }
        }

        public int ResetInt
        {
            get
            {
                int tier;
                return Int != null && Presets.ResetTarget(null, Int, out tier) ? tier : DefaultInt;
            }
        }

        /// <summary>At what its reset icon puts back: what fades that icon.</summary>
        public bool IsAtReset
        {
            get
            {
                if (Float != null && !Mathf.Approximately(Float.value, ResetFloat)) return false;
                if (Bool != null && Bool.value != ResetBool) return false;
                if (Int != null && Int.value != ResetInt) return false;
                if (Key != null && Key.value != DefaultKey) return false;
                return true;
            }
        }

        /// <summary>The reset icon's values (<see cref="ResetFloat"/>...); a key and a text go back to their defaults.</summary>
        public void ResetToTarget()
        {
            if (Float != null) Float.value = ResetFloat;
            if (Bool != null) Bool.value = ResetBool;
            if (Int != null) Int.value = ResetInt;
            if (Text != null) Text.value = DefaultText;
            if (Key != null) Key.value = DefaultKey;
        }

        public void ResetToDefault()
        {
            if (Float != null) Float.value = DefaultFloat;
            if (Bool != null) Bool.value = DefaultBool;
            if (Int != null) Int.value = DefaultInt;
            if (Text != null) Text.value = DefaultText;
            if (Key != null) Key.value = DefaultKey;
        }
    }

    /// <summary>
    /// Every setting in the mod, once, with where it is shown and what its default is. (Real
    /// Glass's catalog.)
    /// </summary>
    /// <remarks>
    /// The same rows are drawn by two UIs (the panel's hand-built controls and the options page's
    /// UIHelper factories), a reset walks this list, and so does LightAndShade.xml: a setting with no
    /// row is never saved. Everything about the LIGHT is in the panel (two tabs); the options page
    /// has only the mod itself. The words are in Localization/en.xml, in the same order. Every
    /// light row's AfterChange ends in <see cref="LightController.SettingsChanged"/>.
    /// </remarks>
    public static class SettingsCatalog
    {
        private static List<Row> _rows;
        private static bool _loggedLayout;

        public static List<Row> Rows
        {
            get
            {
                if (_rows == null)
                    Build();

                return _rows;
            }
        }

        /// <summary>The rows the panel draws on this tab (held rows are not drawn).</summary>
        public static int CountForPanel(PanelPage page)
        {
            int n = 0;
            foreach (Row row in Rows)
            {
                if (row.Panel == page && !row.Held)
                    n++;
            }

            return n;
        }

        /// <summary>The panel's tabs: those with a row to draw, in their order.</summary>
        public static List<PanelPage> PanelTabs()
        {
            var tabs = new List<PanelPage>();
            foreach (PanelPage page in Enum.GetValues(typeof(PanelPage)))
            {
                if (page != PanelPage.None && CountForPanel(page) > 0)
                    tabs.Add(page);
            }

            return tabs;
        }

        public static int CountForOptions(OptionsPage page)
        {
            int n = 0;
            foreach (Row row in Rows)
            {
                if (row.Options == page)
                    n++;
            }

            return n;
        }

        /// <summary>A tab's name, in the player's language.</summary>
        public static string TabName(PanelPage page)
        {
            return Localization.Get("Tab." + page);
        }

        /// <summary>
        /// One line per page, at build time, and one warning if English lacks a text any row needs.
        /// </summary>
        public static void LogLayout()
        {
            if (_loggedLayout)
                return;

            _loggedLayout = true;

            int nowhere = 0, held = 0;
            foreach (Row row in Rows)
            {
                if (row.Held)
                    held++;
                else if (row.Panel == PanelPage.None && row.Options == OptionsPage.None)
                    nowhere++;
            }

            Log.Msg("settings catalog: " + Rows.Count + " rows | panel Presets=" + CountForPanel(PanelPage.Presets) +
                    " Light=" + CountForPanel(PanelPage.Light) +
                    " Sky=" + CountForPanel(PanelPage.Sky) + " Picture=" + CountForPanel(PanelPage.Picture) +
                    " Unlock=" + CountForPanel(PanelPage.Unlock) +
                    " | options page=" + CountForOptions(OptionsPage.General) +
                    " | rows with no UI=" + nowhere + " | held off in this version=" + held);

            var missing = new List<string>();
            foreach (Row row in Rows)
            {
                foreach (string key in row.TextKeys())
                {
                    if (!Localization.HasEnglish(key))
                        missing.Add(key);
                }
            }

            foreach (PanelPage page in Enum.GetValues(typeof(PanelPage)))
            {
                if (page != PanelPage.None && !Localization.HasEnglish("Tab." + page))
                    missing.Add("Tab." + page);
            }

            if (missing.Count > 0)
                Log.Warn("localization: en.xml has no text for " + string.Join(", ", missing.ToArray()));
        }

        /// <summary>Puts every setting back to its shipping default. Always logged.</summary>
        public static void ResetAll()
        {
            foreach (Row row in Rows)
            {
                // The sister profiles' once-only flags stay: a reset of Light and Shade never switches Real Glass's or
                // Volumetric Weather's profile again (SisterProfiles).
                if (row.Bool != null && (row.Bool == Settings.RealGlassProfileSet || row.Bool == Settings.WeatherProfileSet ||
                                         row.Bool == Settings.WeatherProfileLean))
                    continue;
                row.ResetToDefault();
            }

            foreach (Row row in Rows)
            {
                if (row.AfterChange != null)
                    row.AfterChange();
            }

            LightController.SettingsChanged();
            SettingsXml.SaveNow();
            Log.Msg("settings: RESET to defaults (" + Rows.Count + " rows; light = " + OnOff(Settings.LightEnabled)() +
                    ", panel key = " + (Settings.PanelKey != null ? SettingsXmlFormat.FormatKey(Settings.PanelKey.value) : "?") + ")");
        }

        /// <summary>
        /// Stores a checkbox, asking first where the row says to ask (only ever when switching ON),
        /// and the answer lands back in both UIs.
        /// </summary>
        public static void ApplyToggle(Row row, bool value)
        {
            if (row.Bool == null)
                return;

            if (!value || !row.Confirm)
            {
                Settle(row, value);
                return;
            }

            try
            {
                row.Pending = true;
                ConfirmPanel.ShowModal(Mod.DisplayName, row.ConfirmOn,
                    (component, result) =>
                    {
                        row.Pending = false;
                        Settle(row, result == 1);
                    });
            }
            catch (Exception e)
            {
                row.Pending = false;
                Log.Warn("Could not show the confirmation for '" + row.Name + "': " + e.Message);
                Settle(row, value);
            }
        }

        private static void Settle(Row row, bool value)
        {
            row.Bool.value = value;

            // A switch is a decision: written to disk now.
            SettingsXml.SaveNow();

            if (row.AfterChange != null)
                row.AfterChange();

            RefreshAllUIs();
        }

        /// <summary>
        /// A row's reset icon in the panel (Real Glass's): that one row back to its default, as if
        /// the player had moved it there -- saved now, its live hook run, every UI refreshed. A switch
        /// goes through <see cref="ApplyToggle"/> like a click.
        /// </summary>
        public static void ResetRow(Row row)
        {
            if (row == null || !row.CanReset || row.IsAtReset)
                return;

            Log.Msg("setting: " + row.Name + " reset to the look's / quality tier's value (" + LookPresets.Name(Settings.LookBase.value) +
                    ", " + Presets.Name(Settings.PerformanceBase.value) + "; else the default) by the row's reset icon");

            if (row.Kind == RowKind.Toggle && row.Bool != null)
            {
                ApplyToggle(row, row.ResetBool);
                return;
            }

            row.ResetToTarget();
            SettingsXml.SaveNow();

            if (row.AfterChange != null)
                row.AfterChange();

            RefreshAllUIs();
        }

        /// <summary>Re-reads every control in both UIs.</summary>
        public static void RefreshAllUIs()
        {
            // Every change in either UI ends here: the Look and Performance rows show what the rows now are.
            LookPresets.Sync();
            Presets.Sync();

            if (OptionsUI.Instance != null)
                OptionsUI.Instance.RefreshValues();

            LightPanel.RefreshOpenPanel();
        }

        /// <summary>A light row's hook: the light takes the new value on its next frame.</summary>
        private static void Changed()
        {
            LightController.SettingsChanged();
        }

        /// <summary>A switch's hook: said in the log whatever the logging level, then the light.</summary>
        private static Action State(string what, Func<string> value)
        {
            return () =>
            {
                Log.Msg("setting: " + what + " = " + value());
                LightController.SettingsChanged();
            };
        }

        private static Func<string> OnOff(BoolSetting setting)
        {
            return () => setting != null && setting.value ? "ON" : "off";
        }

        // ---- formatters ----------------------------------------------------------------------

        private static string Stops(float value)
        {
            string number = (value > 0.0001f ? "+" : "") + value.ToString("F1");
            return Localization.Get("Unit.Stops", number);
        }

        private static string Kilometres(float value)
        {
            return Localization.Get("Unit.Kilometres", value.ToString("F0"));
        }

        private static string KilometresFine(float value)
        {
            return Localization.Get("Unit.Kilometres", value.ToString("0.##"));
        }

        private static string Steps(float value)
        {
            return value.ToString("F0");
        }

        private static string Signed(float value)
        {
            return Math.Round(value).ToString("+0;-0;0");
        }

        private static string Degrees(float value)
        {
            return Localization.Get("Unit.Degrees", Signed(value));
        }

        // ---- the switches other rows are greyed out by ----------------------------------------

        private static bool LightOn()
        {
            return Settings.LightEnabled == null || Settings.LightEnabled.value;
        }

        private static bool SunOn()
        {
            return LightOn() && Scope.Sun && (Settings.TakeSun == null || Settings.TakeSun.value);
        }

        /// <summary>The sun is the game's (Render It!'s): what the sun's curve works on.</summary>
        private static bool GameSunOn()
        {
            return LightOn() && !SunOn();
        }

        private static bool SunCurveOn()
        {
            return GameSunOn() && (Settings.SunCurve == null || Settings.SunCurve.value);
        }

        private static string Seconds(float value)
        {
            return Localization.Get("Unit.Seconds", value.ToString("0.00"));
        }

        private static bool HeadlightVarietyOn()
        {
            return LightOn() && (Settings.HeadlightVariety == null || Settings.HeadlightVariety.value);
        }

        private static bool LampFadeOn()
        {
            return LightOn() && (Settings.LampFade == null || Settings.LampFade.value);
        }

        private static bool FillOn()
        {
            return LightOn() && (Settings.TakeFill == null || Settings.TakeFill.value);
        }

        private static bool PixelShadeOn()
        {
            return FillOn() && (Settings.ShadeByPixel == null || Settings.ShadeByPixel.value);
        }

        private static bool ByPixelOn()
        {
            return LightOn() && (Settings.MaterialsByPixel == null || Settings.MaterialsByPixel.value);
        }

        private static bool MaterialsOn()
        {
            return LightOn() && (Settings.Materials == null || Settings.Materials.value);
        }

        private static bool AtmosphereOn()
        {
            return SkyOn() && (Settings.OneAtmosphere == null || Settings.OneAtmosphere.value);
        }

        private static bool AtmosphereTwilightOn()
        {
            return AtmosphereOn() && (Settings.AtmosphereTwilight == null || Settings.AtmosphereTwilight.value) &&
                   (Settings.SkyAtSunset == null || Settings.SkyAtSunset.value);
        }

        private static bool SkyOn()
        {
            return LightOn() && (Settings.TakeSky == null || Settings.TakeSky.value);
        }

        private static bool BelowOn()
        {
            return SkyOn() && (Settings.SkyBelow == null || Settings.SkyBelow.value);
        }

        private static bool ReflectionsOn()
        {
            return SkyOn() && (Settings.SkyReflections == null || Settings.SkyReflections.value);
        }

        private static bool AnyLightOn()
        {
            return SunOn() || FillOn();
        }

        private static bool SunPassOn()
        {
            return LightOn() && (Settings.SunPass == null || Settings.SunPass.value);
        }

        /// <summary>Creases in sunlight: the shade by pixel hides the sun, along the lighting pass's sun direction.</summary>
        private static bool SunCreasesOn()
        {
            return SunPassOn() && PixelShadeOn();
        }

        /// <summary>The glints are drawn by Light and Shade's lighting pass and divide by Light and Shade's shade.</summary>
        private static bool GlintsOn()
        {
            return SunPassOn() && FillOn() && (Settings.Glints == null || Settings.Glints.value > 0f);
        }

        private static bool ContactShadowsOn()
        {
            return SunPassOn() && (Settings.ContactShadows == null || Settings.ContactShadows.value);
        }

        private static bool SunShadowsOn()
        {
            return LightOn() && (Settings.SunShadows == null || Settings.SunShadows.value);
        }

        private static bool ShadowsOn()
        {
            return LightOn() && Scope.Shadows && (Settings.TakeShadows == null || Settings.TakeShadows.value);
        }

        private static bool AirOn()
        {
            return LightOn() && Scope.Air && (Settings.TakeAir == null || Settings.TakeAir.value);
        }

        private static bool MoonOn()
        {
            return LightOn() && (Settings.Moon == null || Settings.Moon.value);
        }

        private static bool StarsOn()
        {
            return LightOn() && (Settings.Stars == null || Settings.Stars.value);
        }

        /// <summary>The city glow dome's rows act with the Cinematic look's sky (SkyStyle) only.</summary>
        private static bool CityDomeOn()
        {
            return SkyOn() && Settings.SkyStyle != null && Settings.SkyStyle.value > 0f;
        }

        private static bool SunGlareOn()
        {
            return SkyOn() && (Settings.SunGlare == null || Settings.SunGlare.value);
        }

        private static bool ShaftsOn()
        {
            return AirOn() && (Settings.CityShafts == null || Settings.CityShafts.value);
        }

        private static bool ToneOn()
        {
            return LightOn() && (Settings.Tone == null || Settings.Tone.value);
        }

        /// <summary>The anti-aliasing is Light and Shade's (not left to Render It!'s profile).</summary>
        private static bool OwnAntialiasingOn()
        {
            return LightOn() && !(OtherMods.RenderItOn && Settings.RenderItAntialiasing != null && Settings.RenderItAntialiasing.value);
        }

        private static bool SharpeningOn()
        {
            return OwnAntialiasingOn() && (Settings.Sharpening == null || Settings.Sharpening.value);
        }

        /// <summary>The effects (bloom among them) are Light and Shade's (not left to Render It!'s profile).</summary>
        private static bool OwnEffectsOn()
        {
            return LightOn() && !(OtherMods.RenderItOn && Settings.RenderItEffects != null && Settings.RenderItEffects.value);
        }

        /// <summary>The camera work's depth of field is on (and the light).</summary>
        private static bool CamDofOn()
        {
            return LightOn() && (Settings.CamDof == null || Settings.CamDof.value);
        }

        /// <summary>The camera work's eye adaptation is on (and the light).</summary>
        private static bool CamAdaptOn()
        {
            return LightOn() && (Settings.CamAdapt == null || Settings.CamAdapt.value);
        }

        /// <summary>The camera work's motion blur is on (and the light).</summary>
        private static bool CamMotionOn()
        {
            return LightOn() && (Settings.CamMotion == null || Settings.CamMotion.value);
        }

        private static string CamStops(float value)
        {
            return Localization.Get("Unit.Stops", value.ToString("+0.0;-0.0;0.0"));
        }

        private static string CamFStop(float value)
        {
            return Localization.Get("Unit.FStop", value.ToString("0.0"));
        }

        private static string CamMillimetres(float value)
        {
            return Localization.Get("Unit.Millimetres", value.ToString("0.0"));
        }

        private static string CamTimes(float value)
        {
            return Localization.Get("Unit.Times", value.ToString("0.0"));
        }

        private static string CamPerSecond(float value)
        {
            return Localization.Get("Unit.PerSecond", value.ToString("0.0"));
        }

        private static string CamBlades(float value)
        {
            return value < 2.5f ? Localization.Get("Unit.Round") : Localization.Get("Unit.Blades", value.ToString("F0"));
        }

        private static string CamAngle(float value)
        {
            return Localization.Get("Unit.Angle", value.ToString("F0"));
        }

        private static string CamPercentOne(float value)
        {
            return Localization.Get("Unit.Percent", value.ToString("0.0"));
        }

        /// <summary>
        /// Panel -> Camera (2026-11-06): the physical camera's work, each row off by default. Exposure (its
        /// compensation, the eye's adaptation), the depth of field (the lens), the motion blur, the glare's stars
        /// and dirt, the lens's flare, vignette, aberration, distortion, panini. Stands on the light (the mod's
        /// own effects, Scope-free).
        /// </summary>
        private static void BuildCamera()
        {
            // The view (2026-12-05, the author: one edition for everyone; "add it in the options in the Camera tab, to
            // allow the user to just use the game's FOV"; the C key "an option in the Camera tab, off by default").
            // Realistic camera: on, the saved field of view (30 degrees, or what the C popup set); off, the game's own.
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Camera,
                Group = "View",
                Bool = Settings.RealisticCamera,
                DefaultBool = Settings.Defaults.RealisticCamera,
                Enabled = LightOn,
                AfterChange = () =>
                {
                    Log.Msg("setting: realistic camera = " + (Settings.RealisticCamera.value ? "on" : "off"));
                    Zoom.ZoomController.FieldOfViewChanged();
                },
            });

            // The C key's zoom popup (Zoom/): off, no key, no popup, the game's camera collision.
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Camera,
                Bool = Settings.ZoomPopup,
                DefaultBool = Settings.Defaults.ZoomPopup,
                Enabled = LightOn,
                AfterChange = () =>
                {
                    Log.Msg("setting: zoom popup (C key) = " + (Settings.ZoomPopup.value ? "on" : "off"));
                    Zoom.ZoomController.PopupSettingChanged();
                },
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Group = "Exposure",
                Float = Settings.CamExposureComp,
                DefaultFloat = Settings.Defaults.CamExposureComp,
                Min = -3f, Max = 3f, Step = 0.1f,
                Format = CamStops,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Camera,
                Bool = Settings.CamAdapt,
                DefaultBool = Settings.Defaults.CamAdapt,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamAdaptAim,
                DefaultFloat = Settings.Defaults.CamAdaptAim,
                Min = -2f, Max = 2f, Step = 0.1f,
                Format = CamStops,
                Enabled = CamAdaptOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamAdaptLimit,
                DefaultFloat = Settings.Defaults.CamAdaptLimit,
                Min = 0.5f, Max = 5f, Step = 0.5f,
                Format = CamStops,
                Enabled = CamAdaptOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamAdaptBright,
                DefaultFloat = Settings.Defaults.CamAdaptBright,
                Min = 0.1f, Max = 10f, Step = 0.1f,
                Format = CamPerSecond,
                Enabled = CamAdaptOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamAdaptDark,
                DefaultFloat = Settings.Defaults.CamAdaptDark,
                Min = 0.1f, Max = 10f, Step = 0.1f,
                Format = CamPerSecond,
                Enabled = CamAdaptOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Camera,
                Group = "Focus",
                Bool = Settings.CamDof,
                DefaultBool = Settings.Defaults.CamDof,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Camera,
                Bool = Settings.CamFocusAuto,
                DefaultBool = Settings.Defaults.CamFocusAuto,
                Enabled = CamDofOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamFStop,
                DefaultFloat = Settings.Defaults.CamFStop,
                Min = 1f, Max = 22f, Step = 0.1f,
                Format = CamFStop,
                Enabled = CamDofOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamSensor,
                DefaultFloat = Settings.Defaults.CamSensor,
                Min = 8f, Max = 48f, Step = 0.5f,
                Format = CamMillimetres,
                Enabled = CamDofOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamLensScale,
                DefaultFloat = Settings.Defaults.CamLensScale,
                Min = 1f, Max = 20f, Step = 0.5f,
                Format = CamTimes,
                Enabled = CamDofOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamFocusEase,
                DefaultFloat = Settings.Defaults.CamFocusEase,
                Min = 0f, Max = 5f, Step = 0.1f,
                Format = Seconds,
                Enabled = CamDofOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamBlades,
                DefaultFloat = Settings.Defaults.CamBlades,
                Min = 0f, Max = 12f, Step = 1f,
                Format = CamBlades,
                Enabled = CamDofOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Camera,
                Group = "Motion",
                Bool = Settings.CamMotion,
                DefaultBool = Settings.Defaults.CamMotion,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamShutter,
                DefaultFloat = Settings.Defaults.CamShutter,
                Min = 0f, Max = 360f, Step = 5f,
                Format = CamAngle,
                Enabled = CamMotionOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Camera,
                Float = Settings.CamMotionCap,
                DefaultFloat = Settings.Defaults.CamMotionCap,
                Min = 0.5f, Max = 5f, Step = 0.1f,
                Format = CamPercentOne,
                Enabled = CamMotionOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Camera,
                Group = "Glare",
                Float = Settings.CamStars,
                DefaultFloat = Settings.Defaults.CamStars,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = GlareOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Camera,
                Float = Settings.CamDirt,
                DefaultFloat = Settings.Defaults.CamDirt,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = GlareOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Camera,
                Group = "Lens",
                Float = Settings.CamFlare,
                DefaultFloat = Settings.Defaults.CamFlare,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Camera,
                Float = Settings.CamVignette,
                DefaultFloat = Settings.Defaults.CamVignette,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Camera,
                Float = Settings.CamAberration,
                DefaultFloat = Settings.Defaults.CamAberration,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Camera,
                Float = Settings.CamDistortion,
                DefaultFloat = Settings.Defaults.CamDistortion,
                Min = -50f, Max = 50f, Step = 1f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Camera,
                Float = Settings.CamPanini,
                DefaultFloat = Settings.Defaults.CamPanini,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });
        }

        private static bool GlareOn()
        {
            return OwnEffectsOn() && (Settings.Glare == null || Settings.Glare.value);
        }

        private static bool PictureOn()
        {
            return LightOn() && Scope.Picture && (Settings.TakePicture == null || Settings.TakePicture.value);
        }

        /// <summary>An Unlock row of Render It!'s groups does something: Render It! is installed and enabled.</summary>
        private static bool RenderItRowShown()
        {
            return OtherMods.RenderItOn;
        }


        // ---- the catalog ----------------------------------------------------------------------

        private static void Build()
        {
            Settings.Init();

            if (_rows != null)
                return;

            _rows = new List<Row>();

            BuildPresets();
            BuildLight();
            BuildSky();
            BuildPicture();
            BuildCamera();
            BuildPerformance();
            BuildUnlock();
            BuildGeneralOptions();
            BuildHidden();
            LookPresets.Sync();
            Presets.Sync();
        }

        private static void Add(Row row)
        {
            _rows.Add(row);
        }

        /// <summary>
        /// Panel -> Presets, the first tab (the author, 2026-11-15: "First tab should just be the
        /// presets and quality"): the look, the quality, the player's own presets. Picking a look or a
        /// quality sets the rows it covers (UI/LookPresets.cs, UI/Presets.cs); it reads Custom once one
        /// of them is changed by hand. Looks stored by value, Custom last. No heading: one short list.
        /// </summary>
        private static void BuildPresets()
        {
            // No alpha line here since 2026-12-04 (the author: "In-game, in the panel, remove the ALPHA unvalidated
            // text"): the title bar's ALPHA and its amber badge say it (UI/Alpha.cs).

            Add(new Row
            {
                Kind = RowKind.Choice,
                Panel = PanelPage.Presets,
                Int = Settings.Look,
                DefaultInt = Settings.Defaults.Look,
                // Natural and Cinematic only since 2026-11-22 (the others retired: Settings.LookVivid's remarks).
                ChoiceValues = new[] { Settings.LookNatural, Settings.LookCinematic, Settings.LookCustom },
                ChoiceKeys = new[] { "Look.Natural", "Look.Cinematic", "Look.Custom" },
                Enabled = LightOn,
                AfterChange = LookPresets.Apply,
            });

            Add(new Row
            {
                Kind = RowKind.Choice,
                Panel = PanelPage.Presets,
                Int = Settings.Performance,
                DefaultInt = Settings.Defaults.Performance,
                ChoiceValues = new[] { Settings.PresetLow, Settings.PresetHigh, Settings.PresetCustom },
                ChoiceKeys = new[] { "Performance.Low", "Performance.High", "Performance.Custom" },
                Enabled = LightOn,
                AfterChange = Presets.Apply,
            });

            // The player's own presets (UI/MyPresets.cs): files in "LightAndShade presets", one per name.
            Add(new Row
            {
                Kind = RowKind.MyPresets,
                Panel = PanelPage.Presets,
                Id = "MyPresets",
                Enabled = LightOn,
            });

            Add(new Row
            {
                Kind = RowKind.SavePreset,
                Panel = PanelPage.Presets,
                Id = "SavePreset",
                Enabled = LightOn,
            });
        }

        /// <summary>Panel -> Light: the sun, the light in the shade, the air, the night.</summary>
        private static void BuildLight()
        {
            Add(new Row
            {
                Kind = RowKind.Status,
                Panel = PanelPage.Light,
                Id = "LightStatus",
                StatusText = () => LightController.Status,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Master = true,
                Bool = Settings.LightEnabled,
                DefaultBool = Settings.Defaults.LightEnabled,
                AfterChange = State("RealLight", OnOff(Settings.LightEnabled)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Group = "Sun",
                Bool = Settings.SunCurve,
                DefaultBool = Settings.Defaults.SunCurve,
                Enabled = GameSunOn,
                AfterChange = State("the game's sun on the real sun's curve", OnOff(Settings.SunCurve)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.LowSun,
                DefaultFloat = Settings.Defaults.LowSun,
                Min = 25f, Max = 100f, Step = 5f,
                Enabled = SunCurveOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.ClearSun,
                DefaultFloat = Settings.Defaults.ClearSun,
                Min = 50f, Max = 150f, Step = 5f,
                Enabled = GameSunOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Held = !Scope.Sun,
                Bool = Settings.TakeSun,
                DefaultBool = Settings.Defaults.TakeSun,
                Enabled = LightOn,
                AfterChange = State("the sun is RealLight's", OnOff(Settings.TakeSun)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Held = !Scope.Sun,
                Float = Settings.SunStrength,
                DefaultFloat = Settings.Defaults.SunStrength,
                Min = 25f, Max = 200f, Step = 5f,
                Enabled = SunOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Group = "Shade",
                Bool = Settings.TakeFill,
                DefaultBool = Settings.Defaults.TakeFill,
                Enabled = LightOn,
                AfterChange = State("the light in the shade is RealLight's", OnOff(Settings.TakeFill)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.ShadeFill,
                DefaultFloat = Settings.Defaults.ShadeFill,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = FillOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.ShadeBlue,
                DefaultFloat = Settings.Defaults.ShadeBlue,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = FillOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.ShadeByDirection,
                DefaultBool = Settings.Defaults.ShadeByDirection,
                Enabled = FillOn,
                AfterChange = State("the shade by direction", OnOff(Settings.ShadeByDirection)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.ShadeByPixel,
                DefaultBool = Settings.Defaults.ShadeByPixel,
                Enabled = FillOn,
                AfterChange = State("the shade by pixel", OnOff(Settings.ShadeByPixel)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.ShadeByPixelStrength,
                DefaultFloat = Settings.Defaults.ShadeByPixelStrength,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = PixelShadeOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Choice,
                Panel = PanelPage.Light,
                Int = Settings.ShadeByPixelSize,
                DefaultInt = Settings.Defaults.ShadeByPixelSize,
                ChoiceValues = new[] { Settings.PixelSizeFull, Settings.PixelSizeHalf },
                ChoiceKeys = new[] { "ShadeByPixelSize.Full", "ShadeByPixelSize.Half" },
                Enabled = PixelShadeOn,
                AfterChange = State("the shade by pixel's size",
                                    () => Settings.ShadeByPixelSize.value == Settings.PixelSizeHalf ? "half" : "full"),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.ShadeByPixelFast,
                DefaultBool = Settings.Defaults.ShadeByPixelFast,
                Enabled = PixelShadeOn,
                AfterChange = State("the shade by pixel's faster gather", OnOff(Settings.ShadeByPixelFast)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.BounceColour,
                DefaultBool = Settings.Defaults.BounceColour,
                Enabled = PixelShadeOn,
                AfterChange = State("the bounce's real colour", OnOff(Settings.BounceColour)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.CitySky,
                DefaultBool = Settings.Defaults.CitySky,
                Enabled = PixelShadeOn,
                AfterChange = State("the sky the city's height field hides", OnOff(Settings.CitySky)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.BentNormals,
                DefaultFloat = Settings.Defaults.BentNormals,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = PixelShadeOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.GroundBounce,
                DefaultFloat = Settings.Defaults.GroundBounce,
                Min = 0f, Max = 40f, Step = 1f,
                Enabled = FillOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.Buildings,
                DefaultFloat = Settings.Defaults.Buildings,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = FillOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Group = "Surfaces",
                Bool = Settings.Materials,
                DefaultBool = Settings.Defaults.Materials,
                Enabled = LightOn,
                AfterChange = State("real materials", OnOff(Settings.Materials)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.MaterialRoughness,
                DefaultFloat = Settings.Defaults.MaterialRoughness,
                Min = 30f, Max = 100f, Step = 5f,
                Enabled = MaterialsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.MaterialStrength,
                DefaultFloat = Settings.Defaults.MaterialStrength,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = MaterialsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.MaterialGlints,
                DefaultFloat = Settings.Defaults.MaterialGlints,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = MaterialsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.MaterialGroundGlint,
                DefaultFloat = Settings.Defaults.MaterialGroundGlint,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = MaterialsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.MaterialGroundRoughness,
                DefaultFloat = Settings.Defaults.MaterialGroundRoughness,
                Min = 30f, Max = 100f, Step = 5f,
                Enabled = () => MaterialsOn() && (Settings.MaterialGroundGlint == null || Settings.MaterialGroundGlint.value > 0f),
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.MaterialsByPixel,
                DefaultBool = Settings.Defaults.MaterialsByPixel,
                Enabled = LightOn,
                AfterChange = State("materials by pixel", OnOff(Settings.MaterialsByPixel)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.MaterialPixelStrength,
                DefaultFloat = Settings.Defaults.MaterialPixelStrength,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = ByPixelOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.MaterialRelief,
                DefaultFloat = Settings.Defaults.MaterialRelief,
                Min = 0f, Max = 300f, Step = 10f,
                Enabled = ByPixelOn,
                AfterChange = Changed,
            });

            // 2026-12-02, off by default: the smooth surfaces of the materials by pixel trace their mirror ray on the screen.
            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.MaterialScreenReflections,
                DefaultFloat = Settings.Defaults.MaterialScreenReflections,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = () => MaterialsOn() && ByPixelOn(),
                AfterChange = State("screen-space reflections", () => Settings.MaterialScreenReflections != null ? (Settings.MaterialScreenReflections.value * 100f).ToString("F0") + "%" : "?"),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.MaterialsFar,
                DefaultBool = Settings.Defaults.MaterialsPart,
                Enabled = ByPixelOn,
                AfterChange = State("materials by pixel, far buildings", OnOff(Settings.MaterialsFar)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.MaterialsOther,
                DefaultBool = Settings.Defaults.MaterialsPart,
                Enabled = ByPixelOn,
                AfterChange = State("materials by pixel, other buildings", OnOff(Settings.MaterialsOther)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.MaterialsVehicles,
                DefaultBool = Settings.Defaults.MaterialsPart,
                Enabled = ByPixelOn,
                AfterChange = State("materials by pixel, vehicles", OnOff(Settings.MaterialsVehicles)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.MaterialsProps,
                DefaultBool = Settings.Defaults.MaterialsPart,
                Enabled = ByPixelOn,
                AfterChange = State("materials by pixel, props", OnOff(Settings.MaterialsProps)),
            });


            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Light,
                Group = "Air",
                Float = Settings.Visibility,
                DefaultFloat = Settings.Defaults.Visibility,
                Min = 10f, Max = 100f, Step = 1f,
                Format = Kilometres,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.CloudLight,
                DefaultBool = Settings.Defaults.CloudLight,
                Enabled = AnyLightOn,
                AfterChange = State("clouds change the light", OnOff(Settings.CloudLight)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Group = "Night",
                Float = Settings.NightLevel,
                DefaultFloat = Settings.Defaults.NightLevel,
                Min = 0f, Max = 2000f, Step = 10f,
                Enabled = AnyLightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.DuskLight,
                DefaultFloat = Settings.Defaults.DuskLight,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = AnyLightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.CityGlow,
                DefaultFloat = Settings.Defaults.CityGlow,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = AnyLightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.NightColour,
                DefaultFloat = Settings.Defaults.NightColour,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = AnyLightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.LampFade,
                DefaultBool = Settings.Defaults.LampFade,
                Enabled = LightOn,
                AfterChange = State("the lamps' fade", OnOff(Settings.LampFade)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.LampBrightness,
                DefaultFloat = Settings.Defaults.LampBrightness,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.LampColour,
                DefaultFloat = Settings.Defaults.LampColour,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.LampReach,
                DefaultFloat = Settings.Defaults.LampReach,
                Min = 100f, Max = 300f, Step = 5f, // Max = LampScale.MostReach (the placed lamps' bounds)
                Enabled = LampFadeOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.SpotEdge,
                DefaultFloat = Settings.Defaults.SpotEdge,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.SpotSpill,
                DefaultFloat = Settings.Defaults.SpotSpill,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.LampShadows,
                DefaultBool = Settings.Defaults.LampShadows,
                Enabled = LightOn,
                AfterChange = State("spotlights' shadows", OnOff(Settings.LampShadows)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.StreetLampShadows,
                DefaultFloat = Settings.Defaults.StreetLampShadows,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = () => LightOn() && (Settings.LampShadows == null || Settings.LampShadows.value),
                AfterChange = Changed,
            });

            // Headlights' shadow (2026-12-02): off by default until the author has seen it in game; logged as it changes.
            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.HeadlightShadows,
                DefaultFloat = Settings.Defaults.HeadlightShadows,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = () => LightOn() && (Settings.LampShadows == null || Settings.LampShadows.value),
                AfterChange = State("headlights' shadows", () => Settings.HeadlightShadows != null ? (Settings.HeadlightShadows.value * 100f).ToString("F0") + "%" : "?"),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Group = "Vehicles",
                Float = Settings.CarLights,
                DefaultFloat = Settings.Defaults.CarLights,
                Min = 0f, Max = 1000f, Step = 10f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.CarReach,
                DefaultFloat = Settings.Defaults.CarReach,
                Min = 100f, Max = 600f, Step = 10f,
                Enabled = LampFadeOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.CarLightDistance,
                DefaultFloat = Settings.Defaults.CarLightDistance,
                Min = 100f, Max = 400f, Step = 10f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.HighBeams,
                DefaultFloat = Settings.Defaults.HighBeams,
                Min = 0f, Max = 300f, Step = 10f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.HeadlightVariety,
                DefaultBool = Settings.Defaults.HeadlightVariety,
                Enabled = LightOn,
                AfterChange = State("each car's own headlights", OnOff(Settings.HeadlightVariety)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.HeadlightWarm,
                DefaultFloat = Settings.Defaults.HeadlightWarm,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = HeadlightVarietyOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.HeadlightLed,
                DefaultFloat = Settings.Defaults.HeadlightLed,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = HeadlightVarietyOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.TailLights,
                DefaultFloat = Settings.Defaults.TailLights,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.BrakeLights,
                DefaultFloat = Settings.Defaults.BrakeLights,
                Min = 0f, Max = 500f, Step = 10f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.TailReach,
                DefaultFloat = Settings.Defaults.TailReach,
                Min = 40f, Max = 300f, Step = 10f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Light,
                Float = Settings.BrakeFade,
                DefaultFloat = Settings.Defaults.BrakeFade,
                Min = 0f, Max = 1f, Step = 0.05f,
                Format = Seconds,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Group = "Shadows",
                Bool = Settings.SunPass,
                DefaultBool = Settings.Defaults.SunPass,
                Enabled = LightOn,
                AfterChange = State("Light and Shade's lighting pass and shadow collector", OnOff(Settings.SunPass)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.ContactShadows,
                DefaultBool = Settings.Defaults.ContactShadows,
                Enabled = SunPassOn,
                AfterChange = State("contact shadows", OnOff(Settings.ContactShadows)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.ContactShadowLength,
                DefaultFloat = Settings.Defaults.ContactShadowLength,
                Min = 25f, Max = 200f, Step = 5f,
                Enabled = ContactShadowsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.SoftShadows,
                DefaultFloat = Settings.Defaults.SoftShadows,
                Min = 0f, Max = 400f, Step = 10f,
                Enabled = SunPassOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.SoftSunCloud,
                DefaultFloat = Settings.Defaults.SoftSunCloud,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = SunPassOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.SunCreases,
                DefaultFloat = Settings.Defaults.SunCreases,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = SunCreasesOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.ShadowFit,
                DefaultBool = Settings.Defaults.ShadowFit,
                Enabled = LightOn,
                AfterChange = State("the shadow cascades fitted to the zoom", OnOff(Settings.ShadowFit)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.CascadeTransition,
                DefaultBool = Settings.Defaults.CascadeTransition,
                Enabled = SunPassOn,
                AfterChange = State("the shadow cascades' transition", OnOff(Settings.CascadeTransition)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.LeafGlow,
                DefaultFloat = Settings.Defaults.LeafGlow,
                Min = 0f, Max = 300f, Step = 10f,
                Enabled = SunPassOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.Glints,
                DefaultFloat = Settings.Defaults.Glints,
                Min = 0f, Max = 400f, Step = 10f,
                Enabled = () => SunPassOn() && FillOn(),
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.GlintRoughness,
                DefaultFloat = Settings.Defaults.GlintRoughness,
                Min = 20f, Max = 100f, Step = 5f,
                Enabled = GlintsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.GlintSpread,
                DefaultFloat = Settings.Defaults.GlintSpread,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = GlintsOn,
                AfterChange = Changed,
            });

            // The back-scatter lobe (2026-12-03): added to every sun glint, the lighting pass's and the layer's (one material,
            // by pixel, the ground), so it acts while any of them draws.
            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.GlintBack,
                DefaultFloat = Settings.Defaults.GlintBack,
                Min = 0f, Max = 400f, Step = 10f,
                Enabled = () => GlintsOn() || MaterialsOn() || ByPixelOn(),
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.CityShadows,
                DefaultBool = Settings.Defaults.CityShadows,
                Enabled = SunPassOn,
                AfterChange = State("the city's shadows past the shadow distance", OnOff(Settings.CityShadows)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Bool = Settings.SunShadows,
                DefaultBool = Settings.Defaults.SunShadows,
                Enabled = LightOn,
                AfterChange = State("the sun's shadows follow its height", OnOff(Settings.SunShadows)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Float = Settings.LowSunShadows,
                DefaultFloat = Settings.Defaults.LowSunShadows,
                Min = 30f, Max = 100f, Step = 5f,
                Enabled = SunShadowsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Light,
                Group = "Shadows",
                Held = !Scope.Shadows,
                Bool = Settings.TakeShadows,
                DefaultBool = Settings.Defaults.TakeShadows,
                Enabled = LightOn,
                AfterChange = State("the shadows are RealLight's", OnOff(Settings.TakeShadows)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Light,
                Held = !Scope.Shadows,
                Float = Settings.ShadowStrength,
                DefaultFloat = Settings.Defaults.ShadowStrength,
                Min = 50f, Max = 100f, Step = 1f,
                Enabled = ShadowsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Choice,
                Panel = PanelPage.Light,
                Held = !Scope.Shadows,
                Int = Settings.ShadowQuality,
                DefaultInt = Settings.Defaults.ShadowQuality,
                ChoiceValues = new[] { 0, 1, 2, 3 },
                ChoiceKeys = new[] { "ShadowQuality.Low", "ShadowQuality.Medium", "ShadowQuality.High", "ShadowQuality.VeryHigh" },
                Enabled = ShadowsOn,
                AfterChange = Changed,
            });
        }

        /// <summary>
        /// Panel -> Unlock (step 10): Light and Shade sets all of it by default; each row hands one group
        /// back to the game's own settings and the player's other mods. The panel never names a mod:
        /// the rows a profile of Render It!'s would set show only while Render It! is on, and say
        /// "Unlock ..." (the author, 10-26). The LUT's is always there: the game's options have one.
        /// </summary>
        /// <summary>
        /// Panel -> Performance (2026-11-22): the game drawn with fewer calls (Performance/). Switches
        /// only, all on; in no look and no quality preset. Performance/PerfController follows them in
        /// a city; a switch whose hook is missing is greyed, as it could do nothing.
        /// </summary>
        private static void BuildPerformance()
        {
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.BatchProps,
                DefaultBool = Settings.Defaults.BatchProps,
                Enabled = () => Performance.PropBatcher.Replaced > 0 && Performance.RenderProbe.Replaced > 0,
                AfterChange = Said("props in batches", OnOff(Settings.BatchProps)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.InstanceProps,
                DefaultBool = Settings.Defaults.InstanceProps,
                Enabled = () => Performance.PropBatcher.Replaced > 0 && Performance.RenderProbe.Replaced > 0,
                AfterChange = Said("props on the graphics card", OnOff(Settings.InstanceProps)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.InstanceTrees,
                DefaultBool = Settings.Defaults.InstanceTrees,
                Enabled = () => Performance.TreeInstancer.Replaced > 0 && Performance.RenderProbe.Replaced > 0,
                AfterChange = Said("trees in batches", OnOff(Settings.InstanceTrees)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.GpuTrees,
                DefaultBool = Settings.Defaults.GpuTrees,
                Enabled = () => Performance.RenderProbe.Replaced > 0,
                AfterChange = Said("trees on the graphics card", OnOff(Settings.GpuTrees)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.TreeLoop,
                DefaultBool = Settings.Defaults.TreeLoop,
                Enabled = () => Performance.RenderProbe.Replaced > 0,
                AfterChange = Said("trees on every core", OnOff(Settings.TreeLoop)),
            });

            // Buildings, step 1 (2026-12-02): far buildings without the game's per-building work.
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.FastBuildings,
                DefaultBool = Settings.Defaults.FastBuildings,
                Enabled = () => Performance.FarBuildings.Replaced > 0,
                AfterChange = Said("faster far buildings", OnOff(Settings.FastBuildings)),
            });

            // Buildings' props (2026-12-02): each building's list worked out once, then redrawn from it.
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.FastBuildingProps,
                DefaultBool = Settings.Defaults.FastBuildingProps,
                Enabled = () => Performance.BuildingProps.Hooked,
                AfterChange = Said("faster building props", OnOff(Settings.FastBuildingProps)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.ShadowBudget,
                DefaultBool = Settings.Defaults.ShadowBudget,
                AfterChange = Said("the shadow budget", OnOff(Settings.ShadowBudget)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.FarMarkings,
                DefaultBool = Settings.Defaults.FarMarkings,
                Enabled = () => Performance.ImtFar.Hooked && Performance.ImtFar.Found,
                AfterChange = Said("far road markings", OnOff(Settings.FarMarkings)),
            });

            // The stutter probe (2026-12-03): "stutter:" lines in LightAndShade.log; the sampler only while the probe runs.
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.StutterProbe,
                DefaultBool = Settings.Defaults.StutterProbe,
                Enabled = () => Performance.StutterNative.Available,
                AfterChange = Said("the stutter probe", OnOff(Settings.StutterProbe)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.StutterSampler,
                DefaultBool = Settings.Defaults.StutterSampler,
                Enabled = () => Performance.StutterNative.Available && Settings.StutterProbe.value,
                AfterChange = Said("the stutter probe's stack sampler", OnOff(Settings.StutterSampler)),
            });

            // The allocation probe (2026-12-06): "alloc:" lines every 10 s, by type, thread and allocating code. Best
            // switched on BEFORE the game starts (armed at the mod's start: code compiled earlier is partly unseen).
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Performance,
                Bool = Settings.AllocProbe,
                DefaultBool = Settings.Defaults.AllocProbe,
                Enabled = () => Performance.StutterNative.Available,
                AfterChange = Said("the allocation probe", OnOff(Settings.AllocProbe)),
            });
        }

        /// <summary>A Performance switch's hook: said in the log; Performance/PerfController follows the switch.</summary>
        private static Action Said(string what, Func<string> value)
        {
            return () => Log.Msg("setting: " + what + " = " + value());
        }

        private static void BuildUnlock()
        {
            Add(new Row
            {
                Kind = RowKind.Status,
                Panel = PanelPage.Unlock,
                Id = "UnlockStatus",
                StatusText = () => Localization.Get("Unlock.Status"),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Unlock,
                Held = !Scope.Picture,
                Bool = Settings.KeepGameLut,
                DefaultBool = Settings.Defaults.KeepGameLut,
                Enabled = PictureOn,
                AfterChange = State("the player's colour LUT kept", OnOff(Settings.KeepGameLut)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Unlock,
                Bool = Settings.RenderItLight,
                DefaultBool = Settings.Defaults.RenderItLight,
                Enabled = LightOn,
                Shown = RenderItRowShown,
                AfterChange = State("Render It!'s light in Light and Shade's place", OnOff(Settings.RenderItLight)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Unlock,
                Bool = Settings.RenderItShadows,
                DefaultBool = Settings.Defaults.RenderItShadows,
                Enabled = LightOn,
                Shown = RenderItRowShown,
                AfterChange = State("Render It!'s shadows in Light and Shade's place", OnOff(Settings.RenderItShadows)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Unlock,
                Bool = Settings.RenderItFog,
                DefaultBool = Settings.Defaults.RenderItFog,
                Enabled = LightOn,
                Shown = RenderItRowShown,
                AfterChange = State("Render It!'s fog in Light and Shade's place", OnOff(Settings.RenderItFog)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Unlock,
                Bool = Settings.RenderItTextures,
                DefaultBool = Settings.Defaults.RenderItTextures,
                Enabled = LightOn,
                Shown = RenderItRowShown,
                AfterChange = State("Render It!'s texture sharpness in Light and Shade's place", OnOff(Settings.RenderItTextures)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Unlock,
                Bool = Settings.RenderItAntialiasing,
                DefaultBool = Settings.Defaults.RenderItAntialiasing,
                Enabled = LightOn,
                Shown = RenderItRowShown,
                AfterChange = State("Render It!'s anti-aliasing in Light and Shade's place", OnOff(Settings.RenderItAntialiasing)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Unlock,
                Bool = Settings.RenderItEffects,
                DefaultBool = Settings.Defaults.RenderItEffects,
                Enabled = LightOn,
                Shown = RenderItRowShown,
                AfterChange = State("Render It!'s effects (AO, bloom, colour grading) in Light and Shade's place", OnOff(Settings.RenderItEffects)),
            });
        }

        /// <summary>Panel -> Sky: the sky as it is drawn, apart from the light.</summary>
        private static void BuildSky()
        {
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Bool = Settings.TakeSky,
                DefaultBool = Settings.Defaults.TakeSky,
                Enabled = LightOn,
                AfterChange = State("the sky is RealLight's", OnOff(Settings.TakeSky)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Bool = Settings.OneAtmosphere,
                DefaultBool = Settings.Defaults.OneAtmosphere,
                Enabled = SkyOn,
                AfterChange = State("one atmosphere", OnOff(Settings.OneAtmosphere)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Bool = Settings.AtmosphereTwilight,
                DefaultBool = Settings.Defaults.AtmosphereTwilight,
                Enabled = AtmosphereOn,
                AfterChange = State("one atmosphere's twilight", OnOff(Settings.AtmosphereTwilight)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.TwilightBrightness,
                DefaultFloat = Settings.Defaults.TwilightBrightness,
                Min = 0f, Max = 1000f, Step = 10f,
                Enabled = AtmosphereTwilightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Bool = Settings.AtmosphereShade,
                DefaultBool = Settings.Defaults.AtmosphereShade,
                Enabled = AtmosphereOn,
                AfterChange = State("the shade's light from one atmosphere", OnOff(Settings.AtmosphereShade)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Bool = Settings.SkyAtSunset,
                DefaultBool = Settings.Defaults.SkyAtSunset,
                Enabled = SkyOn,
                AfterChange = State("the sky at sunrise and sunset", OnOff(Settings.SkyAtSunset)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Group = "SunDisc",
                Float = Settings.SunDiscBrightness,
                DefaultFloat = Settings.Defaults.SunDiscBrightness,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = SkyOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.SunDiscSize,
                DefaultFloat = Settings.Defaults.SunDiscSize,
                Min = 25f, Max = 300f, Step = 5f,
                Enabled = SkyOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Bool = Settings.SunGlare,
                DefaultBool = Settings.Defaults.SunGlare,
                Enabled = SkyOn,
                AfterChange = State("the sun's glare", OnOff(Settings.SunGlare)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.SunRays,
                DefaultFloat = Settings.Defaults.SunRays,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = SunGlareOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.SunFlare,
                DefaultFloat = Settings.Defaults.SunFlare,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = SunGlareOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Group = "Moon",
                Bool = Settings.Moon,
                DefaultBool = Settings.Defaults.Moon,
                Enabled = LightOn,
                AfterChange = State("Light and Shade's moon", OnOff(Settings.Moon)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.MoonBrightness,
                DefaultFloat = Settings.Defaults.MoonBrightness,
                Min = 10f, Max = 300f, Step = 5f,
                Enabled = MoonOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.MoonSize,
                DefaultFloat = Settings.Defaults.MoonSize,
                Min = 25f, Max = 300f, Step = 5f,
                Enabled = MoonOn,
                AfterChange = Changed,
            });

            // Light and Shade's stars (2026-11-27, the author's ask: Lighting/StarSky.cs, StarOverlay.cs). Not part of any look.
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Group = "Stars",
                Bool = Settings.Stars,
                DefaultBool = Settings.Defaults.Stars,
                Enabled = LightOn,
                AfterChange = State("Light and Shade's stars", OnOff(Settings.Stars)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.StarBrightness,
                DefaultFloat = Settings.Defaults.StarBrightness,
                Min = 10f, Max = 400f, Step = 5f,
                Enabled = StarsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.LightPollution,
                DefaultFloat = Settings.Defaults.LightPollution,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = StarsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.StarTwinkle,
                DefaultFloat = Settings.Defaults.StarTwinkle,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = StarsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.MilkyWay,
                DefaultFloat = Settings.Defaults.MilkyWay,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = StarsOn,
                AfterChange = Changed,
            });

            // The Cinematic look's city glow dome (2026-11-21, the author's ask: Lighting/CityDome.cs). Not part of any look, so
            // changing them never makes the look read Custom; they act only while the look's Cinematic sky (SkyStyle) is on.
            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Group = "CityDome",
                Float = Settings.CityDomeBrightness,
                DefaultFloat = Settings.Defaults.CityDomeBrightness,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = CityDomeOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.CityDomeSpread,
                DefaultFloat = Settings.Defaults.CityDomeSpread,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = CityDomeOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Group = "Below",
                Bool = Settings.SkyBelow,
                DefaultBool = Settings.Defaults.SkyBelow,
                Enabled = SkyOn,
                AfterChange = State("the sky below the horizon, the map's edge faded into it", OnOff(Settings.SkyBelow)),
            });

            Add(new Row
            {
                Kind = RowKind.Choice,
                Panel = PanelPage.Sky,
                Int = Settings.SkyBelowLook,
                DefaultInt = Settings.Defaults.SkyBelowLook,
                ChoiceValues = new[] { 0, 1 },
                ChoiceKeys = new[] { "SkyBelowLook.Haze", "SkyBelowLook.Sky" },
                Enabled = BelowOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Sky,
                Float = Settings.EdgeFade,
                DefaultFloat = Settings.Defaults.EdgeFade,
                Min = 0.25f, Max = 4f, Step = 0.25f,
                Format = KilometresFine,
                Enabled = BelowOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Group = "Reflections",
                Bool = Settings.SkyReflections,
                DefaultBool = Settings.Defaults.SkyReflections,
                Enabled = SkyOn,
                AfterChange = State("the reflections show the real sky", OnOff(Settings.SkyReflections)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Float = Settings.SkyReflectionStrength,
                DefaultFloat = Settings.Defaults.SkyReflectionStrength,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = ReflectionsOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Group = "Distance",
                Held = !Scope.Air,
                Bool = Settings.TakeAir,
                DefaultBool = Settings.Defaults.TakeAir,
                Enabled = LightOn,
                AfterChange = State("the air is RealLight's", OnOff(Settings.TakeAir)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Held = !Scope.Air,
                Float = Settings.AirHaze,
                DefaultFloat = Settings.Defaults.AirHaze,
                Min = 0f, Max = 300f, Step = 5f,
                Enabled = AirOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Sky,
                Held = !Scope.Air,
                Float = Settings.AirStart,
                DefaultFloat = Settings.Defaults.AirStart,
                Min = 0f, Max = 10f, Step = 0.25f,
                Format = KilometresFine,
                Enabled = AirOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Held = !Scope.Air,
                Float = Settings.HazeColour,
                DefaultFloat = Settings.Defaults.HazeColour,
                // The warm side only (Air.WarmHaze): the sky look's blue above 0% went with the look (2026-11-14).
                Min = -100f, Max = 0f, Step = 5f,
                Enabled = AirOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Sky,
                Held = !Scope.Air,
                Bool = Settings.CityShafts,
                DefaultBool = Settings.Defaults.CityShafts,
                Enabled = AirOn,
                AfterChange = State("light shafts", OnOff(Settings.CityShafts)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Sky,
                Held = !Scope.Air,
                Float = Settings.CityShaftStrength,
                DefaultFloat = Settings.Defaults.CityShaftStrength,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = ShaftsOn,
                AfterChange = Changed,
            });
        }

        /// <summary>
        /// Panel -> Picture: how the light looks on the screen -- Light and Shade's picture in the game's
        /// tonemapper's place (step 9) and the player's LUT kept or not, then the tone by the sun.
        /// Held: the exposure and the 10-02 picture's sliders (step 9's picture is fitted, not set).
        /// </summary>
        private static void BuildPicture()
        {
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Picture,
                Held = !Scope.Picture,
                Bool = Settings.TakePicture,
                DefaultBool = Settings.Defaults.TakePicture,
                Enabled = LightOn,
                AfterChange = State("the picture is RealLight's", OnOff(Settings.TakePicture)),
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Picture,
                Group = "Tone",
                Bool = Settings.Tone,
                DefaultBool = Settings.Defaults.Tone,
                Enabled = LightOn,
                AfterChange = State("the tone by the sun", OnOff(Settings.Tone)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Float = Settings.ToneStrength,
                DefaultFloat = Settings.Defaults.ToneStrength,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = ToneOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Float = Settings.ToneColour,
                DefaultFloat = Settings.Defaults.ToneColour,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = ToneOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Float = Settings.DuskTone,
                DefaultFloat = Settings.Defaults.DuskTone,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = ToneOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Float = Settings.Definition,
                DefaultFloat = Settings.Defaults.Definition,
                Min = 0f, Max = 200f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Float = Settings.DefinitionTrees,
                DefaultFloat = Settings.Defaults.DefinitionTrees,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Float = Settings.ColouredLights,
                DefaultFloat = Settings.Defaults.ColouredLights,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Picture,
                Group = "Sharpness",
                Bool = Settings.Sharpening,
                DefaultBool = Settings.Defaults.Sharpening,
                Enabled = OwnAntialiasingOn,
                AfterChange = State("the sharpening", OnOff(Settings.Sharpening)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Float = Settings.SharpeningStrength,
                DefaultFloat = Settings.Defaults.SharpeningStrength,
                Min = 0f, Max = 100f, Step = 5f,
                Enabled = SharpeningOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Panel = PanelPage.Picture,
                Group = "Glare",
                Bool = Settings.Glare,
                DefaultBool = Settings.Defaults.Glare,
                Enabled = OwnEffectsOn,
                AfterChange = State("the glare", OnOff(Settings.Glare)),
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Float = Settings.GlareStrength,
                DefaultFloat = Settings.Defaults.GlareStrength,
                Min = 0f, Max = 20f, Step = 0.5f,
                Enabled = GlareOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Float = Settings.NightAir,
                DefaultFloat = Settings.Defaults.NightAir,
                Min = 0f, Max = 300f, Step = 10f,
                Enabled = GlareOn,
                AfterChange = Changed,
            });

            // The 10-02 picture's: held whatever the scope (Light and Shade's exposure is the independence
            // plan's step 2; step 9's picture has no contrast, colour or white balance to set).
            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Picture,
                Held = true,
                Float = Settings.Exposure,
                DefaultFloat = Settings.Defaults.Exposure,
                Min = -3f, Max = 3f, Step = 0.1f,
                Format = Stops,
                Enabled = LightOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Held = true,
                Float = Settings.Contrast,
                DefaultFloat = Settings.Defaults.Contrast,
                Min = 50f, Max = 200f, Step = 1f,
                Enabled = PictureOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Percent,
                Panel = PanelPage.Picture,
                Held = true,
                Float = Settings.Saturation,
                DefaultFloat = Settings.Defaults.Saturation,
                Min = 0f, Max = 200f, Step = 1f,
                Enabled = PictureOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Picture,
                Group = "WhiteBalance",
                Held = true,
                Float = Settings.Temperature,
                DefaultFloat = Settings.Defaults.Temperature,
                Min = -100f, Max = 100f, Step = 1f,
                Format = Signed,
                Enabled = PictureOn,
                AfterChange = Changed,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Panel = PanelPage.Picture,
                Held = true,
                Float = Settings.Tint,
                DefaultFloat = Settings.Defaults.Tint,
                Min = -100f, Max = 100f, Step = 1f,
                Format = Signed,
                Enabled = PictureOn,
                AfterChange = Changed,
            });
        }

        /// <summary>The game's options page: the mod itself, not the light.</summary>
        private static void BuildGeneralOptions()
        {
            // First: whoever cannot read the rest must find this one.
            Add(new Row
            {
                Kind = RowKind.Choice,
                Options = OptionsPage.General,
                Group = "Language",
                Int = Settings.Language,
                DefaultInt = Settings.Defaults.Language,
                ChoiceValues = Localization.LanguageChoices(),
                ChoiceText = Localization.LanguageName,
                AfterChange = () =>
                {
                    Log.Msg("setting: language = " + Localization.CurrentCode +
                            (Settings.Language != null && Settings.Language.value == 0 ? " (the game's)" : " (chosen)"));
                    ModController.RebuildPanel();
                },
            });

            Add(new Row
            {
                Kind = RowKind.Key,
                Options = OptionsPage.General,
                Group = "Panel",
                Key = Settings.PanelKey,
                DefaultKey = Settings.DefaultPanelKey,
            });

            Add(new Row
            {
                Kind = RowKind.Key,
                Options = OptionsPage.General,
                Key = Settings.ToggleKey,
                DefaultKey = Settings.DefaultToggleKey,
            });

            // The panels' look (ModsLibCS1, Volumetric Weather's and Real Glass's row). Stored by
            // value, append only; listed with the default (Frosted glass) first and the old look last.
            // A change rebuilds the panel where it stands, the camera popup and the HUD button.
            // THE ALPHA (2026-12-02): no row (Vanilla only, UI/PanelLook.cs); kept in the file, unused.
            Add(new Row
            {
                Kind = RowKind.Choice,
                Int = Settings.PanelSkin,
                DefaultInt = Settings.Defaults.PanelSkin,
                ChoiceKeys = new[] { "PanelSkin.Frosted", "PanelSkin.SeeThrough", "PanelSkin.GameBlue", "PanelSkin.Vanilla" },
                ChoiceValues = new[]
                {
                    (int)ModsLibCS1.UI.Skin.Frosted, (int)ModsLibCS1.UI.Skin.SeeThrough,
                    (int)ModsLibCS1.UI.Skin.GameBlue, (int)ModsLibCS1.UI.Skin.Vanilla,
                },
                AfterChange = () =>
                {
                    Log.Msg("setting: panel look = " + PanelLook.Skin);
                    ModController.RebuildPanel();
                    ModController.RefreshButton();
                    Zoom.ZoomController.RebuildPanel();
                },
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Options = OptionsPage.General,
                Group = "Diagnostics",
                Bool = Settings.DetailedLogging,
                DefaultBool = Settings.Defaults.DetailedLogging,
                AfterChange = Log.ReportLevel,
            });

            // "Measure each feature's cost" (Benchmark.Run) taken off the page 2026-12-06 (the author): Benchmark.cs kept, nothing starts it.

            Add(new Row
            {
                Kind = RowKind.Button,
                Options = OptionsPage.General,
                Group = "StartingOver",
                Id = "ResetAll",
                OnClick = ConfirmReset,
            });
        }

        /// <summary>Settings that are live but have no row anywhere: a reset and the file must reach them too.</summary>
        private static void BuildHidden()
        {
            // No row while the mod shows no button (ModController.ButtonShown, 2026-12-06): kept in the file.
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Bool = Settings.UseUnifiedUI,
                DefaultBool = Settings.Defaults.UseUnifiedUI,
                AfterChange = ModController.RefreshButton,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Float = Settings.HudButtonX,
                DefaultFloat = Settings.Defaults.HudButtonX,
                Min = 0f, Max = 10000f, Step = 1f,
                Format = Steps,
                AfterChange = ModController.PlaceHudButton,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Float = Settings.HudButtonY,
                DefaultFloat = Settings.Defaults.HudButtonY,
                Min = 0f, Max = 10000f, Step = 1f,
                Format = Steps,
                AfterChange = ModController.PlaceHudButton,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Float = Settings.CameraFieldOfView,
                DefaultFloat = Settings.Defaults.CameraFieldOfView,
                Min = 10f, Max = 75f, Step = 0.1f, // Zoom.CameraZoom.Min/MaxFieldOfView
                Format = Steps,
                AfterChange = Zoom.ZoomController.FieldOfViewChanged,
            });

            Add(new Row
            {
                Kind = RowKind.Value,
                Float = Settings.CameraZoom,
                DefaultFloat = Settings.Defaults.CameraZoom,
                Min = 1f, Max = 100f, Step = 0.01f, // Zoom.CameraZoom.MaxZoom
                Format = Steps,
                AfterChange = Zoom.ZoomController.FieldOfViewChanged,
            });

            // The author's DLSS 5 capture (Ctrl+F10): no row, read at a city's load (Loader.cs).
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Bool = Settings.LookCapture,
                DefaultBool = Settings.Defaults.LookCapture,
            });

            // The violet night sky (2026-11-19): carried by the Cinematic look alone, no row shows it (the sky's
            // colour is never a setting; this look is the author's one exception). 1 = Cinematic's level.
            Add(new Row
            {
                Kind = RowKind.Value,
                Float = Settings.NightSky,
                DefaultFloat = Settings.Defaults.NightSky,
                Min = 0f, Max = 2f, Step = 0.05f,
                Format = Steps,
                AfterChange = Changed,
            });

            // Cinematic's blue hour (2026-11-19, Lighting/BlueHour.cs): carried by the Cinematic look alone, no row shows it. 1 = Cinematic's.
            Add(new Row
            {
                Kind = RowKind.Value,
                Float = Settings.BlueHour,
                DefaultFloat = Settings.Defaults.BlueHour,
                Min = 0f, Max = 1f, Step = 0.05f,
                Format = Steps,
                AfterChange = Changed,
            });

            // Cinematic's sky (2026-11-20, Lighting/SkyStyle.cs): carried by the Cinematic look alone, no row shows it. 1 = Cinematic's.
            Add(new Row
            {
                Kind = RowKind.Value,
                Float = Settings.SkyStyle,
                DefaultFloat = Settings.Defaults.SkyStyle,
                Min = 0f, Max = 1f, Step = 0.05f,
                Format = Steps,
                AfterChange = Changed,
            });

            // Cinematic's light shafts (2026-11-20, Lighting/SunGlare.cs): carried by the Cinematic look alone, no row shows it. 1 = Cinematic's.
            Add(new Row
            {
                Kind = RowKind.Value,
                Float = Settings.SunShafts,
                DefaultFloat = Settings.Defaults.SunShafts,
                Min = 0f, Max = 1f, Step = 0.05f,
                Format = Steps,
                AfterChange = Changed,
            });

            // Cinematic's way with lights (2026-11-19): carried by the Cinematic look alone, no row shows it. Narrow spots wash
            // the walls they graze (Lamps.Wash); Light Maker's lights read the same share (_RLLightStyle). 1 = Cinematic's.
            Add(new Row
            {
                Kind = RowKind.Value,
                Float = Settings.LightStyle,
                DefaultFloat = Settings.Defaults.LightStyle,
                Min = 0f, Max = 1f, Step = 0.05f,
                Format = Steps,
                AfterChange = Changed,
            });

            // The panel's open groups (UI/RowList.cs folds the rest).
            Add(new Row
            {
                Kind = RowKind.Value,
                Text = Settings.PanelOpenGroups,
                DefaultText = Settings.Defaults.PanelOpenGroups,
            });

            // Light and Shade's "RealLight" profile picked once in Real Glass / Volumetric Weather (SisterProfiles.cs). No row.
            Add(new Row
            {
                Kind = RowKind.Toggle,
                Bool = Settings.RealGlassProfileSet,
                DefaultBool = false,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Bool = Settings.WeatherProfileSet,
                DefaultBool = false,
            });

            Add(new Row
            {
                Kind = RowKind.Toggle,
                Bool = Settings.WeatherProfileLean,
                DefaultBool = false,
            });

            // What the reset icons put back (2026-12-02): the look and the quality tier last picked or matched,
            // kept while those rows read Custom (UI/LookPresets.cs, UI/Presets.cs). No row.
            Add(new Row
            {
                Kind = RowKind.Choice,
                Int = Settings.LookBase,
                DefaultInt = Settings.Defaults.LookBase,
                ChoiceValues = new[] { Settings.LookNatural, Settings.LookCinematic },
                ChoiceKeys = new[] { "Look.Natural", "Look.Cinematic" },
            });

            Add(new Row
            {
                Kind = RowKind.Choice,
                Int = Settings.PerformanceBase,
                DefaultInt = Settings.Defaults.PerformanceBase,
                ChoiceValues = new[] { Settings.PresetLow, Settings.PresetHigh },
                ChoiceKeys = new[] { "Performance.Low", "Performance.High" },
            });
        }

        private static void ConfirmReset()
        {
            try
            {
                ConfirmPanel.ShowModal(Mod.DisplayName, Localization.Get("ResetAll.Confirm"),
                    (component, result) =>
                    {
                        if (result != 1)
                        {
                            Log.Msg("settings: reset cancelled");
                            return;
                        }

                        ResetAll();
                        RefreshAllUIs();
                    });
            }
            catch (Exception e)
            {
                Log.Error("Could not ask about resetting the settings, so nothing was changed.", e);
            }
        }
    }
}
