# Light and Shade

An all-in-one graphics overhaul for Cities: Skylines (the first game), made to bring realistic graphics
to the game without the need for several visual mods like Render It! and Lumina.

**[Subscribe on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3852056941)** ·
[Releases](https://github.com/atianthony12/LightAndShadeCS1/releases) · [Changelog](CHANGELOG.md)

![A city at night](Workshop/Screenshots/CityNight.jpg)

> **Alpha version, provided as-is.** The mod is in active development, so expect to find bugs.
> It saves nothing in your city, so you can unsubscribe at any time.

## What it does

**Light**

- **Realistic sun**: fades and warms toward sunrise and sunset like the real one, with clean shadows
  at a low sun.
- **Better light in the shade**: shaded streets get light from the sky, the sunlit ground and the walls
  across the street, with soft corners and bounced light.
- **Contact shadows** under props, cars and balconies.
- **Texture and color in full sun**: sunlit walls, paving and roads don't wash out to one pale tone.
- **Better materials**, with sun glints on roads and buildings.
- **Enhanced car headlights**, tail and brake lights, and better street lamps with their own shadows.
- **Small light halos** around lamps and vehicles' lights, the ones from Volumetric Weather, for players
  without that mod.

**Sky**

- **A physical sky**: real sunsets, twilight and a moon with its phases. Reflections and the
  distance haze come from the same sky, and the sea fades into it without a line.
- **Real stars and the Milky Way**: fewer stars under a bright moon or a polluted city sky, with a
  light pollution slider.

**Picture**

- **Two looks**: **Natural** (the default) and **Cinematic**, each with its own day, sunset and night. Both
  can be tuned and saved as your own profile.
- **Its own color, contrast, sharpening and soft glare**. No LUT needed.
- **SMAA + FSR 3.1** smooths edges at full resolution on Windows (DirectX 11), Mac (Metal) and
  Linux (OpenGL 4.3 or later). It uses about 600 MB more graphics memory at 4K; pick
  **SMAA + Temporal** on the Quick settings tab to save memory.
- **A realistic camera**, with a field of view close to Cities: Skylines II's, which you can turn off, and
  optional lens effects on the Camera tab.

**Performance**

- Props and trees are drawn with fewer calls.
- **Quality tier** (Low, Medium, High) sets the costly effects.
- **Full detail distance** (off by default) shows far roads and buildings in low detail sooner, for more
  FPS in big cities.

The panel is in English, Spanish, French and Chinese.

## How to use

1. Subscribe to [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2040656402) and
   [this mod](https://steamcommunity.com/sharedfiles/filedetails/?id=3852056941).
2. Load a city and press **F10** to open the panel. **Shift+F10** turns the mod's light off and on,
   to compare.
3. Frame rate too low? Set **Quality tier** to **Medium** or **Low** on the Quick settings tab. In a big city,
   also try **Full detail distance** on the Performance tab, starting with **Balanced**.
4. To make the picture your own, use the sliders on the Quick settings tab: sun intensity, brightness
   (gamma), contrast, color intensity and warmth. They are saved in your profile with
   the rest of your look. The anti-aliasing and sharpening beside them are your own settings: picking a look or a
   profile never changes them.

## With other mods
By default the mod overrides every setting from Render It!, Lumina, Theme Mixer, etc., but you can
unlock features from those mods on the panel's **Unlock** tab. For the intended result, disable the other
visual mods.

With [Volumetric Weather](https://steamcommunity.com/sharedfiles/filedetails/?id=3805863507) 1.7 or later, its
**(mod defaults)** are tuned for Light and Shade's sky while Light and Shade draws it: the clouds', rain's and fog's
brightness, opacity and tint and the lamps' halos, none of which costs frames. Your own profiles and unsaved
changes there stay as they are. A **Light and Shade** profile made there by an earlier version stays too; 0.1.5
changes it once, for Volumetric Weather 1.7.

With [Real Glass](https://steamcommunity.com/sharedfiles/filedetails/?id=3823419476), or a Volumetric Weather
older than 1.7, the first city you load picks a **Light and Shade** profile in it, once, made for Light and
Shade's light. Your look before is kept: if it
was not saved in a profile, or had unsaved changes, it is saved first as a profile named **Before Light and
Shade**; otherwise it stays in the profile you had picked. Pick it in that mod's panel to go back.

If you unsubscribe, your other visual mods will go back to working as usual (in Real Glass and Volumetric Weather, pick your own profile again).

### Dynamic Resolution and Lumina

[Dynamic Resolution](https://steamcommunity.com/sharedfiles/filedetails/?id=812713438) and
[Lumina](https://steamcommunity.com/sharedfiles/filedetails/?id=2983036781)'s upscaling and
supersampling work with Light and Shade, below and above 100%.

## Reporting a bug

Please open an issue with your log: `%LOCALAPPDATA%\Colossal Order\Cities_Skylines\LightAndShade.log`
(turn on *Detailed logging* in the game's Options -> Light and Shade first, then reproduce the problem).

## About this repository

This repository is the public copy of a private development repository. The private one cannot be
shared, because the legal status of sharing shaders based on the game's own is unknown. This copy
is published from it at each release and holds all the C# code, Light and Shade's own shaders and the
built shader bundles (the same bytes as in the Workshop release), so the mod builds from it as
released. The shaders that stand in for the game's own (its building, prop, vehicle, tree, lamp
and light halo shaders and its color LUT lookup) are here only inside those built bundles; three shaders that mix
Light and Shade's code with the game's (the lamps', the light halos', the sky LUT's) are left out whole for now.

## Building

See [BUILDING.md](BUILDING.md).

## Credits

The sea fade uses Koschmieder's visibility model. Anti-aliasing uses SMAA and AMD's FidelityFX
Super Resolution 3.1, adapted from [FSR3Unity](https://github.com/ndepoel/FSR3Unity).
The full list of sources, and everything the mod
uses from others, is in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## License

The source is under the [MIT License](LICENSE), copyright (c) 2026 ant8163.

Not under the MIT license and not Light and Shade's copyright: the shaders that stand in for the game's
own, in their built form in the shader bundles and in `LightAndShade.dll`, and
`RealLight/Lighting/GameLight.cs`, which follows the game's daylight computations. They follow the
work of **Colossal Order Ltd.**, who hold whatever rights attach to them; no rights in them are
granted here. Do not copy them into other projects. If the rights holders object, they will be
removed or replaced. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), "Shaders standing in for
the game's own".

Cities: Skylines is © Colossal Order Ltd. and published by Paradox Interactive AB. Light and Shade is
unofficial and fan-made, and is not affiliated with or endorsed by either.
