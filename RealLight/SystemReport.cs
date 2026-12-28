using System;
using ColossalFramework;
using ColossalFramework.Plugins;
using UnityEngine;

namespace RealLight
{
    /// <summary>The always-on lines about the machine, the settings and the other lighting mods, written when a city loads.</summary>
    public static class SystemReport
    {
        private static bool _written;

        public static void Write()
        {
            if (_written)
                return;

            _written = true;

            try
            {
                Log.Msg("system: " + Screen.width + "x" + Screen.height +
                        (Screen.fullScreen ? " fullscreen" : " windowed") +
                        " | GPU '" + SystemInfo.graphicsDeviceName + "' " + SystemInfo.graphicsMemorySize + " MB, " +
                        SystemInfo.graphicsDeviceVersion +
                        " | Unity " + Application.unityVersion +
                        ", colour space " + QualitySettings.activeColorSpace);

                // Every switch that can replace what is drawn, whatever the logging level.
                Log.Msg("features: RealLight=" + On(Settings.LightEnabled, Settings.Defaults.LightEnabled) +
                        " | shade=" + On(Settings.TakeFill, Settings.Defaults.TakeFill) +
                        " sky=" + On(Settings.TakeSky, Settings.Defaults.TakeSky) + " cubemap=" + On(Settings.CubemapSky, Settings.Defaults.CubemapSky) +
                        " at sunset=" + On(Settings.SkyAtSunset, Settings.Defaults.SkyAtSunset) +
                        " one atmosphere=" + On(Settings.OneAtmosphere, Settings.Defaults.OneAtmosphere) +
                        " its twilight=" + On(Settings.AtmosphereTwilight, Settings.Defaults.AtmosphereTwilight) +
                        " " + Percent(Settings.TwilightBrightness, Settings.Defaults.TwilightBrightness) +
                        " its shade=" + On(Settings.AtmosphereShade, Settings.Defaults.AtmosphereShade) +
                        " | held off in this version:" + (Scope.Sun ? "" : " the physical sun") + (Scope.Shadows ? "" : " the 10-02 shadow rows") +
                        (Scope.Air ? "" : " air") + (Scope.Picture ? " the exposure slider" : " picture+exposure") +
                        " | picture=" + On(Settings.TakePicture, Settings.Defaults.TakePicture) +
                        " keep my LUT=" + On(Settings.KeepGameLut, Settings.Defaults.KeepGameLut) +
                        " | shade fill " + Percent(Settings.ShadeFill, Settings.Defaults.ShadeFill) +
                        " blue " + Percent(Settings.ShadeBlue, Settings.Defaults.ShadeBlue) +
                        " by direction=" + On(Settings.ShadeByDirection, Settings.Defaults.ShadeByDirection) +
                        " by pixel=" + On(Settings.ShadeByPixel, Settings.Defaults.ShadeByPixel) +
                        " " + Percent(Settings.ShadeByPixelStrength, Settings.Defaults.ShadeByPixelStrength) +
                        " slices " + (Settings.ShadeByPixelSlices != null ? Settings.ShadeByPixelSlices.value : Settings.Defaults.ShadeByPixelSlices) +
                        " real colour=" + On(Settings.BounceColour, Settings.Defaults.BounceColour) +
                        " faster gather=" + On(Settings.ShadeByPixelFast, Settings.Defaults.ShadeByPixelFast) +
                        " sky off the screen=" + On(Settings.CitySky, Settings.Defaults.CitySky) +
                        " ground " + Percent(Settings.GroundBounce, Settings.Defaults.GroundBounce) +
                        " buildings " + Percent(Settings.Buildings, Settings.Defaults.Buildings) +
                        " real materials=" + On(Settings.Materials, Settings.Defaults.Materials) +
                        " roughness " + Percent(Settings.MaterialRoughness, Settings.Defaults.MaterialRoughness) +
                        " " + Percent(Settings.MaterialStrength, Settings.Defaults.MaterialStrength) +
                        " glints " + Percent(Settings.MaterialGlints, Settings.Defaults.MaterialGlints) +
                        " ground glint " + Percent(Settings.MaterialGroundGlint, Settings.Defaults.MaterialGroundGlint) +
                        " rough " + Percent(Settings.MaterialGroundRoughness, Settings.Defaults.MaterialGroundRoughness) +
                        " by pixel=" + On(Settings.MaterialsByPixel, Settings.Defaults.MaterialsByPixel) +
                        " " + Percent(Settings.MaterialPixelStrength, Settings.Defaults.MaterialPixelStrength) +
                        " relief " + Percent(Settings.MaterialRelief, Settings.Defaults.MaterialRelief) +
                        " screen reflections " + Percent(Settings.MaterialScreenReflections, Settings.Defaults.MaterialScreenReflections) +
                        " far=" + On(Settings.MaterialsFar, Settings.Defaults.MaterialsPart) +
                        " other=" + On(Settings.MaterialsOther, Settings.Defaults.MaterialsPart) +
                        " vehicles=" + On(Settings.MaterialsVehicles, Settings.Defaults.MaterialsPart) +
                        " props=" + On(Settings.MaterialsProps, Settings.Defaults.MaterialsPart) +
                        " visibility " + Number(Settings.Visibility, Settings.Defaults.Visibility, "F0") + " km" +
                        " clouds=" + On(Settings.CloudLight, Settings.Defaults.CloudLight) +
                        " night " + Percent(Settings.NightLevel, Settings.Defaults.NightLevel) +
                        " dusk " + Percent(Settings.DuskLight, Settings.Defaults.DuskLight) +
                        " city glow " + Percent(Settings.CityGlow, Settings.Defaults.CityGlow) +
                        " night colour " + Percent(Settings.NightColour, Settings.Defaults.NightColour) +
                        " night sky " + (Settings.NightSky != null && Settings.NightSky.value > 0f
                            ? Percent(Settings.NightSky, Settings.Defaults.NightSky) + " (the Cinematic look's violet sky, no row)"
                            : "off") +
                        " blue hour " + (Settings.BlueHour != null && Settings.BlueHour.value > 0f
                            ? Percent(Settings.BlueHour, Settings.Defaults.BlueHour) + " (the Cinematic look's violet sky, light and tone from sunset to -6 deg, gone by -12, no row)"
                            : "off") +
                        " sky style " + (Settings.SkyStyle != null && Settings.SkyStyle.value > 0f
                            ? Percent(Settings.SkyStyle, Settings.Defaults.SkyStyle) + " (the Cinematic look's twilight, purple light and navy night, no row)"
                            : "off") +
                        " city glow dome " + Percent(Settings.CityDomeBrightness, Settings.Defaults.CityDomeBrightness) +
                        " spread " + Percent(Settings.CityDomeSpread, Settings.Defaults.CityDomeSpread) +
                        " sun shafts " + (Settings.SunShafts != null && Settings.SunShafts.value > 0f
                            ? Percent(Settings.SunShafts, Settings.Defaults.SunShafts) + " (Sky tab, Sun shafts)"
                            : "off") +
                        " light style " + (Settings.LightStyle != null && Settings.LightStyle.value > 0f
                            ? Percent(Settings.LightStyle, Settings.Defaults.LightStyle) + " (the Cinematic look's way with lights, no row)"
                            : "off") +
                        " lamps fade=" + On(Settings.LampFade, Settings.Defaults.LampFade) +
                        " brightness " + Percent(Settings.LampBrightness, Settings.Defaults.LampBrightness) +
                        " colour " + Percent(Settings.LampColour, Settings.Defaults.LampColour) +
                        " headlights " + Percent(Settings.CarLights, Settings.Defaults.CarLights) +
                        " to " + Percent(Settings.CarReach, Settings.Defaults.CarReach) +
                        " seen to " + Percent(Settings.CarLightDistance, Settings.Defaults.CarLightDistance) +
                        " high beams " + Percent(Settings.HighBeams, Settings.Defaults.HighBeams) +
                        " variety=" + On(Settings.HeadlightVariety, Settings.Defaults.HeadlightVariety) +
                        " (warm " + Percent(Settings.HeadlightWarm, Settings.Defaults.HeadlightWarm) +
                        " LED " + Percent(Settings.HeadlightLed, Settings.Defaults.HeadlightLed) + ")" +
                        " tail " + Percent(Settings.TailLights, Settings.Defaults.TailLights) +
                        " brake " + Percent(Settings.BrakeLights, Settings.Defaults.BrakeLights) +
                        " tail reach " + Percent(Settings.TailReach, Settings.Defaults.TailReach) +
                        " brake fade " + Number(Settings.BrakeFade, Settings.Defaults.BrakeFade, "F2") + " s" +
                        " reach " + Percent(Settings.LampReach, Settings.Defaults.LampReach) +
                        " spot edge " + Percent(Settings.SpotEdge, Settings.Defaults.SpotEdge) +
                        " spot spill " + Percent(Settings.SpotSpill, Settings.Defaults.SpotSpill) +
                        " spot shadows=" + On(Settings.LampShadows, Settings.Defaults.LampShadows) +
                        " every street lamp's " + Percent(Settings.StreetLampShadows, Settings.Defaults.StreetLampShadows) +
                        " headlights' " + Percent(Settings.HeadlightShadows, Settings.Defaults.HeadlightShadows) +
                        " small halos=" + On(Settings.SmallHalos, Settings.Defaults.SmallHalos) +
                        " | Render It!'s chosen for: light=" + On(Settings.RenderItLight, Settings.Defaults.RenderItLight) +
                        " shadows=" + On(Settings.RenderItShadows, Settings.Defaults.RenderItShadows) +
                        " fog=" + On(Settings.RenderItFog, Settings.Defaults.RenderItFog) +
                        " textures=" + On(Settings.RenderItTextures, Settings.Defaults.RenderItTextures) +
                        " anti-aliasing=" + On(Settings.RenderItAntialiasing, Settings.Defaults.RenderItAntialiasing) +
                        " effects=" + On(Settings.RenderItEffects, Settings.Defaults.RenderItEffects) +
                        " (else Light and Shade's own)" +
                        " | the game's sun on the real sun's curve=" + On(Settings.SunCurve, Settings.Defaults.SunCurve) +
                        " under a clear sky " + Percent(Settings.ClearSun, Settings.Defaults.ClearSun) +
                        " at least " + Percent(Settings.LowSun, Settings.Defaults.LowSun) + " of it" +
                        " | sun pass=" + On(Settings.SunPass, Settings.Defaults.SunPass) +
                        " contact shadows=" + On(Settings.ContactShadows, Settings.Defaults.ContactShadows) +
                        " " + Percent(Settings.ContactShadowLength, Settings.Defaults.ContactShadowLength) +
                        " past their distance=" + On(Settings.CityShadows, Settings.Defaults.CityShadows) +
                        " soft=" + Percent(Settings.SoftShadows, Settings.Defaults.SoftShadows) +
                        " soft sun under cloud=" + Percent(Settings.SoftSunCloud, Settings.Defaults.SoftSunCloud) +
                        " creases in sunlight=" + Percent(Settings.SunCreases, Settings.Defaults.SunCreases) +
                        " through leaves=" + Percent(Settings.LeafGlow, Settings.Defaults.LeafGlow) +
                        " glints=" + Percent(Settings.Glints, Settings.Defaults.Glints) +
                        " rough " + Percent(Settings.GlintRoughness, Settings.Defaults.GlintRoughness) +
                        " spread " + Percent(Settings.GlintSpread, Settings.Defaults.GlintSpread) +
                        " back-scatter " + Percent(Settings.GlintBack, Settings.Defaults.GlintBack) +
                        " cascades by the zoom=" + On(Settings.ShadowFit, Settings.Defaults.ShadowFit) +
                        " cascade transition=" + On(Settings.CascadeTransition, Settings.Defaults.CascadeTransition) +
                        " | sun's shadows follow its height=" + On(Settings.SunShadows, Settings.Defaults.SunShadows) +
                        " low sun keeps " + Percent(Settings.LowSunShadows, Settings.Defaults.LowSunShadows) +
                        " | tone by the sun=" + On(Settings.Tone, Settings.Defaults.Tone) +
                        " " + Percent(Settings.ToneStrength, Settings.Defaults.ToneStrength) +
                        " colour " + Percent(Settings.ToneColour, Settings.Defaults.ToneColour) +
                        " dusk and night " + Percent(Settings.DuskTone, Settings.Defaults.DuskTone) +
                        " by day " + Percent(Settings.DayTone, Settings.Defaults.DayTone) +
                        " sunlit detail " + Percent(Settings.SunlitDetail, Settings.Defaults.SunlitDetail) +
                        " definition " + Percent(Settings.Definition, Settings.Defaults.Definition) +
                        " on trees " + Percent(Settings.DefinitionTrees, Settings.Defaults.DefinitionTrees) +
                        " | sharpening=" + On(Settings.Sharpening, Settings.Defaults.Sharpening) +
                        " " + Percent(Settings.SharpeningStrength, Settings.Defaults.SharpeningStrength) +
                        " glare=" + On(Settings.Glare, Settings.Defaults.Glare) +
                        " " + Percent(Settings.GlareStrength, Settings.Defaults.GlareStrength) +
                        " night air " + Percent(Settings.NightAir, Settings.Defaults.NightAir) +
                        " | sky: the model's own colour and brightness" +
                        " | below the horizon=" + On(Settings.SkyBelow, Settings.Defaults.SkyBelow) +
                        " look " + ((Settings.SkyBelowLook != null ? Settings.SkyBelowLook.value : Settings.Defaults.SkyBelowLook) == 1 ? "the sky carries on" : "haze over the ground") +
                        " edge fade " + Number(Settings.EdgeFade, Settings.Defaults.EdgeFade, "F2") + " km" +
                        " softness " + Percent(Settings.HorizonBlend, Settings.Defaults.HorizonBlend) +
                        " | reflections of the real sky=" + On(Settings.SkyReflections, Settings.Defaults.SkyReflections) +
                        " " + Percent(Settings.SkyReflectionStrength, Settings.Defaults.SkyReflectionStrength) +
                        " (the map's own water: Real Glass's Water tab)");

                Log.Msg("keys: panel " + Key(Settings.PanelKey) + ", on/off " + Key(Settings.ToggleKey) +
                        ", Unified UI wanted=" + On(Settings.UseUnifiedUI, Settings.Defaults.UseUnifiedUI) +
                        ", panel look=" + UI.PanelLook.Skin +
                        " | the DLSS 5 capture Ctrl+F10, a capture's view back Ctrl+Shift+F10, the zoom C (fixed)");

                // The mods whose lighting rows RealLight's values are drawn over: say which are on, so
                // a log explains why their sliders seem to do nothing.
                // Assembly names as Render It!'s own compatibility test spells them (IL, 2026-10-01).
                Log.Msg("other lighting mods: Render It! " + Enabled("renderit") + ", Theme Mixer " + Enabled("thememixer") +
                        ", Relight " + Enabled("lightingrebalance") +
                        ", Daylight Classic " + Enabled("daylightclassic") + " (their ambient and sky rows are drawn over" +
                        " while RealLight's switches are on; Render It!'s light, shadows, fog, textures, anti-aliasing and effects are" +
                        " Light and Shade's own unless chosen on the Light tab; the camera stays theirs)" +
                        " | Volumetric Weather " + Enabled("volumetricclouds") + " (its cloud cover greys the light)" +
                        " | Lumina " + Enabled(Lighting.LuminaHold.Assembly) + " (every option of its written over while Light and Shade is on)");

                if (Patcher.IsPatched)
                    Patcher.LogSharedMethods();
                else
                    Log.Warn("harmony: the patch is NOT applied (is the Harmony mod enabled?); RealLight cannot write the light");

                if (Patcher.Failed.Length > 0)
                    Log.Warn("harmony: patch classes that failed: " + Patcher.Failed);
            }
            catch (Exception e)
            {
                Log.Warn("Could not write the system report: " + e.Message);
            }
        }

        /// <summary>Whether a mod with this assembly name (lower case) is installed and enabled -- Render It!'s own test.</summary>
        private static string Enabled(string assembly)
        {
            return OtherMods.State(assembly);
        }

        private static string Key(SavedInputKey key)
        {
            return key != null ? SettingsXmlFormat.FormatKey(key.value) : "?";
        }

        private static string On(BoolSetting setting, bool fallback)
        {
            return (setting != null ? setting.value : fallback) ? "on" : "off";
        }

        private static string Percent(FloatSetting setting, float fallback)
        {
            return ((setting != null ? setting.value : fallback) * 100f).ToString("F0") + "%";
        }

        private static string Number(FloatSetting setting, float fallback, string format)
        {
            return (setting != null ? setting.value : fallback).ToString(format);
        }
    }
}
