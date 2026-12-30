# Changelog

All notable changes to Light and Shade. The version is `Mod.Version` in `RealLight/Mod.cs`, shown after
the mod's name in the game.

## 0.1.8 (alpha) — 2026-12-30

### Whiter clouds by day with Volumetric Weather (seen in the game)

- By day, Volumetric Weather's clouds looked **gray next to the sky**, and turning their brightness up in that mod barely helped. The last step of this mod's picture
  darkened every bright tone, clouds included, so no setting could get them to white.
- The clouds now keep their **bright whites**. Their shaded sides, the city, the sky, sunset and night are the same as before.
- Best with Volumetric Weather 1.7.1, which also gives scattered clouds more sun.

### Trees follow Volumetric Weather's "Wind covers the whole map" (checked outside the game)

- With that setting on, trees drawn by this mod's faster tree drawing (Performance tab) stood still wherever the local wind was calm. They now **move across the whole map**, like the others.

## 0.1.7 (alpha) — 2026-12-29

### Street lamp shadows at night cost much less (seen in the game; the cost measured outside it)

- 0.1.6's new street lamp shadows could cost a lot of FPS at night, most of all in dense streets on 4K screens. The same shadows are now drawn with **much less work**:
  a lamp is skipped wherever its light doesn't reach, and so is a shadow too faint to see.
- In city views at 4K, street lamps with their shadows now take about as long as in 0.1.5 or less. Very close to a lamp in a dense street they still take about 12% longer.
- The lamps' light is also cheaper with their shadows off.

### A dark night horizon in Natural on every map (checked by calculation; not yet seen in the game)

- At night in Natural, many maps showed a wide **blue band** along the horizon and below the map's edge. It came from the map theme's own night colors, so the same
  look was almost black on one map and bright on another.
- Natural now keeps that glow **nearly black on every map**. A theme that is darker still keeps its own colors.
- Day, sunset, twilight and Cinematic are the same as before.

## 0.1.6 (alpha) — 2026-12-28

### Softer car headlights, and smooth tree shadows under street lamps (seen in the game)

- **Headlights** of cars, trucks and buses spread the same light over a wider area with much softer edges, so the two beams blend into one pool on the road
  instead of two clear shapes. Every other light keeps its shape, and halos stay as they were.
- The shadow of a **thick trunk close to a street lamp**, like a palm's, no longer has zigzag edges. Windows with Direct3D 11 only, like the rest of the new lamp shadows.

### Wet roads and grass no longer turn white in the rain (checked by calculation and outside the game; not yet seen in the game)

- With **Sky override** on, roads and grass could turn almost white in the rain. The game lets them mirror the sky only when they are wet, and it brightens
  that reflection by all the light that falls on the ground. Light and Shade allowed for the light on a wall, which gets much less.
- Wet ground now reflects the sky at its real brightness, so a soaked road under heavy cloud looks dark and wet by day. Dry ground is exactly as before.
- In the rain, props and vehicles that mirror the sky do so a little less too.
### Sunlit surfaces keep their texture and color, in Natural and Cinematic

- **Natural and Cinematic both have it.** If you have Natural selected you get it with the update, and any settings you changed yourself stay as they are.
- If you use a profile you saved earlier, or tuned Cinematic yourself, your daylight stays as it was: raise the row below to try it.
- To get the old Natural back, set **Sunlit surface detail** to 0%.
- In direct sun, plaster, stone, paving, brick, painted walls and asphalt used to wash out toward the same pale cream: the sun is several times
  brighter than the shade, and the picture had almost no room left up there. They now keep their own **texture, joints and color** in full sun.
- White walls and road paint stay as bright as before. Nothing is made gray and no contrast or saturation was added to the picture: it works
  only on what the sun itself hits, and more on the surfaces that lost the most.
- Joints, mortar, roof tiles and other bumps catch the sun more clearly, from the surface's own relief: a painted line stays flat. Rough walls keep
  the most texture, smooth paint gets fuller color instead, and leaves keep their light and dark as they were.
- **Shade, night, dawn and dusk are the same picture as before**, to the last bit in the editor. It fades in between a sun 8 and 20 degrees high, and
  out between 60% and 85% cloud cover. A cloud's shadow passing over takes it away smoothly.
- Fine joints in pale stone stay lighter. When the material is unknown, dark upright surfaces get less darkening to protect window reflections. This also affects dark paint. Identified glass and metal stay unchanged.
- New row on the Post-FX tab: **Sunlit surface detail**, 100% in both looks, 0% is the picture before. It needs **Shade by pixel**, so it does nothing on the Low quality tier.

### Cinematic has a day of its own (checked in the Unity editor; not yet seen in the game)

- Cinematic used to be hard to tell from Natural by day unless the horizon was in view. It now has its own daytime color: a trace of **lavender in
  the darker midtones**, like a shaded street, and **warm ivory in the sunlit ones**. It is drawn on the city only, never on the sky.
- Whites and blacks stay neutral, nothing gets lighter or darker, strong colors keep themselves, and blue paint or a window full of sky is not warmed.
- It fades in between a sun 8 and 20 degrees high, so its sunrise, sunset and night are the same as before. Under heavy cloud a quarter of it is left.
- New row on the Post-FX tab: **Day split-tone**, 100% in Cinematic and 0% in Natural. If you are on Cinematic unchanged, you get it with the update; if you tuned
  your own look or use a profile you saved earlier, it stays at 0% until you turn it up.

### Full detail distance: more FPS in big cities (checked outside the game and in the Unity editor; not yet seen in the game)

- New on the Performance tab, **off by default**: **Full detail distance**. In a big city the game spends much of each frame on roads and
  buildings that are far away. This switches them to the game's own low-detail models sooner than its usual 1 km. The bigger and denser the
  city, the more it helps; in a small city, or when your graphics card is the limit, you may see no difference.
- Three presets, and sliders to make your own (**Custom**). **Balanced** is the one to start with. **Game default** is off: the mod changes nothing here.

  | | Buildings | Roads | IMT markings | IMT fillers and light poles up to |
  | --- | --- | --- | --- | --- |
  | Near | 1000 m | 750 m | 300 m | 4000 m |
  | Balanced | 750 m | 500 m | 200 m | 4000 m |
  | Maximum speed | 400 m | 400 m | 150 m | 2500 m |

- What you may notice: distant roads and buildings look simpler and can change visibly as you zoom, and distant buildings lose Real Glass's
  reflections sooner. The game switches whole squares of the map (384 m), so full detail reaches somewhat past these numbers. Their shadows stay.
- **Intersection Marking Tool** (IMT): lines, crosswalks and small props end at the markings' distance. Fillers and street lights stay
  visible: **Far IMT fillers** (the old **IMT markings past 1 km**) keeps them, and turning it off gives the most FPS.
- With **Game default** the mod no longer draws IMT's markings past 1 km, as it did when IMT's Render Distance was set higher: in a big city with many
  markings that could cost most of the FPS.
- The tab now explains what each choice does, what happens to IMT markings and when it helps.
- With many IMT markings, the first moments after loading, or after switching this on, can be less smooth.
- If another mod or a game update stands in the way, the rows are gray or IMT's markings keep their own distance, and LightAndShade.log says why.

### Shadow cascades: 2 instead of 4 (tested outside the game; not yet seen in the game)

- New on the Performance tab, **Game default** at first: **Shadow cascades**. With **2 cascades** the sun's shadows are drawn in two distance ranges instead of
  four, which saves CPU time: 2 to 4 ms a frame in one dense city. Shadows up close get softer and blockier, and no longer sharpen as you zoom in.
- Unlike **Shadow caster culling**, which also does this, every prop and tree keeps its shadow.

### With Adaptive Roads: huge FPS drops at certain angles (seen fixed in the game)

- Fixed: with **Adaptive Roads**, looking at certain junctions could drop the game to 3 FPS or worse until the camera moved. A
  counter in Adaptive Roads' anti-flickering for junctions reads a wrong number and can then count to tens of millions, several times a frame.
  The new **Full detail distance** could set it off, even when switched off. Light and Shade now stops the counter at a junction's 8 roads,
  which gives the same result: nothing looks different.

### Small light halos, without Volumetric Weather too (checked in the Unity editor; not yet seen in the game)

- Fixed: the glow in the air around **vehicles' lights** was far too big, and shone all around the car instead of in front of it. Light and
  Shade draws a longer light range on the road, and the game used the same number for the glow: a headlight's was about 20 times as wide as the
  game's own, seen from 100 m. The same went for lamps placed with Intersection Marking Tool, almost twice as wide. The
  light on the road is unchanged.
- **Volumetric Weather's light halos** are now part of Light and Shade, for players who don't have that mod: a small, bright glow with fine rays
  around street lamps, building lights and vehicles' lights, in place of the game's wide haze. The Lighting tab's Night group has a
  switch for it, **Small light halos**, on by default. Off gives the game's own halos.
- With Volumetric Weather, its halos are drawn and set as before, and the switch here is gray. They look the same on lamps; on
  vehicles its glow also shows from behind the car, as before. If you turn its halos off, Light and
  Shade's take over.
- Drawing 3,000 street lamps at 4K took less time than with the game's halos in the Unity editor, because each covers fewer pixels.
- On Mac and Linux too.

### Street lamp shadows without the grain (checked in the Unity editor; not yet seen in the game)

- The shadows street lamps cast from **thin things** (a street light's own pole, sign posts, thin props) are whole and
  still. Before, the search for what stands in the light's way took a fixed number of steps and often stepped over a thin pole:
  its shadow was made of dots that came and went.
- They stay when you **zoom in** so near that the lamp itself is above the picture or behind the camera. Before, a pole's shadow
  faded away there.
- Things cast shadows closer to their true width, with a clean edge on both sides instead of a torn or speckled one.
- A **tree trunk's** shadow is one piece.
- **Leaves** cast a soft, even shade. Before, a street light standing inside a tree threw a shadow torn into black specks that
  changed every frame: each tiny leaf counted as a solid thing. A lamp's pole that disappears into the leaves ends in their shade.
- Nothing in them flickers or crawls from frame to frame any more: they no longer use random dots for their soft edges.
- What these shadows cost at 4K, measured in the Unity editor with 96 lamps over the whole picture: about a fifth less than in 0.1.5
  over open ground, a seventh less seen from low down, but nearly three times as much in a street packed with poles and props.
- Windows (Direct3D 11) only. On a Mac or Linux these shadows are as before, and so are the headlights' everywhere.
- Fixed: a lamp's light on some leaves was not a valid number in the graphics card's memory. No visible fault was traced to it.

### A lighter Medium quality tier (checked in the Unity editor; not yet seen in the game)

- **Medium** now traces half the rays of the shade by pixel (the soft shade and bounced light around buildings), by far its
  most expensive part. At 4K that part costs about half as much: 2 to 4 ms less a frame in the Unity editor. Deep shade comes
  out slightly darker, 1% on average. Everything else in Medium stays. High and Ultra draw exactly as before.
- The Lighting tab has a new row for it, **GTAO/GI slices** (2 or 4).

### A dark horizon on Natural's nights, with Volumetric Weather (checked in the Unity editor; not yet seen in the game)

- Since Volumetric Weather 1.7, a soft haze lies along the horizon as soon as there are a few clouds. At night in Natural it showed as a **gray band** over the
  near-black sky, from about 10% overcast.
- That haze now stays **dark up to 40% overcast**, and gets back to its usual look by 85%. Distant clouds still melt into the air, only into night air.
- Only on Natural's nights: day, sunset, twilight, Cinematic and heavily overcast nights are the same as before. Volumetric Weather's own settings are not touched, and without Light and Shade
  it looks the way it always did.

### No blue band on the night horizon (checked by calculation; not yet seen in the game)

- In every look but Cinematic, the game's own fog no longer paints a **blue band** over the lowest 8 degrees or so of the night sky. By day
  Light and Shade already kept it off the sky; at night it put it back, even while Volumetric Weather was taking it away.
- Cinematic's night horizon is as before.

### No line where the sea meets the sky (checked in the Unity editor; not yet seen in the game)

- With **Volumetric Weather 1.7 or later**, a line stayed on the horizon by day: its haze lay over the sky but not over the sea just
  under it. The sea now takes the same haze where it goes over into the sky, so the two meet in one color.
- **Horizon softness** now sets how wide the blend is. It never reaches further than 3 km in from the map's edge, whatever the
  setting. Before, it nearly vanished when you looked from high up, and higher settings washed out much of the map. The city, the mountains and the land keep their colors.
- It starts at 100%. Everyone's setting moves to that once, because the old numbers meant something else; if you had it at 0%, it stays off.

### No error from Skyve when the game starts (checked with both mods in the Unity editor; not yet seen in the game)

- With **Skyve** installed, the game could show an error at startup, "SkyveMod.Patches._LoadingWrapper.OnCreatedPatch failed",
  depending on which of the two mods started first. Light and Shade timed how long each mod takes to start, as Skyve does, and could
  take the place Skyve was looking for. That timing is gone from Light and Shade. Cities and saves were never affected.

### A shorter Performance tab (settings upgrade checked outside the game; not yet seen in the game)

- The tab has **5 switches instead of 12**. Props, trees and buildings have one switch each: **Prop batching + instancing**,
  **Tree instancing + culling** and **Building fast path + cache**. **IMT markings past 1 km** (now **Far IMT fillers**, above) and
  **Shadow caster culling** stay.
- Nothing changes in your game at the update. If you had only some of the old switches on, they stay that way until you use the new one.
- The three measuring tools (**Frame-time hitch probe**, **Hitch stack sampler**, **Allocation probe**) are no longer on the tab. The first two are
  gone from the mod; the allocation probe can still be switched on in the settings file. One left on is switched off.

### Old measuring code removed (checked outside the game; not yet seen in the game)

- The code that timed the game's frames, its loading and other mods' loading is gone, and so are its hooks into the game. Nothing you see changes.

## 0.1.5 (alpha) — 2026-12-22

### SMAA + AMD FSR 3.1 on Mac and Linux (checked in the Unity editor on OpenGL; not tried in the game on a Mac or a Linux PC)

- **SMAA + FSR 3.1**, the default anti-aliasing on Windows since 0.1.4, now also runs on a Mac (Metal) and on Linux (OpenGL 4.3 or
  later), with the same picture and the same three sliders. If it is your anti-aliasing in the Quick settings, as it is by default,
  it turns on by itself. It uses about 600 MB more graphics memory at 4K; **SMAA + Temporal** saves it.
- On those systems Light and Shade compares FSR's picture with the game's a few times after a city loads. If your graphics
  driver draws it wrong, SMAA + Temporal takes over by itself, and LightAndShade.log says so.
- Nothing changes on Windows.

### Clouds that keep their detail under this sky

- With **Volumetric Weather 1.7 or later**, the clouds under Light and Shade's own sky no longer wash out into flat white by
  day: their sunlit tops stay brighter than the sky and their shaded parts keep their depth.
- Light and Shade no longer makes a profile in Volumetric Weather 1.7 or later. Volumetric Weather's own **(mod defaults)**
  are tuned for this sky instead, while Light and Shade draws it: the lighter Classic clouds on its Low and Medium quality
  presets, the more detailed clouds on High. If you use your own profile there, or have unsaved changes, your look stays as
  it is; pick **(mod defaults)** for the tuned one.
- If you already have the "Light and Shade" profile, you keep it. It is changed once, so its clouds keep their detail too,
  and it gets Volumetric Weather 1.7's soft horizon, in place of clouds curving down to it under an overcast sky, and its
  distant clouds. This happens only while its cloud brightness is as Light and Shade made it. If that profile has
  unsaved changes, the update waits until you load a city with those changes saved or discarded.
  Its cloud style stays. The horizon and the distant clouds stay too if you changed any of those settings yourself. Your
  other Volumetric Weather profiles look as they did. With an older Volumetric Weather nothing changes until it is updated.

## 0.1.4 (alpha) — 2026-12-21

### Police, ambulance and fire engine lights

- The red half of a police car's and an ambulance's flashing lights was missing: Light and Shade took it for a tail light. Both
  colors flash again.
- Emergency lights are no longer too bright by day: in full daylight they have the game's own strength. At night they are as
  strong as before, with the headlights (**Headlight brightness**).

### The light at the mouse

- At night the game hangs a light at the mouse. It no longer throws long, strange shadows around it, and it reaches as far as
  it does in the game.

### The camera with Light and Shade switched off

- With Light and Shade switched off, its narrower field of view could come back, for example after ESC. The game's own now stays.

### Intersection Marking Tool: fillers no longer blink far away

- Flat fillers and crosswalks made with Intersection Marking Tool blinked when seen from far away,
  because of the small movement temporal anti-aliasing gives the picture. They now stay whole.

### Anti-aliasing: SMAA + AMD FSR 3.1, the new default (Windows, DirectX 11)

- The Quick settings' anti-aliasing has a new mode, **SMAA + FSR 3.1**, now the default: AMD's FSR 3.1 in place of the temporal
  step, at the game's full resolution. In our measurements edges and thin wires are smoother, still and while the camera
  moves. Still edges shimmer slightly more. Light and Shade gives FSR the motion of nearby vehicles
  to reduce trails behind them. It takes more of the graphics card's time
  and memory (about 600 MB at 4K): **SMAA + Temporal**, the default before, is one click away.
- The update switches everyone to it once, whatever look, profile or anti-aliasing you had. You can pick another one
  afterwards. On a Mac, on Linux and without DirectX 11, SMAA + Temporal is used in its place.
- The anti-aliasing, its sliders and the sharpening are now your own settings, like the Quality tier: picking a look or a profile no longer
  changes them, saving a profile no longer stores them, and changing them no longer turns the look into Custom.
- Three sliders appear under it. Each starts at AMD's own FSR:
  - **FSR strength**: higher is calmer, with less shimmer on fine lines and longer trails; lower is crisper, with shorter
    trails and more shimmer.
  - **FSR clarity in motion**: higher keeps edges sharper while the camera moves; lower is steadier and softer.
  - **FSR trail removal**: shortens any trails that are left; thin wires get fainter, and it can flicker. Off by default.

### A softer horizon

- The sea now fades into the sky toward the horizon by day, instead of ending in a sharp line. The city, the mountains and
  the rest of the land keep their colors. **Horizon softness** starts at 10% in both looks. Set it to 0% under
  "Below horizon" on the Atmosphere tab to restore the previous horizon.

### Cinematic: darker city nights, brighter stars

- The **Cinematic** look's glow over the city at night is down to a fifth (**Skyglow dome** on the Atmosphere tab) and rises over the
  densest blocks only, and its stars are brighter and twinkle more. An untouched Cinematic takes the new night once; a
  look you changed is kept.

### Mac: fewer stalls from the sky's reflections

- On a Mac, Light and Shade draws the two small pictures of the sky that surfaces and Real Glass's water reflect with a
  hidden camera, four times a second, and each time the game had to wait for the graphics card. They are now drawn again
  only when the sky has changed, and at least every 4 seconds. It helps most with the game paused or the sun standing
  still; around sunrise and sunset they are drawn as often as before. Found and first built by
  [thedevdavid](https://github.com/thedevdavid), who measured the game's day and night update at 2 ms instead of 33 on an
  M3 Max with that first version ([LightAndShadeCS1#3](https://github.com/atianthony12/LightAndShadeCS1/pull/3)), thank you.
  Windows and Linux are unchanged.

## 0.1.3 (alpha) — 2026-12-15

### Spanish, French and Chinese

- The mod now speaks Spanish, French and Simplified Chinese, as Real Glass and Volumetric Weather do: it follows the
  game's language, or the one picked under "Show this mod in" on its options page. Made with AI: corrections from native
  speakers are welcome. The in-game panel keeps its technical terms (TAA, SMAA, GTAO, PCSS...).

### Mac: no crash when loading a city

- Loading a city on a Mac crashed the game: the load's timing (the memory reading at its start) called a Windows-only
  function (macOS has another of the same name). That reading now runs on Windows only, as its once-a-second sampler already
  did; the Allocation probe row says it is Windows only too. Found and fixed by
  [thedevdavid](https://github.com/thedevdavid) ([LightAndShadeCS1#1](https://github.com/atianthony12/LightAndShadeCS1/pull/1)), thank you.

### Anti-aliasing: SMAA + Temporal, the new default

- **Anti-aliasing** (Quick settings) has a new mode, **SMAA + Temporal**, now the default: SMAA (Jimenez et al.'s
  subpixel morphological anti-aliasing) smooths each frame's edges before the temporal anti-aliasing averages them. It
  helps most where the temporal one cannot: moving cars, citizens and trains (about 13% less error on their edges in the
  test), what the camera has just uncovered, and fast turns; the fine dotted noise of soft shadows is calmer too. The
  still picture is a little softer than with **Temporal (sharper)** alone (its edges about 30% further from the true
  ones, still half as far as with no anti-aliasing), so Temporal stays in the list for anyone who prefers it.
- About 0.1 ms a frame at 1080p and 0.4 ms at 4K (measured on the author's graphics card). Light and Shade's own SMAA,
  not the game's: the game's is an older, smaller filter sized from the screen, wrong with Dynamic Resolution or Lumina.
- **Temporal** now reads its history more sharply (Catmull-Rom): moving edges about 4% sharper, the still picture
  exactly as before. A single broken pixel (not a number) from any shader can no longer stay in the history for good.
- A player on Natural or Cinematic who changed nothing gets SMAA + Temporal once at the update; anyone with their own
  settings or profile keeps theirs (pick the look again, or the mode, to get it).

### Cinematic: Natural's light with its own style

- **Cinematic** now starts from Natural's light: the same sun, shade, materials, shadows, tone, glare and sun shafts, so
  whatever Natural gets from now on, Cinematic gets too. What makes it Cinematic stays: the haze over the distance, the
  city as a silhouette at sunset, the violet blue hour and night light, its twilight sky with the purple light and the
  navy night, the city's glow dome, and its way with lights.
- Its day was high-key until now (a weaker sun and a much brighter, less blue shade): it now has Natural's contrast
  between sun and shade. Its sunset's light was re-sized for that shade, so the city at sunset stays as dark as before
  under a clear sky (a little brighter under cloud).
- A player on Cinematic who changed nothing gets the new one once at the update; anyone with their own settings or
  profile keeps theirs.

### Faster shade by pixel, the same picture

- **Shade by pixel** (the shade, bounce and city shadows worked out per pixel, on at Medium and above) does about
  half the graphics card work it did by day and a little less at night, for the same picture: on a 4K screen about 7 ms
  less a frame by day and about 1 ms less at night, measured in a city with the graphics card as the limit. Two
  pieces of work were done and then thrown away: the sun on the faces the screen cannot show, and the shade of samples
  too far away to hide anything. At most 0.07% of a pixel's brightness changes, on a few hundred pixels of a 4K screen.
- **At night**, the work that keeps clouds and smoke over the sky in step with the color LUT (four full-screen
  passes) now stops once Light and Shade's sky is no longer drawn: nothing uses it then. About 1 ms less a frame at night
  on a 4K screen, and the same picture.
- **The sky's two small cube pictures** (the one reflections read and the one that carries the sky's light) are now
  drawn straight into their textures on Windows and Linux, instead of by two hidden cameras. Each camera cost the
  processor 0.3 to 0.6 ms a frame at a light view and 1.0 to 1.3 ms over a city, because a camera looks through the
  whole city for things to draw even when it is told to draw none. The pictures are the same to within 1/1000
  (compared face by face in the Unity editor, on Direct3D 11 and OpenGL). On a Mac running Metal the cameras stay.

### Map edge and info views

- **Map edge fade distance** (Atmosphere tab) now goes down to 0 km, for cities built to the map's very edge: the map is then
  drawn right up to its edge and only what lies past it fades into the distance. The default stays 0.25 km.
- **Info views**: Light and Shade still hands the picture to the game in an info view; it now does it in one step each
  way (before, the light went first and the rest up to a quarter second later).

### Contact shadows of thin things

- **Screen-space contact shadows**: a thin thing such as a tram wire pole or a tree trunk casts much less of a second,
  thicker and blurrier shadow beside its own, from about 50 m away and further. The contact shadows took every surface to be 0.5% of its distance deep
  (1.5 m at 300 m, several times a pole), so a pole stood in for a wall reaching away from the camera, and that wall
  cast a shadow. Now at most 0.25 m deep, or two pixels' worth where a pixel is wider. Shadows falsely cast into the
  light are halved on the test scenes; the shadows the contact shadows give back next to things are unchanged.

- **With the game's anti-aliasing or none** (Quick settings), the grain along soft shadow edges, at the end of contact
  shadows, in the air's light shafts and in the lamps' spots now stays still instead of changing every frame: Light
  and Shade's own anti-aliasing is what smooths it, and without it the edges shimmered. With Light and Shade's
  anti-aliasing (the default) nothing changes.

### A cubemap sky, for skybox mods

- **Cubemap sky**, a new switch on the Atmosphere tab after Sky override: the sky is a cubemap mod's
  (Dynamic Cubemaps, Cubemap Replacer) instead of Light and Shade's. Its tooltip says what to know first: cubemaps make
  the visuals worse, and Volumetric Weather's distant clouds are the better way to get clouds in the distance.
  Light and Shade draws the cubemap on the sky itself, as the game's classic fog would, without that fog's gray over the
  city. Real Glass's water reflects the cubemap, so the sea matches the sky shown. Light and Shade's sun stays in the sky
  as a plain disc, behind the clouds, without its glow and rays (a cubemap may be cloudy). The light, the shade and the
  haze stay Light and Shade's, worked out from its own sky, so they may not match the cubemap's, and a cubemap with a
  sun painted in it shows two. No look or profile changes it. Off by default.

### Sun shafts

- New row on the Atmosphere tab, **Sun shafts (radial blur)**, after Lens ghosts: the sun's light streaming through what
  hides it (trees, the edges of buildings, gaps in the clouds), drawn round the sun while it is in the picture. 50% by
  default (Natural and Cinematic); up to 200%. It needs **Sun glare** on. A player on Natural or Cinematic who changed
  nothing gets 50% once at the update; anyone with their own settings or profile keeps theirs.
- They no longer flicker with the temporal anti-aliasing (the reason they were held back): the sky seen round the sun
  is kept over the frames before, turned with the camera.
- They now come through the gaps of a tree even with the sun's disc itself hidden behind a leaf or a trunk.

## 0.1.2 (alpha) — 2026-12-10

### Natural is the author's look, and a look sets every light setting

- **Natural** now has the author's own values in three rows (and four more rows on by default: "More on by default" below): sun glints on the ground 15% (was 100%), the ground's roughness
  50% (was 60%) and the stars' brightness 175% (was 100%). The back-scatter specular lobe stays off.
- A look (**Natural**, **Cinematic**) now sets every row of the Lighting, Atmosphere and Post-FX tabs, not only some of
  them: picking Natural after tuning rows by hand, or after picking one of your own profiles, gives every one of them back.
  The **Quality tier** (Low, Medium, High, Ultra (hidden): below) still sets its own costly rows (shade by pixel, contact, lamp and city shadows, city shafts,
  glare, materials); Natural with High is every default. The Camera, Performance and Unlock tabs belong to no preset.
- Cinematic no longer leaves the low sun's and the visibility's rows as you had them: it sets Natural's.
- If you were on Natural and had changed nothing, your settings move to the new Natural once, at the first start of
  0.1.2. If you had changed any row, they stay as they are: see the profiles below.

### Profiles, as in Volumetric Weather and Real Glass

- The Presets tab's (now **Quick settings**) **Look preset**, **User presets** and **Save preset as** rows are replaced by one **Profile** bar,
  which works like Volumetric Weather's and Real Glass's: a list, **Save**, **Revert**, **+** and **-**.
- **Natural** and **Cinematic** are the built-in profiles; your own presets (the files in "LightAndShade presets") are
  listed as profiles, untouched. Picking one puts its values in; the bar always shows which one is picked.
- After you change a row, the bar says **Unsaved changes**: **Save** keeps them in the picked profile (on Natural or
  Cinematic, or on "(unsaved profile)", it asks for a new profile's name), **Revert** puts the picked profile back, and
  picking another profile asks first, so nothing is thrown away by accident. **+** saves the settings as a new
  profile; **-** deletes the picked profile's file (the settings stay as they are). To go back to stock, pick **Natural**.
- A row's reset icon now puts back the picked profile's value.
- A profile holds the Lighting, Atmosphere and Post-FX rows; the **Quality tier** stays its own row. A profile saved by
  0.1.1 leaves the rows it lacks as they are, and the quality tier's nine rows it holds (shade by pixel, contact, lamp
  and city shadows, city shafts, glare, materials) are no longer put in when you pick it; saving over it leaves them out.
- Upgrading keeps your settings exactly as they are: the look you were on becomes the picked profile (with **Unsaved
  changes** if you had tuned rows on it: **Save** them as a profile of your own, or **Revert** to take 0.1.2's values),
  and settings that matched no look show as "(unsaved profile)".

### Steady shadows

- **Every shadow flickered with the game paused and the camera still**: the anti-aliasing's camera jitter moved the
  sun's shadow cascades by a shadow texel in two of its eight steps. The jitter now comes after the shadows are fitted,
  so a still picture stays still (shadows still move a little while the camera moves, as the shadow map follows it).
- **The shadows behind street lamps no longer bubble at night**: their soft edge's noise now changes pixel by pixel
  every frame, which the anti-aliasing smooths into a finer, steadier edge (before, it changed in blobs the
  anti-aliasing let through).

### Sharper sun shadows by default

- **Shadow caster culling** (Performance tab) is now off by default: with it on, the sun's shadows are drawn in two
  cascades instead of four, which makes the shadows near the camera blurrier and blockier, the trees' dappled shade most of all.
  It is turned off once for everyone upgrading from 0.1.0 or 0.1.1 too (those versions could not tell its default from
  a choice); tick it again if you want the frames back.

### More on by default

- **Screen-space reflections** (Lighting tab, Specular BRDF) is now 100% by default (was off): glass, metal and other smooth
  surfaces reflect the city on screen, not only the sky. It acts only where the materials by pixel are on (the High and
  Ultra (hidden) quality tiers).
- **Headlight SS shadows** (Lighting tab, Night) is now 100% by default (was off): at night a car's headlights cast a
  shadow of what stands in their beam. It acts only with Spot screen-space shadows on (High and Ultra (hidden)).
- **Cascade transition** (Lighting tab, Shadows) is now on by default: the sun's shadows no longer turn softer in one
  step about 100 m and 400 m from the camera, the change is blended over a band. It acts only with Light and Shade's
  anti-aliasing (every quality tier).
- **The shade by pixel's faster gather** (Lighting tab, Ambient, "GTAO depth pyramid") is now on by default: its far
  steps read a smaller copy of the depth. It acts only with the shade by pixel on (Medium, High and Ultra (hidden)).
- If you were on Natural and had changed nothing, these four turn on with the move to the new Natural; otherwise your
  rows stay as they were (the profile bar shows the difference: Revert gives 0.1.2's values).
- **Far building fast path** and **Building prop list cache** (Performance tab) are now on by default for new players.
  Players upgrading keep the value they had.

### The sky is Light and Shade's within seconds of a load

- After a city loaded, the sky's full model (its scattering tables) was built a fixed amount per frame: about 380
  frames, so a minute or more in a dense city at a low frame rate, with the game's own sky at dusk and night meanwhile.
  The first build now goes by time instead (about 6 seconds by design; a slow frame counts for at most a quarter of a
  second): measured 13 seconds right after a dense city's load, where frames took about a third of a second each.

### Volumetric Weather's profile: the author's own, still the lighter one (NOT YET RUN IN GAME)

- The **Light and Shade** profile Light and Shade makes in Volumetric Weather is now the author's own "Light and Shade"
  profile, setting for setting. It is still built on 0.1.1's lighter one (Volumetric Weather's "(new defaults)": no
  volumetric fog, no dynamic distant clouds, the defaults' cloud amount and density); on top of 0.1.1's cloud, rain
  curtain and fog brightness it now sets how far the clouds hide the sky behind them, the even brightness of soft clouds
  and heaps, the shadows' fullness under thin cloud, the rain curtains' density and their light at night, the rain
  streaks' and the lightning's brightness, the fog's tint and the size of the lamps' halos. None of them costs frames.
- Every player's **Light and Shade** profile in Volumetric Weather is made again once with this update, whatever it
  held (0.1.0's whole profile, 0.1.1's lighter one, or changes saved into it), so everyone gets these colors. It is
  never heavier than Volumetric Weather's own defaults. If you had unsaved changes on it, they are kept first as
  **Before Light and Shade**; if another profile was picked, it stays picked.

### Sun glints under Volumetric Weather's clouds (NOT YET RUN IN GAME)

- The sun's glints on real materials (glass, metal, the materials by pixel) and on roads and bare ground now dim under
  Volumetric Weather's clouds as the sunlight itself does. They are added after the game's lighting pass, which is the
  only place the clouds' shadows were applied, so they shone on through cloud shadows. They now read the same cloud
  shadow map. Without Volumetric Weather (or with its cloud shadows off) nothing changes.

### Procedural Objects: converted buildings no longer vanish

- A building converted into a procedural object (Procedural Objects) disappeared with Light and Shade on: the mod copies
  the building's material, which Light and Shade had moved onto its own copy of the game's building shader, and that copy
  lacked the game's default **Building State** (and had other defaults off), so the building was squashed flat. The three
  ported building shaders now declare the game's properties with the game's own defaults. Objects converted before the
  fix come back at the next load.

### Quick settings (the picture sliders also checked in the Unity 5.6 editor on Direct3D 11 and OpenGL Core)

- The first tab is now **Quick settings**: the profile and the quality tier as before, then, in plain
  words: **Sun intensity**, **Brightness (gamma)**, **Contrast**, **Color intensity** (saturation), **Warmth** (cold to
  warm), **Anti-aliasing**, **Clearer in motion**, **Sharpen the picture** and **Sharpness**. No more digging
  through the other tabs for them.
- **Sun intensity** (25% to 200%) scales the sun's light on top of every other sun setting, by day and under any sky. The
  light in the shade, the sun's disc and its glare keep their own settings, so it also sets how strong the sun is
  against the shade.
- The four picture sliders are a grade drawn last on the finished picture (after the game's color correction, the tone and
  the definition), the whole picture, sky included. At their defaults nothing is drawn. They are part of
  the profile, like every Lighting, Atmosphere and Post-FX row: **Save** keeps them in it, changing one shows **Unsaved
  changes**, and **Natural** and **Cinematic** put them back to their defaults. A profile saved before this version has
  none of them, so picking it leaves them as they are.
- **Anti-aliasing** picks the kind: **Temporal (best)**, Light and Shade's, as before; **Game's own**, the game's
  SMAA as its options set it; or **Off**, none at all. The lamp shadows' grain, the shadows' cascade blend and the
  screen-space reflections rely on Light and Shade's anti-aliasing: with the other two they look grainier.
- **Clearer in motion** (0% by default, as before) makes the temporal anti-aliasing keep less of its past frames while the
  camera moves: less smearing and ghosting when you pan, at the cost of some of that grain coming back while moving. A
  still picture is unchanged.
- **Sharpen the picture** and **Sharpness** (AMD's contrast adaptive sharpening of the anti-aliased picture) moved here
  from the Post-FX tab, under plain names; your values are kept. The Post-FX tab's **Texture sharpness** heading now holds the
  texture filtering rows.

### Quality tiers: Low, Medium (new), High and Ultra (hidden)

- **Medium** (new) sits between Low and High: the shade by pixel (half size), contact shadows, the city's shadows, the
  glare and the real materials, without every lamp's shadow, the city's light shafts and the materials by pixel.
- **Ultra** (hidden) is High with the shade by pixel at full size (about four times its cost). It is not in the panel:
  too heavy on performance without noticeable improvements. A settings file can still hold it (Performance 5).
- **High** is unchanged and is still every default. **Low** is as before, plus 4x texture filtering (below).
- The tiers' costs are not measured yet: the split follows the order of the features' costs measured in October.

### Texture filtering settings (a settings file on Low read at the first start: NOT YET RUN IN GAME)

- Two new rows on the Post-FX tab's **Texture sharpness** group (renamed from "Sharpening"): **Anisotropic filtering** (Off, 2x,
  4x, 8x, 16x) and **Mip bias** (-1.5 to +0.5; below 0 is sharper, and may shimmer on fine patterns). At their defaults
  (16x, -0.5) the textures are exactly as before. The bias is the buildings', networks', props' and trees'; citizens and
  vehicles stay 0.5 above it. They apply live while Light and Shade sets the textures (not while "Unlock: aniso + mip bias"
  hands them to Render It!), and the anisotropic levels need the game's own anisotropic filtering option on.
- The quality tier sets the anisotropic filtering: Low 4x, Medium 8x, High and Ultra (hidden) 16x. The mip bias belongs to the profile.
  A settings file from before this keeps its tier: a player on Low gets Low's 4x at the first start, not "Custom".

### Derivative bump mapping backs off where it guessed wrong (checked in game, and in the Unity 5.6 editor on Direct3D 11 and OpenGL Core)

- The relief is guessed from each building's own colors, so it went wrong on some assets. It now fades out on surfaces
  whose own normal map already shapes them (they were bumped twice) and on lit areas such as signs, lettering and the
  windows that light up at night. Buildings with flat normal maps and no lit paint keep it exactly as before (checked bit
  for bit). Far buildings follow the same rule, so nothing changes at the switch to their far model.

### Resized decals no longer vanish with prop batching on (NOT YET RUN IN GAME)

- With **Prop batching** on (Performance tab), decals resized with Prop Control were drawn at their original size, or only their middle
  showed (often nothing), whenever two of a kind were near each other: the game's batched decal shader never sees a
  copy's size. A decal at any size other than its own is now drawn one by one, as the game draws it. Decals at their own
  size still batch.

## 0.1.1 (alpha) — 2026-12-07

### A lighter Volumetric Weather profile

- The **Light and Shade** profile Light and Shade makes in Volumetric Weather is now that mod's own **(new defaults)** with
  only the brightness changed: the clouds' brightness, the light inside them, the sunset light, the glow under them at
  night, the rain curtains' and the fog's brightness. 0.1.0's was the author's whole profile, which also turned on the
  volumetric fog, dynamic fog and dynamic distant clouds and made the clouds fuller and denser: it cost a lot of frames.
- If 0.1.0 made its profile on your computer and you have not saved over it, the next city you load replaces it once:
  the old one is kept as **Light and Shade 0.1.0** (pick it to have it back), and the new **Light and Shade** takes its
  place. If it was your pick, the new one becomes your pick (unsaved changes are kept first as "Before Light and
  Shade"); if you had picked another profile, you stay on it. If you had saved over it, it is left as it is.

### Realistic camera off gives the game's field of view back

- With ACME, switching **Realistic camera** off could change nothing. ACME saves the camera's field of view in the city
  (Light and Shade's 30°, while Realistic camera is on) and puts it back at the next load, and Light and Shade took that
  for the game's own. A field of view at load that is Light and Shade's own is now ignored: the game's 45° comes back.

## 0.1.0 (alpha) — 2026-12-06

The first version on the Workshop ([item 3852056941](https://steamcommunity.com/sharedfiles/filedetails/?id=3852056941)), an alpha: a work in progress.

### No button for now

- **F10** is the only way to open the panel: the mod shows no button on the screen and none in Unified UI.
  The options page loses "Show button in Unified UI" and "Measure each feature's cost" (the benchmark
  below is no longer started from anywhere).

### Fewer stutters from garbage collection

- The GPU trees' table, rebuilt every second, now reuses its memory instead of making ~23 MB of new arrays each time:
  about half of all the garbage the game made in a city. Each garbage collection freezes the game, and its music, for
  about half a second, so they now come much less often.
- The height maps' half-float conversion no longer makes a small array for every value (bursts of ~100 MB).
- New row **Allocation probe** (Performance tab, OFF by default): "alloc" lines in LightAndShade.log every 10 seconds,
  naming which types, code and threads allocate memory, from Mono's own allocation hook. It found both of the above.
### Lamp shadows and tree edges (checked in the Unity 5.6 editor on Direct3D 11 and OpenGL Core)

- Street lamp shadows at night no longer crawl or break up: the lamp's own fixture and pole fade out over the last meter
  of the shadow ray (they cut a dark line into the ground behind the lamp), a tree trunk casts as a solid instead of as
  leaves, and the ray's start and soft disc move on by golden-ratio sequences that the anti-aliasing averages evenly.
  Measured on the lamp bench: the false shadow beside a trunk 6.2% -> 3.1%, the dark line behind the lamp 0.44 -> 0.12;
  the shadows cost 96-97% of what they did.
- Definition no longer draws a dark border round a backlit tree (a palm before a sunset sea): its local contrast now
  compares a pixel only with what stands at its own depth.

### Every option for everyone

- One panel for every player: the Workshop build no longer hides tabs, user presets or rows.
- **Camera tab, View**: **Realistic camera** (on by default; 30 degrees, or the field of view set in the popup; off = the
  game's own) and **Zoom/FOV popup (C key)** (OFF by default; on, C opens the zoom and field-of-view popup, and the camera
  passes through buildings, roads, props and trees while it is on). Moving the popup's field of view turns Realistic
  camera on. Both follow the master switch.
- The look and the quality tier show **Custom** again once a row is tuned by hand (the Workshop build hid it; with every
  row in reach, Custom says the look was changed, and clicking Natural or Cinematic puts one back).

### OpenGL (Linux) fixes (checked in the Unity 5.6 editor on OpenGL Core and Direct3D 11)

- GPU trees stand down on OpenGL: their culling crashed the Unity editor there (in its OpenGL buffer code). Trees are drawn the
  other way instead.
- Anti-aliasing: the camera's depth is put back from a copy on OpenGL, where the old way left it jittered.
- Lamp and headlight screen-space shadows and screen-space reflections now run on OpenGL: their loops never started there.
  The surface detail's edge test is written the same safe way (it passed on OpenGL before; a precaution).
- Shaders no longer let an invalid value (NaN) from a division leak through a choice between two values, which OpenGL
  keeps even on the side not taken: reflections, indirect light, glare, lens, sun glare, sky, shadows, anti-aliasing.
- Shaders changed on the Windows bundle only; the Mac and Linux bundles get them with the release.

### Stutter probe

- New row **Frame-time hitch probe** (Performance tab, OFF by default): "stutter:" lines in LightAndShade.log, written from
  a background thread, never to the game's own log. A hitch is a frame at least 1.5 times the median of the last 61 and
  20 ms over it. Each hitch is logged with:
  - the frame's parts and the render-code systems furthest above their mean;
  - the main thread's CPU share of the frame (low means it was blocked or waiting for a core);
  - the cores the main and simulation threads ran on (P or E) and the simulation's steps in that frame;
  - garbage collections, page faults, and the audio mixer's clock against the wall;
  - the game's audio code on the main thread;
  - Light and Shade's own occasional work (prop and tree compares, prop lists, resizes, log lines);
  - camera movement.
- Every 10 s a summary (percentiles, P-core share, audio, GC) and a machine line: each core's load and parking by class,
  the game's and the other processes' CPU, the busiest other processes, the window's focus. Every 30 s the game's busiest
  threads with priority, ideal core, CPU sets and start module. At the start: what Windows gives the process (affinity,
  CPU sets, priority, EcoQoS), the power plan and mode, Game Mode, hardware GPU scheduling, the audio configuration.
- New row **Hitch stack sampler** (OFF by default, only with the probe): samples where the main and simulation threads
  are every 4 ms, without ever pausing them, and names them for each hitch (system calls by name, managed code by
  method, the game's engine by offset) plus a baseline every 10 s. Soaked in the Unity 5.6 editor under heavy garbage
  collection and JIT, and against back-to-back collections for two minutes: no hang, ~12-23 µs a sample, ~1% of the
  main thread. Windows only, both rows.
- The audio summary also follows the upper envelope of the mixer clock against the wall clock. The mixer clock moves in
  whole buffers, so a lost buffer (a dropout) does not show in a plain difference; it shows as a step in the envelope.

### Back-scatter on the sun's glints

- New row **Back-scatter specular lobe** (Lighting tab, after the glints' GTR tail share; OFF by default, 0..400%, 100%
  = a dielectric's 4%): the sun's glints used to show only where a surface lay between the camera and the sun. With the
  row on, a second lobe shines with the sun behind the camera: the same microfacet form with the half vector replaced by
  a back vector made from the sun mirrored about the surface (Belcour et al. 2014), at a fixed roughness of 50% and with
  no Fresnel rise, so it stays bounded at grazing angles and on metal.
- It is added to every sun glint Light and Shade draws: the glints by material in the lighting pass, the layer's sun
  highlight (one material and the materials by pixel; on metal at the same 4%, not scaled up to metal's full reflectance), and the glint on roads
  and bare ground. Each keeps its own strength row, shadow and the trees' 10%.
- Across the view's direction it is brightest with the camera looking along the sun's own direction; toward a grazing
  view it keeps rising a little, so ground seen low down-sun brightens toward the horizon rather than in one spot.
- At 0 the picture is exactly as before.

### Screen-space reflections

- New row **Screen-space reflections** (Lighting tab, Materials; OFF by default, 0..100%): a smooth surface of the
  materials by pixel (dielectric, metal or lacquer) reflects the city that is on screen in place
  of the sky's reflection where its mirror ray meets something. Whole under 30% roughness, fading to none at 45%. A rough
  surface's reflection is blurred over its lobe's footprint.
- The reflected picture is the last frame's, the one the shade by pixel already keeps for its bounce: the row needs the
  shade by pixel with the bounce's real color (the log says so when it is missing). No new render target.
- Rays that leave the screen, point back toward the camera or meet nothing fade to the sky's reflection as before; metal
  and lacquer keep their own maths.
- At 0 the picture is exactly as before.

### Headlight shadows

- New row **Headlight SS shadows** (Lighting tab, beside the street lamps' shadow row; OFF by default, 0..100%): a
  vehicle's headlight casts a screen-space shadow of what stands in its beam (the car ahead, a pole), the street lamps'
  walk with its fade by distance and its cull. Only with Spot screen-space shadows on.
- The car's own body never shades its own beam, from any view: the walk stops 1.5 m short of the lamp (the game puts a
  headlight half a meter inside its car's front) and counts no caster less than 1 m ahead of the lamp. Tail lights,
  sirens and beacons cast none.
- At 0 the picture is exactly as before.

### Shadow cascade transition, sun glints on every tree

- New row **Cascade transition** (Lighting tab, Shadows; OFF by default): the sun's shadow map is four cascades, and
  each one's texels are 2-3 times the size of the one before, so at each split the sharpest shadow edges turned about 3x
  wider at once (0.14 m to 0.43 m at the first split in a test at a 100 m zoom, 0.43 m to 0.92 m at the second): a line
  across the ground. With the row on, in the outer 10% of each cascade a pixel takes the next cascade with a chance
  rising across that band, which Light and Shade's anti-aliasing averages into a gradual change. No extra shadow-map reads.
  Only with Light and Shade's anti-aliasing on: without it the hard split stays. Off, the shadows are exactly as before.
- The sun's glints on trees kept to 10% (since 2026-12-01) now apply to every tree, the game's and Volumetric
  Weather's too, not only the trees Light and Shade draws itself.

### Real Glass and Volumetric Weather profiles picked once

- With Real Glass or Volumetric Weather enabled, the first city loaded picks a **Light and Shade** profile in each, once (a
  few frames after the load, through each mod's own profile functions). Real Glass's is the author's own look.
  Volumetric Weather's is the author's own profile too, whole (its volumetric fog on).
- The look before is kept first as a profile named "Before Light and Shade" (when it was not in a profile already, or had
  unsaved changes). A Light and Shade profile already in the folder is kept as "Light and Shade old". A switch that fails is tried
  again at the next load; one that worked is never made again, "Reset all" included.

### The reset icons are back

- Each row's reset icon puts the value back to the **look picked on the Presets tab** (Natural by default, or
  Cinematic); quality rows go back to the picked quality tier. The panel remembers the last look and tier picked
  (LightAndShade.xml: LookBase, PerformanceBase), so a row reset still knows them once the panel shows "Custom". A settings
  file from before takes the look and tier its rows are closest to.

### The alpha's panel

- **Marked as an alpha** everywhere a player looks: "[ALPHA]" after the name in the mods list, "ALPHA" in the panel's
  title with an amber warning icon (Lucide's triangle-alert) beside it, an amber notice as the Presets tab's first line
  and as the options page's first heading.
- **Technical terms only**, on purpose: every tab, heading, row, choice, status line, dialog and the settings file's
  comments now name the technique (GTAO, SH ambient probe, PCSS, Bruneton precomputed sky, PSF bloom, AMD CAS...).
  The Light, Sky and Picture tabs are now Lighting, Atmosphere and Post-FX; Presets, Camera, Performance and Unlock keep
  their names. The settings' names in LightAndShade.xml are unchanged.
- **No tooltips**, anywhere: rows, the reset icons, the tab icons, the mod's button and its Unified UI button.
- **The Frosted glass look only** (its headings fold): the panel-look row is gone from the options page. The setting
  stays in LightAndShade.xml, kept but unused.

### Works with Dynamic Resolution and Lumina's upscaling

- Those mods turn the game's camera off and draw it themselves into a picture of another size, through an empty
  camera of their own. Light and Shade put everything on that empty camera, so with them on it drew nothing. It now follows
  the game's own camera, whichever mod draws it.
- The glare, the camera passes (exposure, depth of field, motion blur), the sky's cloud coverage and the definition's
  tree mask now take their size from each render, not from the screen. The bounce light's history follows a size change
  too (and a resized window). With both mods on at once the camera is drawn twice a frame: at one size the bounce light
  keeps its history; at two sizes everything is resized every render (correct, but slower, and the bounce light and
  the anti-aliasing start afresh each time).
- The Mac and Linux shader bundles are rebuilt from the current shaders (they were a month old).

### Performance: props on the graphics card, one shadow pass at dusk

- **Props on the graphics card** (Performance tab, on by default): every nearby prop of a kind is drawn in one call,
  with its own mesh. Props the batches could not take before (meshes the game keeps no copy of, very detailed ones)
  are taken too, and no batch meshes are held in memory. Decals stay in their batches. Info views and snow maps keep the
  game's own drawing. Each kind is checked against the game's drawing by itself once a city has drawn a while
  ("props compare" in the log).
- **Props go on the graphics card only after passing the look check**: until a kind has been compared with the game's
  drawing, and for good if it fails, its props stay in the batches. The check now uses a perspective camera: the
  orthographic one fell back to forward rendering in Unity 5.6, where these shaders draw nothing, so every kind failed.
  Kinds the game itself draws nothing for in that check (flat planes, decals, signs) are left to the batches.
- **"Faster far buildings"** (Performance tab, off by default): buildings past the game's detail distance go straight
  into the game's low-detail batches without the full per-building walk. The first 300 are drawn the game's way and
  compared; any difference turns it off. Stands down in info views and when another mod patches the methods it skips.
  In the author's city it saved about 1-2 ms a frame.
- **"Faster building props"** (Performance tab, off by default): each building's props and trees are worked out once
  (which variant, color, size, place) and redrawn from that list, instead of the game working them out again every
  frame. The game's own draw calls still make the picture. A list is dropped when the game refreshes the building, and
  one building a frame is worked out again and compared. The first 300 lists are compared call by call with the
  game's own; any difference turns it off for the city. Buildings whose props change with policies, water or events
  keep the game's way. Seen in the author's city: 300 buildings, 1 864 calls, 0 differences; its frame time not yet
  measured.
- **A count of the city's props in the log** ("props census", once, 40 s after a city opens): free props, buildings'
  props and lanes' props by what drawing them on the graphics card would take.
- **The simulation's cost in the log**: each pause or speed change logs the frame at the speed just left, for the
  same camera view only and leaving out moving or measuring windows ("sim speed" lines).
- **One shadow pass at dawn and dusk**: the game keeps the sun and the moon lit together for a few game minutes at
  each end of the day, and each drew the whole city again for its shadows. The moon now casts none while the sun is on;
  its shadow could not be seen against the twilight.
- **Fixed: the reflections and highlights of props and vehicles** with Light and Shade's materials took their view
  direction from the object's position without its place in the world. They now match the game's own shaders. Checked
  in the Unity 5.6 editor: a prop or vehicle moved together with the camera now gives the same picture (it did not).
- **Fixed: batched props in info views and on snow maps** kept Light and Shade's material shader after the game's own was
  given back (no info-view colors, no snow on them).
- Checked in numbers in the Unity 5.6 editor (`tools\test-prop-instance-shader.ps1`): props on the graphics card match
  the game's way pixel for pixel (0-1 pixel in 64 000-144 000), with shadows, at render sizes smaller and larger than
  the screen as Dynamic Resolution draws them, rendered twice a frame and after a size change.

### Trees keep their green under the sun's glints

- **The sun's glints no longer wash out the trees**: leaves now keep only 10% of the sun's glint, where roads,
  ground, walls and windows keep all of it. Two glints reached trees: "Sun glints" (the real materials' highlight on
  every surface) and "Sun glints on roads and ground", which can also land on trees standing on the terrain (the
  game's trees leave the ground's mark under them as it was). Looking toward a 20-degree sun, an upward leaf took up to
  +140% over its own light from the two together; now about +14%.
- **How trees are told apart**: the game's trees write the same mark as its terrain and roads, so Light and Shade's own tree
  drawing (the Performance tab's instanced and billboard trees, on by default) now marks leaves for the light. With
  those turned off, or for trees the game still draws itself, the glint on trees is as before.
- Checked in numbers in the Unity 5.6 editor (`tools\test-ground-glint.ps1`): a tree keeps 10.0% of both glints, while
  the ground and walls beside it keep exactly what they had (within 0.8% of the model), at other render sizes too.

### Real stars and the Milky Way, with light pollution

- **Light and Shade draws its own night sky's stars** (Sky tab, "Stars", on by default): the 9 096 real stars of the game's
  own copy of the Yale Bright Star Catalogue, where they really stand -- Orion, the Big Dipper, Polaris over the pole at the
  map's latitude -- turning with the game's sun and rising four minutes earlier every night, plus 26 677 fainter stars
  for a dark sky, thicker along the Milky Way. The game drew only some 1 600 of them and left out the brightest four
  (Sirius, Canopus, Arcturus, Alpha Centauri); its stars are now hidden while Light and Shade's are on.
- **Which stars show is the sky's own brightness**: the twilight (from Light and Shade's sky), the moon (a full moon washes
  out all but the brighter stars, more near it) and the city's light. Each star shows when it is brighter than the
  naked eye's limit under that sky, so stars come out one by one at dusk, the faint ones go first toward the horizon
  and under a polluted sky, and the Milky Way shows only when the sky is dark enough. Each star has its real color
  from its temperature (Betelgeuse orange, Rigel blue-white).
- **Rows**: Star brightness, Light pollution (0% a dark site, 100% a city center; the default 40% is a suburb, and the
  more built up the land round the camera, the brighter the sky), Twinkle (more toward the horizon) and Milky Way.
- Checked in numbers: the law offline (`tools\test-stars.ps1`) and the shader against it in the Unity 5.6 editor
  (`tools\test-stars-shader.ps1`: the same peak per star within 0.01%, the same stars with the picture drawn smaller and
  larger than the screen as Dynamic Resolution does, twice a frame and after a size change, and under the anti-aliasing's
  half-pixel jitter).

### No more "Dimensions of color surface does not match dimensions of depth surface" in the game's log

- **The game's log no longer fills with this Unity warning** (about once a frame from a city's load: 49 449 times in
  one session, a 16 MB log). It came from Corner shade (the shade by pixel): its passes bound their own targets with
  "no depth", which Unity 5.6 reports on every bind. They now bind each target's own (empty) depth: the same pixels,
  checked in the Unity 5.6 editor (`tools\test-depth-binds.ps1`, also with the picture drawn smaller and larger than
  the screen as Dynamic Resolution does, twice a frame and after a size change). Nothing changes in the picture.

### Cinematic: the horizon toward the sunset is orange, red only at the line

- **Looking into the sunset with the Cinematic look**, the glow over the horizon is now orange, turning red only in
  its last degree, as in the reference pictures. Before, from the sun's setting to about 2 degrees under, the band's
  red was pushed to 1.2 to 1.8 times the screen's white and clipped: a flat red slab from 1 to 6 degrees up. The look
  no longer deepens the color where the sky is as bright as the band, and in the last 3 degrees over the horizon each
  direction keeps the sky's own fall toward the line (before, the line toward the sun was half a stop to a stop too
  dark). Far land toward the sunset fades into the sky as drawn just over the horizon. The upper sky, darker than the
  band, is exactly as before. Natural is unchanged.

### Every street lamp's shadow on by default, cheaper and softer; the second look is Cinematic

- **Shadows from every street lamp: 100% by default** (both looks), and much cheaper. A lamp's shadow is now walked
  only where a meter at the lamp is at least 1.5 px on the screen (full from 4 px: within ~450 m at the game's view)
  -- before, any lamp whose reach covered 64 px walked, which at Lamp reach 200% was every lamp within ~1.7 km, where a
  car's shadow is a pixel or two. It is skipped where the lamp adds under a tenth of the night's shade (its faint
  outer reach), its steps are counted on a 1080-line screen whatever the resolution (4K walks as 1080p), and each step
  does less work. On the lamp bench at 3840 x 2160, 32 overlapping lamps over a street: the shadows cost 27 ms a
  frame instead of 59 ms, before the distance fade, which takes most far lamps out of a zoomed-out view.
- **Softer street-lamp shadows, fewer false ones**: what stands in front of the ray by more than the plain thickness
  (0.5 m or 1% of the depth) now shades it less, to nothing at the edge -- the wrong-way wedges behind thin poles came
  from there; and with Light and Shade's anti-aliasing the shadow has a penumbra, as a lamp's head 0.3 m across gives
  (sharp at a caster's foot, soft farther out).
- **Natural is the author's settings of 2026-11-23**: also creases in sunlight 100%, light through leaves 300%, glints
  by material 70% at roughness 20%, sun rays 150%, the moon 100%, and the Camera tab's depth-of-field numbers (f/13.9,
  16.5 mm, blur x13, focus 1.6 s, 8 blades; depth of field itself still off).
- **The second look is called Cinematic.** A settings file holding it (number 8) keeps it. The look once called
  Cinematic (number 3, retired 2026-11-22) is not this one: a file holding it still reads as the look its rows match.

### Sun glints on roads, and glints that spread

- **Light tab, Surfaces: Sun glints on roads and ground** (100%) and **Road glint roughness** (60%). Roads,
  pavements and bare ground catch the sun as real asphalt does: a sheen looking toward the sun at any height (on
  flat 10% asphalt about 0.6 to 2 times its own brightness under a 50-degree sun), none looking away. It is apart
  from the sky's reflection (Real materials strength), so dark asphalt is not turned gray. It is drawn only where
  the game's own ground and road shaders mark the screen as ground, the same mark its decals draw on, so buildings,
  props, trees and vehicles get none and decals keep theirs. Green ground keeps a quarter. By day only, with Real
  materials on.
- **Light tab, Shadows: Glint spread** (50%), beside Glints by material. That share of each glint is a long tail, so
  windows and metal catch a high sun away from the mirror angle too, not only a low sun or moon: on a window under a
  50-degree sun about three times what it was. 0% is the glint as before.

### Cinematic's night retuned, two looks left

- **Presets tab, Look: Natural and Cinematic only.** Vivid, Soft, the old Cinematic (once Dramatic) and Real are gone; a settings file that still
  names one reads as the look its settings match, else Custom, with every setting kept as it was.
- **Cinematic's night sky darker overhead.** Measured on four more night reference pictures: near black overhead (0.0006 on
  screen), navy higher up (0.0018 at 30 degrees), and gray-blue just over the horizon (0.008, a little warmer than
  before). The old navy base was 0.0028 overhead, and together with the night air's veil the sky read a flat 0.0075
  to the top of the frame. Under Cinematic's sky the night air keeps a quarter of its veil over the sky and the distance.
  That thins the far city's night veil too. The lamps' halos are unchanged.
- **Cinematic's glow dome a little warmer**: the lamps it scatters are half way to a city of sodium and white lamps.
- **The lamps' haze follows the air.** At night the lamps' halos widen with the air's haze: the game's fog as before,
  now also a lower Visibility setting (30 km: x1.93 for x1.50 in the clearest air). In rain, in the thickest fog
  and in clear air they are as before.

### A Performance tab: the game drawn with fewer calls

- **Panel, Performance tab** (a new tab, after Camera), six switches, all on: **Props in batches** (nearby props
  drawn many at a time), **Trees in batches** (nearby trees drawn many at a time on the graphics card), **Trees on
  the graphics card** (the graphics card picks and draws the trees), **Trees on every core** (the trees' work spread
  over the processor's spare cores), **Shadow budget** (small or far props and far trees cast no shadow, and the sun
  draws its shadows in two cascades) and **Road markings far away** (Intersection Marking Tool's markings shown past
  the game's 1 km road distance, up to its own Render Distance).
- They run in a city only (not in the editors), whether Light and Shade's light is on or off, under their own Harmony ID.
  A switch whose hook could not be made is grayed out.

### Cinematic: no line at the horizon at dusk, the glow dome over downtown only, its own rows

- **No line at the horizon at dusk**: below eye level (past the map's edge) and in the haze over far land the Cinematic
  look's navy night sky and the city's glow were missing, so from a few minutes after sunset until night a hard line
  showed where the sky met the land. They now carry on below the horizon as above it. Far land toward the set sun no
  longer fades into a color brighter than the sky just above it.
- **The glow dome rises over downtown only**: a part of the city glows by how built up its neighborhood is against the
  city's densest part, so the dome stands over downtown and the outskirts and countryside stay dark; the city's light
  goes to it, so downtown's dome is a little brighter.
- **Sky tab, City glow dome**: Dome brightness (100% by default; 0% none) and Dome spread (50% by default; less keeps
  the glow over the densest blocks only, more lets more of the city glow). They act with the Cinematic look and are not
  part of it: changing them does not make the look Custom.

### Cinematic: a glow dome over the city at night

- The city's glow fades in over a second at the first night too (it came in at once).
- The sun's glare carries a wide, faint skirt for the Cinematic look (kept under the approved glow: hardly visible).
- **The city's glow** (the Cinematic look; no row): at night a blue glow rises over the lit city, brightest just over
  the skyline and spreading as wide as the lit land does -- a big, built-up city glows more and wider than a small
  town, and from inside a city the sky overhead is lit too. It follows the buildings as they are built and the
  camera as it moves (the change fades in over a second). The stars, the moon and the clouds stay over it; the light
  it gives the city is unchanged. Measured on the night reference picture of a skyline 8-10 km off.
- The sky's reflections in water and glass now show the Cinematic look's twilight as it is drawn above them.

### Cinematic's sky: the twilight and the night as the reference pictures show them

- **The twilight sky** (the Cinematic look; no row): as the sun sets (from 2 degrees above the horizon) the sky deepens to a saturated blue high
  up while a bright orange band holds low toward where it set, for minutes, instead of the whole sky fading together.
  Just after sunset the upper sky takes a purple light that is gone a few minutes later. Measured on two reference
  pictures (just after sunset, minutes after).
- **The night sky**: navy instead of gray, about two and a half times brighter at the horizon than high up (the reference's
  night far from the city), coming in under the twilight as it fades. The stars, the moon and the sun's disc are
  drawn over it as before.
- Only the sky you SEE changes (and its reflections in water and glass): the light the sky gives the city (the shade,
  the clouds' light) stays as it was. The blue hour's bright violet sky is no longer drawn in this look (it was far
  brighter than the reference's clear twilight); its violet light and tone on the city stay.

### Cinematic: a blue hour after sunset, a neutral night

- **Cinematic's blue hour** (the Cinematic look; no row): from sunset until the sun is 6 degrees down, a bright violet-blue
  sky (bluer at the horizon, magenta higher up, as the reference just after sunset), the city's light turned violet and the
  dusk tone on; all of it fades out by 12 degrees down. The clouds, the stars and the sunset's own glow stay over it.
- **Cinematic's night**: the sky as dark as Natural's, the city's unlit walls neutral instead of warm (Night light color
  50%, measured on the night reference picture). The brightness is Natural's.
  Volumetric Weather's rain curtains, spray and wet ground keep the night's own color (they read the game's ambient
  color, which Light and Shade now leaves untinted while its shade by direction lights the city).

### No black shade under signs and bridges

- **Corner shade** took everything it met but trees as solid all the way down, so the road under a sign, a gantry
  or a bridge lost its whole sky on that side and read black -- most of all under the Cinematic look's bright shade. What
  stands over a meter above the terrain and the buildings (signs, bridges, elevated roads, props) now hides the sky
  only as deep as it is (3 m); buildings and the ground hide it as before.

### A Cinematic look, a dusk tone, every street lamp's shadow (the look RUN; its lamp shadows taken out of it)

- **Cinematic** (Presets tab, Look): a new look after Real, made from the numbers of reference screenshots: a
  high-key day with a light, neutral shade (a white wall's shaded side about half its sunlit one on screen), the
  whites never clipped and blue air on the far skyline; the city a dark silhouette against the sky at sunset;
  Cinematic's way with lights. Its night is Natural's (no violet light, tone or sky:
  run in game, Cinematic's night turned out to look much like Natural's). Every look now puts back the defaults of the
  rows Cinematic moves (Dusk and dawn brightness, its way with lights) and of the
  violet night rows no look sets now (Night light color, the night air, Dusk and night tone, the night sky), so
  picking Natural after Cinematic gives Natural.
- **A violet night sky** (no row shows it and no look sets it now: `NightSky` in LightAndShade.xml, 1 = Cinematic's level,
  0 = off, the default): while the sun is up the sky is the model's; as it sets, a bright magenta-violet night sky
  comes in under the twilight, wherever the twilight has grown darker than it, and holds through the night
  (brighter toward the horizon, fading out below it). The clouds, the stars and the moon stay over it. While it is
  drawn, Volumetric Weather's far clouds fade into it instead of into the game's dark night sky, and its clouds'
  light is at least 1.3 times what they take from the game.
- **Cinematic's way with lights, in the Cinematic look alone** (no row shows it): narrow spotlights and floods (up to 50
  degrees) wash the walls they graze much further down, as the reference's facade lights do, and reach half as far again;
  nothing is ever darker than before, and street lights, the ground under any lamp and walls a lamp faces are left
  exactly as they were. Light Maker's lights and warning lights take the same style (white-hot cores, no rays).
  Picking any other look turns it off.
- **Night light color** (Light tab, Night, 0% by default): the light on unlit roofs and walls at night -- the
  night's own and the city's glow -- turns toward a magenta-violet at its own brightness. What draws the sky
  (Volumetric Weather's clouds, the ground below the horizon, the reflections' sky) keeps the old colors. At 0%
  nothing changes.
- **Dusk and night tone** (Picture tab, Tone, 0% by default): from sunset on, a split tone on everything but the
  sky -- warm darks and rose mids at sunset, violet darks under warm lights at dusk and at night -- each pixel's
  brightness kept, lamps, lit windows and colored lights keeping most of their own color. At 0% the tone's pass
  is as before (none at night).
- **Shadows from every street lamp** (Light tab, Night, after Lamp shadows, 0% by default, in no look): street
  lights and every other wide lamp but vehicles' cast shadows now, as narrow floodlights already did -- a box or a
  pole darkens the pool behind it, the lamp's own head never its pool, tree leaves let part of the light through.
  From what is on the screen; far lamps fade out of it. It needs Lamp shadows on, so the Low preset takes its cost
  away; the benchmark has a step for it. Run in game: dotted, sometimes wrong shadows round thin poles and a large
  frame-rate drop, so Cinematic no longer turns it on (every look sets it to 0%).

### Wet streets and puddles move to Volumetric Weather

- **Wet streets in rain** (the Light tab's row, with its puddles and the wet reflections) are no longer in Light and
  Shade: Volumetric Weather draws them now. An old `WetStreets` line in LightAndShade.xml is ignored quietly.

### Trees shaded inside under lamps

- **Lamp shadows** (was Spotlight shadows): a tree under or beside a street light was lit right through its
  canopy. Now, under any lamp but a vehicle's, the light reaching a tree's leaves falls off with the leaves it
  passes through on the way, so the inside and the far side of a canopy go darker. It works from what is on the
  screen, so it is best seen from above and from the side; off in the Low preset with the rest of the row.

### The sun stays behind Volumetric Weather's far clouds

- At sunset with Volumetric Weather's curved clouds, the sun showed in front of the clouds at the horizon. Those
  clouds fade into the distance by letting the sky behind them through (60% of a cloud at the horizon), and the
  sun, drawn after the clouds through what they leave, came through that share too. The sun's disc, its lift and
  its glare now take a curved cloud along the sun's line as it is before that fade (worked out from Volumetric
  Weather's own cloud layer, at most x4 the cover read); the sky's color and the picture keep the cover as drawn.

### Polish before release: presets, defaults, the panel, plainer words

- **Quality** (was Performance): High and Low. The old High, with the corner shade (shade by pixel) worked out on
  every pixel, cost a lot for little difference: it is gone, and the old Medium (a quarter of the pixels) is now
  High, the default. Full size is still on the Corner shade resolution row (it reads Custom). High also turns on
  real materials and detailed materials; Low turns both off with the rest.
- **The defaults are the author's settings**: corner shade at half size, real materials and detailed materials on
  (every part), wet streets 200%, no distance haze (from 10 km), definition on trees 100%, the moon 300% bright and
  65% big, lamps 65% bright with 200% reach, spotlight edge 80%, headlights 400% / reach 330% / seen 400% as far,
  high beams 120%, 65% warm and 35% LED headlights, tail lights 245%, brake lights 390%, tail reach 110%, brake fade
  0.6 s, and the Camera tab's numbers (eye adaptation aim +0.1 / range 3 stops, focus on the center, shutter 45
  degrees, largest blur 0.7%). An existing settings file keeps its own values.
- **The looks**, redrawn round the new Natural as a starting point: each now also sets the clear-sky and low sun,
  the shade's blue, the visibility, where the haze starts and its color. Dramatic is now **Cinematic**.
- **The panel**: a first tab, **Presets**, with the look, the quality and your own presets. Every tab is as tall as
  its rows, up to the screen (it was the first tab's height, at most 600, the rest scrolling), and 620 wide.
- **Plainer words**: headings without "The" (Sun, Shade, Air, Night, Moon, Distance), every "Its ..." / "Their ..."
  row named in full, and plain names for the rows that had a technical one (Corner shade, Light from the open sky,
  Physical atmosphere, Clean sunlight, Distant shadows, Detailed materials, ...). The settings' names in
  LightAndShade.xml are unchanged.

### The moon lights Volumetric Weather's clouds all night

- The clouds stand in the light the moon gives the city, all night, not only in the twilight's last minutes: they
  were lit at the moon's level until the sun was about 10 degrees down, then dropped to a third of it a few minutes
  later (the twilight sky's correction faded out, and nothing took over for the moon). The moon's own light now
  carries the same correction (about x3), whichever is the larger.
- It fades as the moon sets (all of it from 3 degrees up, none from 1 down) and under a full overcast (Volumetric
  Weather's cover from 75% to 100%). The moon's phase does not change it, as it does not change the city's moonlight.
  The Moon brightness row is the disc's alone and does not change it either.

### The sun's glare (Sky tab, the sun's rows; ON by default)

- **Sun glare** (on / off, on): the sun's own glow, rays and lens flare, matched in numbers to two reference pictures of
  a modern game's sun. Drawn from where the sun is and how much of it is seen -- sampled over its disc, through what
  the clouds leave of it -- so a building or a thick cloud in front takes it away, half the disc gives half, it sets
  with the disc and is gone at night; the moon, lamps and lit windows are untouched. It goes onto the finished picture
  (the sky's curve could never show the white round the sun): a white core about 7% of the picture's height across, a
  glow falling off over about a sixth of the height, twelve thin rays (every third stronger), and three ghosts on the line through the sun and
  the picture's center (a small pentagon, a large pentagon's rainbow outline, a rainbow arc on the sun's side). The same
  at every height of the sun; as the disc sets it fades with it (half the disc over the horizon: half the
  glare). The share of the sun seen is eased over a tenth of a second, so leaves,
  wires and a building's edge crossing it do not make it flicker.
- With it, **the sky round a bright sun turns paler**: where the sky is brighter than a sunlit white card under the clear
  sky (the sun's height alone: not the clouds or the shade's rows) AND a channel reaches the screen's ceiling, and while
  the sun is over the horizon, it goes toward white, as a camera's channels clip one by one -- a low sun's sky is cream to white round it rather than a
  saturated orange-yellow. The day sky away from the sun (darker than the card) keeps its color exactly; the haze
  takes the same.
- **Sun rays** and **Lens flare from the sun** (0-300%, 100%): the rays and the ghosts against the fit.
- Costs three passes at the end of the frame: two of one pixel (the share of the sun seen, and the share kept) and one
  over the picture. The twilight sky (nothing of it at the screen's ceiling) is never washed.
- Shaders changed on the Windows bundle only (the Mac and Linux bundles get them with the release): the new
  RealLight/SunGlare; RealSky.cginc (the wash), so every shader including it, and Camera.shader and Air.shader.
- Fixed: a hard arc round a low sun (first seen at sunset). The sharpening reads its strength on green alone, and
  held every channel to 0..1 where it sharpened but left a pixel whole where it did not (green at 1): so the sky's red,
  over 1 near a low sun, was clipped to 1 outside the line where the wash brings green to 1 and kept inside it -- a step
  of about ten codes in red along that line. A sharpened channel is now held to 0..1 or to its own value if higher:
  within 0..1 the clamp it always was (the city unchanged), and the sky round the sun reads as it did inside the arc.
  Taa.shader (Windows bundle only).

### The sky as it is (Sky tab)

- **The sky is the model's own color.** The sky's look is gone: "How blue the sky is", "Shade of blue", "Blue at the
  horizon", "Brightness at the horizon", "Sunset glow" and the corrections built for them (the afternoon horizon held
  blue, the blue boost along the daylight locus, the warm side's share, the low sun's glow). What is drawn is one
  atmosphere's sky (Bruneton's precomputed scattering, fifteen wavelengths) white-balanced and nothing else; the air's
  haze, the sky below the horizon, the reflections and Real Glass's sky-light cube take the same color. It still goes
  through the game's tonemapper, which keeps a color's ratios, so its chromaticity reaches the screen as the model
  has it. The afternoon horizon toward the sun is now as warm as the model makes it, and a sunset is the model's.
- **Sky brightness** is gone: the sky stands to the sun as the model has it (it was 85%). The clouds' overcast light,
  the reflections' sky and the game's own sky (twilight, night) follow: about +18% for the real sky, +12% for the
  game's sky on screen.
- **Haze in the sky** is gone as a row; the sky keeps its haze as before (the clear sky's, turbidity 1.7). The light
  in the shade is unchanged.
- "Keep the LUT off the sky" is gone: a color LUT now always leaves the sky alone (its default).
- **Haze color** keeps only its warm half (-100% to 0%): above 0 it took a share of the sky's look, which is gone.
  With the look gone the haze's color is the model's sky at the horizon, darker than the look's (which brightened
  the horizon x1.65).
- A settings file or a saved preset that still holds the removed rows loads quietly; the next save leaves them out.
- Shaders changed on the Windows bundle only (the Mac and Linux bundles get them with the release): RealSky.cginc and
  SkyLight.cginc, so RealLight/Sky, Air, Horizon, SkyLightCube and SkyReflection.

### Faster gather (Light tab, after the shade by pixel's size; OFF by default)

- **Faster gather (trial)**: a trial of a cheaper shade by pixel, off by default; nothing is known yet of what it saves.
  The light bench cannot time it, and the game has not been measured with it on. The Benchmark has a row for it
  ("Faster gather ON"), which reports what turning it on saves.
- The gather's far steps read a depth pyramid -- four levels, half to a sixteenth of the picture each way -- in place
  of the full-size depth and normals (the normal then only where a step finds a surface), the level by the step's
  distance from the pixel in pixels (after Intel's XeGTAO). Near steps read exactly what they did.
- The gather's noise pattern moves from frame to frame while Light and Shade's anti-aliasing runs (it averages it); without
  it the pattern stays still, as before.
- Checked against Unreal's path tracer: the 51 view points 0.140 -> 0.142 stops, the facade 0.213 -> 0.212; forcing
  the levels one and two coarser: 0.147 and 0.152. Off, the picture is exactly as without the row.

### Creases in sunlight (Light tab, after Soft sun under cloud; off by default)

- **Creases in sunlight** (0-100%, 0%): a look, not physics. The shade by pixel lets what stands close -- a sign's
  letters, a ledge, the top of a recess -- hide part of the sun under a clear sky too, as Soft sun under cloud does
  under full cover (the same cone, 30 degrees round the sun, within 3 m), so sunlit walls darken under them. Shadows
  stay as sharp as they were: only the shade by pixel takes part. With both, the larger share counts, not the sum.
- On the light bench at 100%: under a letter at noon a third darker, the recess's top a few percent; open ground
  unchanged, an open roof up to 6% darker with a low sun, and the ground in a wall's shadow near its foot up to 30%
  darker (the sun a shadow lets through, hidden too). Unreal's path tracer, with its sharp sun, scores it slightly
  worse (facade points 0.213 -> 0.218 stops). Needs Shade by pixel and Light and Shade's sun pass.

### Bent normals (Light tab, after the shade by pixel's rows; on by default)

- **Bent normals** (Bent normals, 0-100%): the shade by pixel's gather also takes the mean direction of the open sky
  (GTAO's bent normal, Jimenez et al. 2016), blurred with the change. The open land's probe is then taken along that
  direction as well as along the surface's normal, so a wall at the bottom of a narrow street lights from the open
  part of the sky above it. Open surfaces are unchanged (their bent normal is their normal).
- The materials layer's specular occlusion takes the open cone round the bent normal against the reflection direction
  (GTSO, Jimenez et al. 2016), in place of Lagarde and de Rousiers' formula, while the share is above 0.
- Scored against Unreal's path tracer (tools\ue-bench.ps1 -Pixel -City): 51 view points 0.157 -> 0.140 st (settled),
  facade 0.212 -> 0.213 st. The specular occlusion has no score yet (no reflection reference in the bench).
- Fixed 2026-11-12: the game drew the other variant, the probe's step along the bent normal alone, which the same
  bench scores 0.250 st (worse than no bent normals). It now draws the scored one, the step times the open share.
- Cost: the gather writes a second target (the bent normal) and the blur runs both: two more half-float targets at the
  gather's size while the shade is on, whatever the share; the bent sectors are walked only while the share is above 0.

### Camera work (a new Camera tab; every row off by default)

- **Exposure** (Compensation in stops; **Eye adaptation** with its aim, its limit and two speeds, one for a brighter
  picture and one for a darker, from the picture's geometric mean). The exposure is applied to the scene before the
  picture's curve, and the sky's haze takes the same gain (Air.shader), so the two stay in step.
- **Depth of field** (Depth of field, Focus on the center, Aperture, Sensor height, Lens scale, Focus speed, Aperture
  blades): the thin lens's circle of confusion on the game's own camera (focal length from its field of view and the
  sensor's height; focus on the camera's focus point, eased, or on the center of the picture), a half-size gather over a
  golden-angle disc stretched onto a polygon of N blades (round at 0), bright spots keep their brightness. Lens scale
  makes the blur bigger: a real lens at city distances shows little.
- **Motion blur** (Motion blur, Shutter angle, Largest blur): the camera's motion only. Moving things have no motion
  vectors in this game, so a moving car or citizen does not blur. A still camera is not touched.
- **Star streaks** and **Lens dirt** on the glare (both need the glare): streaks one pair per aperture blade, a
  normalized spread, and a procedural smudge pattern of mean 1, so the glare's light stays what it was.
- **Lens flare** (ghosts and a halo from the picture's bright parts, at quarter size), **Vignette** (the cos^4 falloff),
  **Chromatic aberration** (three spectral bands), **Distortion** (Brown-Conrady, k1; plus is barrel, minus is
  pincushion) and **Panini projection** (wide views with straight lines). Distortion and panini move the picture, not the
  mouse: clicks drift at the edges, so they are for pictures, free cameras and screenshots.
- The order: exposure, depth of field, motion blur, then the glare; the lens (flare, panini, distortion, aberration,
  vignette) after the anti-aliasing and before the tone. The sun's disc, the horizon and the sun's lift are drawn after
  the image effects, so the lens does not distort them.
- Off means off: nothing is drawn, nothing held, for a row that is off. Light and Shade's own states (the light off, an
  info view, the Snapshot tool, a failure) take all of it away.
- Checked in Unity 5.6 (`tools/test-lens.ps1`): identity at zero, EV +1 doubles, the thin lens against the formula,
  a bright spot's energy through the blur, still motion exact, the panini and distortion against their formulas, the
  star streaks' energy, the flare's place. Not checked in the game (the author's judgment): every look value, the
  motion smear's length against the shutter (reported, not asserted), the Metal and Linux shaders (Windows bundle only).

### Materials by pixel

- **Materials by pixel** (Light tab, off; **Their strength**, 100%): near buildings say what each surface is, from
  the mask already in every asset: windows, roofs and walls each take their own roughness, where Real materials
  gives every pixel one. Held against Unreal's path tracer on matte-to-polished swatches: 0.07 stops off, where one
  material is 0.78. Most visible on level surfaces toward the sun; walls change little.
- **Relief** (Light tab, under it, 100%): stone, brick and tile catch the sun from their own texture, lighter
  read as higher, on near buildings and, with Far buildings on, far ones; never on glass. A bump mapping held to the exact answer on a known surface.
- It moves near buildings onto Light and Shade's copy of the game's building shader, compared against the game's on a real
  city with nothing to tell them apart; given back in info views, on snow, in the asset editor and with Light and Shade off.
  Terrain keeps the game's.
- Fine detail no longer sparkles on smooth surfaces: what the normal does inside a pixel goes into the roughness.
- Props' bare metal and vehicles' lacquer: metal reflects in its own color, and paint gains a coat over a broad lobe in the paint's
  color. They need Shade by pixel.
- Four rows under it, each off until tested on a real city: **Far buildings** (the LOD copies and the render groups),
  **Other buildings** (Basement, NoBase), **Vehicles** (road vehicles, trains, ships, aircraft and helicopters: paint reflects as lacquer) and **Props**
  (the default prop shader).
- **Ctrl+Shift+F9** in a city checks the copies: the simulation pauses, each part is shot as the game draws it, as the copy
  draws it and as the game again, and the numbers go to the log, the pictures to "RealLight port check".

### Clouds down to the map's edge

- While the sky carries on below the horizon, Volumetric Weather's Curved clouds are told so and go on down
  to the map's edge, instead of stopping on a straight line at the curved ground's horizon.

### Depth: trees that keep their form, and a sun that cloud spreads

- **Definition on trees** (Picture tab, 0%): Definition leaves trees and grass alone by default. A tree is dark of itself,
  and deepening it against bright ground crushed its inside to black holes. Windows, walls and the rest keep it.
- **Soft sun under cloud** (Light tab, 100%): from 40% cover up the sun, its brightness and direction kept, turns from a sharp
  disc into a wide light (60 degrees across at full cover): its shadows go soft, and what stands close -- eaves, ledges, sills --
  hides part of it, so a sunlit wall shades under them as a wall in the shade does. Held against Unreal's path tracer with a
  sun that wide.

### Light on the ground at dusk and dawn

- **Light at dusk and dawn** (Light tab, 100%): the ground no longer goes as dark as midnight under a
  sky still lit. From just above the horizon the sky's own light fell under the night's, so sunset and
  sunrise had the night's ambient. Now the shade keeps about a stop more through the twilight, warm
  under the sunset's clouds and turning to the night's blue, gone about 5 degrees under the horizon.
  None under full overcast. Night and day are as they were.

### Vehicle lights of their own

- A new group on the Light tab, **Vehicle lights**. **Headlight brightness** (it was Vehicle light
  brightness) now goes to 1000%, and **Headlight reach** (100-600%, 300% by default) sets how far they
  carry apart from Lamp reach, which is now the street and building lamps' alone.
- **Every car its own headlights**: warm halogen, xenon or cold LED, each car keeping its own, a little
  different from the next. **Warm headlights** (45%) and **LED headlights** (30%) set the shares, the
  rest xenon; off, every car has the game's color again.
- **High beams** (100%: twice the range): a car at speed on a dark road, with no lamp lighting it and
  nobody ahead or coming, lifts its beam, and dips again for traffic or a lit stretch. Lit roads are
  those with a placed lamp of 12 m range or more.
- **Tail lights** are a red glow behind the car, not a flood. The game has no tail lights of its own;
  those of Tail Lights Mod for Vanilla Vehicles are floodlights cloned to shine all round to 7-10 m,
  and any vehicle's red light counts now: one deep red cone pointing back and down, 5 m long (**Tail
  light reach**), with its own **Tail light brightness** (30%).
- **Brake lights** follow the car's real braking, as its acceleration, not its speed, and stay on
  while it stands. **Brake light brightness** (150%) and **Brake light fade** (0.25 s) ease them on and
  off, on the car's lamps too.

### Haze starts at a distance

- The distance haze began at the camera, so from a city view a kilometer or two away it laid the
  horizon's light over everything: a black sea came out gray. A new row on the Sky tab, Haze starts
  at (2 km; 0 km is the old behavior), leaves the air nearer than that clear and grows the haze
  from nothing past it, so far skylines still fade. It shrinks to nothing as the game's fog
  thickens, so foggy weather still reaches the street.

### Wet grass and soil in rain

- Rain gave every level surface the same film of water: roads looked right, but fields turned into
  a gray mirror of the sky from a city camera's low angle, with the city reflected upside down in
  the grass. Each pixel is now told apart by its own color (its color over the light that lit it):
  gray ground (asphalt, concrete, stone) keeps the film of water as before; soil, brick and tiles
  darken as wet porous things do, their color deepening, with only a little sheen; grass and trees
  darken half as much, with a soft sheen of drops, no puddles and no reflections of the city.

### Colored lights

- The picture turned bright pure colors toward white: a red tail light or warning light showed
  pink or nearly white, a green signal pale. "Colored lights" (Picture tab, 100% by default) keeps
  the color of whatever gives off light -- found as a pixel brighter than all the light reaching it
  could make it, so lit walls, brick and painted surfaces are left as they are. Red lights stay red,
  green signals green, sodium lamps orange. It needs "Shade by pixel" (off in the Low preset).

### The horizon turns gold near sunset, not in the afternoon

- The sky's color sliders boost the blue, but the boost also took the horizon toward the sun, a
  little warmer than white all day, to a strong yellow from mid-afternoon (at 19 degrees of sun
  #FFEA3E). Colors warmer than white now keep the real sky's own color until the sun is 5 degrees
  up: a pale cream that turns gold as the sun sinks (#FFEECE at 19 degrees, #FFE47A at 6). The
  boost comes back over the last few degrees, and the sunset's pinks and oranges from the sun at the
  horizon down are as before. The blue side keeps the sliders' boost at every height.
- The real sky's own horizon toward the sun still warmed through the afternoon (a cream by the
  time the sun was 30 degrees up). It is now held at the early afternoon's blue until the sun is
  about 5 degrees up (#DEF0FF at 25 degrees, #DAF5FF at 6), then turns gold over the last few
  degrees before sunset. While held, the sliders' color boost works as by day.

### Vehicles' lights seen from farther away

- A vehicle's head and tail lights faded out a few hundred meters from the camera: each light fades
  over its own distance, and is drawn only while its vehicle is. "Vehicle light distance" (after
  Vehicle light brightness, 100-400%, 300% by default) stretches that fade and, from dusk to dawn,
  the distance vehicles with lights are drawn at; by day they are drawn as far as the game draws
  them. More of the city's traffic is drawn at night: zoomed out, more lights to draw.

### Spotlights with an edge, and their shadows

- A floodlight's beam faded all the way from its center to its edge, so a lamp shining up a wall lit
  it with the beam's dim rim only: a soft blob. A real fixture's beam is about even inside, with a
  short fade at its edge, and where it meets a wall it draws a crisp V. Spotlights now give their
  full light over most of the beam and fade only at its rim ("Spotlight edge", 75% by default; 0%
  the game's), with the same light through the beam as before: across a beam 6 m up a wall, 1 m off
  its center, 47% of the center's light before, 90% now.
- A floodlight's beam went straight through the building: a ledge, a sill or a cornice did not stop
  it. Narrow spotlights (floodlights, not street lights or vehicles' lights) now cast shadows from
  what is on the screen ("Spotlight shadows", on by default, off in the Low preset): the way from
  each lit point back to its lamp is walked through the depth buffer, a step every 4 pixels. In the
  test, a 40 cm ledge 4 m above a wall washer darkens every point behind it, and nothing else moves.
- The game's floodlights spill half their light all round (Flood Light Short: a 40-degree beam
  with half its light leaking every way), so just past the beam's rim there was still 41% of the
  light inside it, and no edge could show. Narrow spotlights now keep only part of that spill
  outside their beam ("Spotlight spill", 25% by default; 100% the game's), the beam as bright as
  before; street lights and vehicles' lights keep the game's. A log line (detailed logging) lists the
  placed spotlights round the camera with their beam angle, range and spill.

### Steady lit windows

- Some buildings light their windows with soft additive planes a few centimeters in front of the
  facade (Workshop 2722988384's interiors): each fades by the depth of what is behind it. The
  anti-aliasing draws the scene, and its depth texture, a fraction of a pixel off each frame, but
  not the see-through layers (so far lamps do not flash); on a slanted facade the depth read a
  fraction of a pixel off is tens of centimeters off, and those windows flickered. For the
  see-through layers alone, the depth texture is now read back by that fraction (an exact copy on
  flat surfaces): in the test, such a plane went from 28% off the steady picture on average (84%
  at worst) to 0.16%, as steady as drawing it jittered, with the far lamps left as they are. Every
  other see-through layer (clouds, halos, water, smoke) reads the depth it is drawn with, too.
- Close up the same windows still flickered at night: the planes are also depth-tested against the
  scene, a few centimeters from the facade, and that test used the shifted depth too. The un-shifted
  depth now goes into the depth buffer for the see-through layers as well, and the scene's own is
  written back after them. In the test, a plane 2 cm in front of a facade 25 m away changed 196%
  frame to frame before, 128% with the depth texture alone, and 0.12% now.

### No square round bright lamps at night

- The night air (the city's light scattered back by the air over it) is the glare's widest level,
  a sixty-fourth of the screen a texel, and it was read bilinear: a bright lamp (stadium lights)
  in one or two of those texels showed as a soft-edged square in the sky. It is now read through a
  cubic B-spline (Sigg and Hadwiger, GPU Gems 2, 2005): the same light, a round glow.

### Placed lamps lit like the rest

- A placed lamp (street lights, light poles, most prop and building lights) is not drawn one by one:
  the game bakes it into its area's light mesh, drawn with a second material that Light and Shade had
  left alone. So placed lamps kept the game's flat falloff, its color, no brightness and no reach,
  with a hard edge at the end of their range, while the same lamp being moved (drawn one by one)
  showed Light and Shade's. RealLight/Lamps now draws the areas' light meshes too (the game's batched
  layout decoded: blinking, switching off by day and a building without power all kept), with the
  reach drawn over the range baked in, and the areas' bounds grow for the longest reach so a lamp
  near an area's edge does not drop out at the screen's edge. Lamps floating on water stay the game's.

### Distant lamps steady again

- See-through things (lamp glows among them) are drawn without the anti-aliasing's sub-pixel shift
  again: a far lamp's glow is smaller than a pixel, and shifted it lit up in some frames and not in
  others, so distant street lights flashed and faded. This undoes the flickering-windows change
  below, which was a guess; that building's windows are still open.

### Off means off

- **The camera's field of view** (the C key's popup, 30 degrees by default against the game's 33.7)
  is the game's again while Light and Shade is switched off, and comes back with it.
- **Motion vectors**: Light and Shade's anti-aliasing asked the camera for them and never gave them back,
  so the game kept drawing that pass after Light and Shade went off. They are switched off again with
  the anti-aliasing unless the camera had them before.
- A sweep of everything else Light and Shade holds found it given back on switch-off: the fog, shadows,
  textures, the light's inputs, lamps, Lumina's and Render It!'s groups, and every value Volumetric
  Weather and Real Glass read from it. What stays different after switching off is the active
  Render It! profile, which Light and Shade has re-apply.

### Warm haze

- **Haze color** (Sky tab) now runs from -100% to 100%: below 0% the haze turns warm, toward a
  4000 K white at its own brightness (a dusty, golden day's haze at -100%); 0% is still the real
  air's color, above it the sky look's blue as before.

### The author's look as the defaults; your own presets; a twilight line and flickering windows

- **New defaults = the author's settings** (every look, night, lamp, sun disc, moon and picture row):
  the shade at its real 100%, a city's ground (15%), the full shadow at a low sun, the sky 205% blue
  with a 175% / 165% horizon, haze 95%, tone 45% / 45%, definition 60%, sharpening 55%, night 860%,
  lamps 130% in the game's color with three times the reach and the cars' light, the sun's disc 300%
  at 85%, the moon 150% at 75%, wet streets 30%, materials' strength 15% with glints 55%. The rows
  Performance covers stay High's (shade by pixel in full, real materials off). A file already
  saved keeps its values.
- **Looks**: Natural is the new defaults; **Reference** and **Signature** are gone -- Real now has
  Reference's ground and shadows (the path tracer's settings), and Signature became Natural. A file
  that had either shows Custom until a look matches. Vivid, Soft and Dramatic moved with Natural,
  each kept on its side of it.
- **My presets / Save as** (Light tab, Presets): save every light row under a name, load or delete
  one later. Each is a file in "LightAndShade presets" next to LightAndShade.xml, written like it -- copy one
  to another player to share a look. An empty name saves as "My preset 1", 2, ...
- **A level line in the sky at dusk** (about 2 to 9 degrees below the horizon, the sky below the
  horizon on): the game's own night glow on the horizon (its sky's `_NightHorizonColor`, not on its
  night multiplier) showed through Light and Shade's twilight above eye level but not below it, where the
  sky below the horizon is drawn over the game's. It is now held back as much as Light and Shade's sky is
  drawn.
- **Flickering windows** (e.g. Workshop building 2722988384, whose lit interiors are additive
  particles just behind the glass): Light and Shade's TAA drew see-through things with the still
  projection while the depth they are tested against was jittered, so their edges changed from frame
  to frame. They are jittered with the rest now; the TAA, which runs after them, resolves them.

### Less blue by day, a gentler clear sun, brighter vehicle lights; Lumina written over; the off check

- **Blue in the shade** (Light tab, after Light in the shade; 50%): the sky's light in the shade
  turned toward gray at its own brightness by day (faded in over the sun's first 10 degrees) --
  the probe, the shade by pixel and the ground's light follow; the drawn sky does not. From the
  author's park pair (Light and Shade vs DLSS 5): Light and Shade's dark tones were half a stop bluer.
- **Haze color** (Sky tab, after Haze in the distance; 0%): how much of the sky look's saturation
  the distance haze takes. The haze had taken all of it (the sky's 215% x the horizon's 175%), so the
  far city turned bluer with distance than DLSS 5's.
- **Sunlight under a clear sky** (Light tab, after the low sun; 90%): the sun's light with no
  cloud, brought back by the clouds; the shade keeps its own scale.
- **Vehicle light brightness** (0-300%) and **Lamp reach** (100-300%) after Lamp color: a vehicle's
  lights (headlights, tail lights, sirens) apart from the street's, and how far every lamp's light
  carries -- the inverse square on the game's range x the reach, windowed at the range drawn.
  A longer reach draws bigger light volumes. tools/lamp-bench.ps1 checks it within 0.1%.
- **Lumina** (Workshop): it stands down only while Render It! is enabled, so without Render It! its
  tonemapper, sky and "Disable classic fog at night" acted under Light and Shade. Light and Shade now holds the
  camera's tonemapper, the sky's Rayleigh/Mie, the environment cube and the game's fog rows over it
  while Light and Shade is on; dynamic resolution, simulation speed and rain stay Lumina's.
- **The off check**: Light and Shade reads the game's rendering state (camera, effects, command buffers,
  shadows, quality, fog, sky, lamps, texture filtering) before it first comes on, and again a few
  seconds after it is switched off, and logs every difference ("off check: ...") -- so "Light and Shade
  off" can be shown to be the game's own picture.

### The Signature look; Light and Shade's LUTs removed

- **Look: Signature** (Light tab, Presets, before Custom): the author's own settings as a look --
  Reference's light (the shade at 100%, a city's ground at 15%, the full shadow at a low sun, the
  visibility's haze) under a deep blue sky to a bright horizon (blue 215%, at the horizon 175% and
  brightness 165%), a light tone (45%, its color 45%) and definition (60%). And rows of its own,
  which the other looks leave as they are: light at night 860%, the sun 300% bright at 85% size,
  the moon 150% at 75%, sharpening 55%, wet streets 30%, the materials' strength 15% and glints 55%
  (these two act only with Real materials on, a Performance row).
- **Light and Shade's LUTs removed**: Light and Shade Cinematic and Light and Shade Natural (grades measured from
  DLSS 5, from before Light and Shade's picture took the LUT's place), the "Use Light and Shade LUT" switch
  and the LUT it put back. Light and Shade's picture needs no LUT; Unlock LUT still puts the game's or
  Render It!'s on top. The two files it used to write in `Addons\ColorCorrections` are no longer
  made.
- The light bench reads the Render It! profile the game was measured under ('REAL Light',
  2026-10-24) from `tools\renderit-real-light.xml`, not from the game's `RenderItConfig.xml`.

### Glints by material

- **Glints by material / Glint roughness** (Light tab, after Light through leaves; 0% by default,
  so opt-in; roughness 50%): the sun's highlight as each asset's own specular map asks for it. Every
  one of the game's shaders that reads the light buffer (50, disassembled) ends with the buffer's
  alpha x the asset's specular map x the light again; Light and Shade's lighting pass now writes a GGX
  lobe there (the height-correlated Smith visibility, Schlick's Fresnel from 0.04) in place of
  Unity's Blinn at an exponent of 128, divided by its own light plus the shade's probe at the
  normal, so the game's final passes give every building, prop, vehicle and road the highlight its
  material asks for, Workshop assets included, with no pass of Light and Shade's after theirs. The shade
  by pixel's write-back corrects for the light it changes; where wet streets draw, the water's own
  highlight takes over. On the light bench (`tools\test-shine.ps1`) the drawn highlight is the lobe
  to 0.06% on average over the view points, none in shadow; from the city camera it adds at most
  0.03 stop, from a low camera toward a low sun 1 to 4 stops by roughness (Unity's Blinn 0.3).

### The city's glow at night, and lamps that fade like real ones

- **City glow at night** (Light tab, under Light at night; 100% by default): a city lights itself at
  night -- its lamps and windows off the streets, the walls and the air and cloud over it. A warm
  light (1 : 0.78 : 0.50) in the night's shade, as much as the night sky's own under a wholly built
  city's clear sky and up to three times it under overcast, coming in from sunset (none with the
  sun 2 degrees up, all of it by 6 down). How built up the land is: the floor area of every building
  within a Gaussian of 500 m round the camera's focus over the land's (each kind's from its own
  mesh heights), read every second and eased. Part of the night's shade, so the shade by direction
  and by pixel carry it, dark corners and all, at no cost to the GPU. Sized on the author's night
  pair, Light and Shade with and without DLSS 5: the city's darks 1.5-3 stops up in a warm light; this
  gives +1.5 stops downtown under 64% cloud.
- **Lamps fade with distance / Lamp brightness / Lamp color** (Light tab): the game's lamps (street
  lights, building and prop lights) drawn by Light and Shade's shader on the game's own material, the
  same draws: the game's light was nearly flat to the edge of each lamp's reach, washing a wall in
  one even color; now the inverse square of a lamp a tenth of its reach across, windowed to nothing
  at the reach, each lamp giving the light inside its reach the game's (x23.4): +2.3 stops at a
  fifth of the reach, the same at half, -1.9 stops at 85%. Their color 60% of the game's by
  default, toward white of the same brightness (the author's alley pair: DLSS 5 paler, the lit
  walls 0.7-1.3 stops darker in gradients). tools\lamp-bench.ps1 draws them as the game does in
  Unity 5.6 and holds every reading against the maths (within 0.2%; the game's own falloff, from its
  compiled shader, too).

### Definition, and real materials off by default

- **Definition** (Picture tab, under the tone; 100% by default, by day; Lighting/Definition.cs,
  RealLight/Tone passes 1-2): DLSS 5's depth in the small dark places that the light cannot give --
  windows, balconies, the inside of a tree, under a car, painted into the textures. Each 4 x 4
  block's stops against their surroundings' (a Gaussian 5.7% of the picture's height, the sky left
  out by the depth), at a quarter size: below them taken 0.6 of the difference further below, above
  them 0.2 toward them, and lifted 0.45 stop x (1 - the screen luminance) so the level stays; the
  finest detail (inside a block) left as it is. Fitted to one frame of the author's, Light and Shade
  with and without DLSS 5 (a park, a pitch and a street at a high sun): the shape of each region's
  stops 1.23 -> 0.69 from DLSS 5's (the rest is DLSS 5 re-reading materials -- the grass, the
  pitch), the ground's mean +0.01 stop and its brightest twentieth -0.13 (DLSS 5 +0.01 / -0.14),
  the regions' medians 0.29 -> 0.21 stop rms. One radius without the band scored 0.65 but
  sharpened the finest detail 15% past DLSS 5's, and the anti-aliasing's noise with it. Rides the
  tone's pass (the tone switched off or not); in the Look presets: Vivid 125%, Soft 50%, Dramatic
  150%, Real and Reference none. test-tone-shader checks it on the GPU against the model.
- **Real materials off by default** (the author: affecting performance a lot for little to see),
  and in every Performance preset. Wet streets no longer need them: the layer is drawn for the
  wet alone while the ground is wet.

### The sun on faces the screen cannot show, and the aureole's soft shadow

- **A facade on both benches** (bench.ps1 -Facade, ue-bench.ps1 -Facade): a 30 x 20 m front facing
  the sun, its ground floor recessed 3 m under an overhang, five letters 0.25 m off the wall -- the
  shapes of the author's DLSS 5 pair -- scored apart against Unreal's path tracer (12 points).
  Unreal agrees with DLSS 5 that the recess darkens toward the overhang; the letters' sun shadows
  were already right at 15 and 30 cm.
- **The aureole's own soft shadow** (SunShadows.shader, into the shadow mask's green; SunLight.shader):
  the sky round the sun now goes through a second, wider soft shadow (a light 0.54 rad across, 32
  texels at most) rather than the sun's sharp one. Facade 0.219 -> 0.214 stop; the view points
  unchanged. Wider was better on the facade but worse elsewhere (the disk's plane ran past the floor).
- **The sun on faces the screen cannot show** (Indirect.shader UnseenSun): the shade by pixel took
  each sample's light from the screen, so a sunlit face turned away from the camera -- a row's lit
  side seen from behind -- gave nothing to the walls across from it. Now such a sample finds that
  face along the city's height field, takes how much of it the sun reaches (the city's sun heights),
  and lights it with the sun and the aureole. Mean miss over the 51 view points 0.215 -> 0.157 stop;
  the canyon's back wall at noon -1.52 -> -0.42. Only with the city's height field.
- Tried and left out: the scene's own albedos for the shade by pixel's guess (worse with the term
  above: 0.377), denser close steps (no gain).

### The sky round the sun, shadowed with the sun

- **The shade by pixel held against a path tracer** (tools/ue-bench.ps1 -Pixel [-City]): Unreal now
  path-traces the 17 points the light bench reads its shade by pixel at -- the tower's foot in sun
  and in shade, its walls, the canyon's street and both its walls -- and the Unity bench draws its
  game-like views in the same gray (bench.ps1 -BenchAlbedo 'wall,ground'), the bounce settled over
  12 frames. With the shade by pixel and the city height field on, Light and Shade was 0.34 stop off the
  path tracer on average over the 51 readings (0.74 with no shade by pixel).
- **The aureole as its own light** (Lighting/AmbientProbe.cs AureoleLight, LightFrame.Aureole,
  SunLight.shader): the bright sky round the sun -- the CIE clear sky's circumsolar term, 30-50% of
  the sky's light on open ground by day -- sat in the shade's level and lit shadowed surfaces as
  much as open ones: the ground in a tower's shadow read 0.3-0.8 stop too bright. Three quarters of
  it is now drawn by Light and Shade's lighting pass as a soft light from the sun's direction through the
  sun's shadow (what hides a surface from the sun hides the sky round it), falling off as a wrapped
  cosine fitted so a wall side-on to the sun keeps what the halo gives it; the shade gives the same
  light up, so open ground is unchanged. Mean miss 0.34 -> 0.22 stop (0.23 at half, 0.24 with all
  of it); the open probes 0.216 -> 0.196; with the shade by pixel off (the Low preset) 0.74 -> 0.54.
  Only while Light and Shade's lighting pass draws; the moon untouched.
- Tried and left out: the aureole in the shade's lobes toward the sun (0.34 -> 0.42): a lobe of the
  shade by direction takes from the side away from the sun what it gives toward it, and the shade by
  pixel did not take it off a sun-facing wall in a street's shade.
- Still off: a canyon wall facing away from the sun at noon (its light comes off the sunlit wall
  across, whose lit face the camera cannot see), and a wall side-on to a low sun.
- Fixed: tools/bench.ps1 had two settings merged on one line (every bench run failed since the
  Reference look's commit); tools/ue-bench.ps1 now stops when the bench writes no table.

### The Reference look, held against a path tracer

- **Look: Reference** (Light tab, Presets; after Real): Real's rows (the real sky, the shade at
  100%, no tone) with a city's ground (Light off the ground 15%) and the full shadow at a low sun
  (Shadows at a low sun 100%). Natural, the default, is unchanged; the ground and the low sun's
  shadows stay the author's in every other look. A saved Custom stays Custom (Reference is look 6).
- **The Unreal bench** (tools/ue-bench.ps1, UnrealBench/): the light bench's scene built in Unreal
  Engine 5.8 in gray (walls 50%, ground 15%), lit by a sun and Unreal's sky atmosphere with the
  daylight table's own haze, path-traced (1024 samples, no denoiser) through Movie Render Queue, a
  4-degree camera on every probe; read back from the EXRs and set beside the Unity bench's numbers.
  With Reference's settings Light and Shade's light is within 0.22 stop of the path tracer on average
  over 27 open probes at 10, 25 and 51 degrees (the walls, the roof, the shade alone in the open).
  Tried and left out: counting the circumsolar sky with the sun's beam (Perez 1990) -- it fixed the
  walls facing away from the sun but took too much from walls side-on to it (0.212 at a quarter,
  0.233 at a half). The shadowed and canyon probes wait for the bench's game-like views (the shade
  by pixel).

### The overcast shade

The author's overcast pair against DLSS 5 (the same frame; the clouds within 1% of each other): the
walls read a stop brighter in Light and Shade (facades -0.9..-1.0 stop in DLSS 5), nearly as bright as
the clouds, which real overcast never shows.
- **The shade slider gives way under cloud** (Lighting/LightFrame.cs, FillUnderCloud): "Light in the
  shade" lifts the shade against the sun; with the sun behind the clouds there is nothing to lift
  against, and the whole city rose against the sky (175%: +0.8 stop). The lift now fades with the
  sun's beam left (Kasten & Czeplak's, as for the sun): the set value in clear air, 100% under full
  cover (about 118% at 80% cover). The defaults are unchanged.
- **The clouds' light from above** (LightFrame.OvercastWall, OvercastShare): what the clouds add to
  the sky's light is the CIE overcast sky's (Moon & Spencer 1942: three times as bright overhead as
  at the horizon), so a wall gets 0.396 of the level light from it, not a uniform sky's half; the
  level light is unchanged. The shade by pixel takes away the same sky where buildings hide it
  (Indirect.shader SkyRadiance x (3/7 + 6/7 sin h) on the overcast's share): a low building across
  the street hides the dim part. The detail line logs "overcast N% of the sky light, shade fill M%
  under it". test-light checks both laws.

### Sharper shadows close in, wet streets, the night air

- **Sharper shadows close in** (Light tab, Shadows; on by default): zoomed in, the sun's first shadow
  cascade ends at the camera's focus (the game's split: 6.7% of a 1.9 km shadow distance, 124 m
  even at the closest zoom), the next two in with it (Lighting/SunShadows.cs, CascadeFit, in
  eighth-octave steps: nothing moves while the zoom holds). The game and Render It! never write the
  split (IL); Unity 5.6 will not draw the sun's atlas past 4096 (8192 and 16384 drew the same
  texels), so this is the lever. Light bench, the yard seen from 35 m, contact shadows on: shadows
  cast from within 1 m read lit 7.3% -> 1.1%, 1-4 m 90% -> 14%, 4-16 m 29% -> 0.4%; edges 0.384 ->
  0.233 off the sun's whole disc. Views from 280 m keep the game's split. test-light checks the law.
- **Wet streets in rain** (Light tab, after the materials; 100% by default, with Real materials):
  the game's ground wetness (WeatherManager.m_groundWetness, its _WeatherParams.w: up with rain,
  drying after; none on a winter map) wets what lies level and open to the sky: darker (40% of its
  light taken), water's reflection (F0 0.02, roughness 20%), puddles on up to 35% of level ground (a
  world pattern, filling as it soaks; near mirrors). The reflection is traced through the depth
  buffer into a copy of the picture (32 steps, 250 m; the copy taken only while wet), Light and Shade's
  cube where the ray leaves the screen. The materials layer now also draws at night while wet. In
  the 5.6 editor (test-material-shader): the ray from the ground before a panel meets it within
  0.4% of the screen, and a point mirroring the sky reads the same traced or not.
- **Night air** (Picture tab, after the glare; 100% by default): from 2 degrees under the horizon,
  the glare's widest level (the city's light spread over a sixtieth of the screen and more) x 12%
  added over the sky and over the distance (1 - exp(-d / 2.5 km)): a lit city's glow on the night
  sky; x (1 + 2 fog + rain). The glare's strength x (1 + 0.5 + 1.5 fog + rain) at night: the lamps'
  halos. The glare's composite is now premultiplied (the same result). test-glare-shader: the air
  adds 11.99% of the picture's light for 12%, most just over the lit ground.

### Soft shadows and light through leaves

- **Soft shadows** (Light tab, Shadows; 100% by default = the real sun's size, 0% Unity's own
  filter): percentage-closer soft shadows in Light and Shade's shadow collector. A blocker search over
  8 shadow-map texels finds how far above each surface its caster stands along the light, and the
  map is filtered over a disk that wide x the sun's 0.53 degrees, down to 1 texel: sharp where a
  caster touches, soft further out. Where the sun grazes a surface the 5x5 filter stays. Direct3D 11
  only (the search reads the map's depths); elsewhere the 5x5 stays. On the light bench, against
  the sun's whole disc ray cast: the tower's edges 0.076 off the true lit share (the 5x5's 0.080),
  nothing more read wrong; at the game's shadow resolution the real sun's penumbra is mostly
  narrower than the 5x5, so the change shows close in, as sharper contacts.
- **Light through leaves** (Light tab, Shadows; 100% by default): in Light and Shade's lighting pass,
  where the normals' alpha marks a thin surface (trees), the sun behind a leaf comes through it --
  40% diffusely, up to 100% more looking toward the sun -- times its shadow; the final pass
  tints it by the leaf's color. A surface facing away from the sun is now lifted toward the sun's
  side for its shadow test (it was lifted behind itself; nothing else facing away is lit).
- The light bench's shadow views also score each penumbra against 32 rays over the sun's disc
  (`<system><Tag>-edges.tsv`); test-contact-shadows checks the soft shadows against the 5x5.

### Look presets

- **Presets -> Look** (Light tab, above Performance; Natural by default): **Natural** is the
  author's look, the defaults. **Vivid**: a deeper blue sky to the horizon, more between sun and
  shade, less of the tone's lift. **Soft**: a paler, hazier day, a flatter shade, the full tone,
  more glare. **Dramatic**: the darkest shade and the deepest sky, a strong sunset glow, warm darks
  and cool whites, some haze for the light shafts. **Real**: every row at its 100%, the real light
  alone with no tone on top. Each sets the light in the shade, the sky's blue, brightness, hue,
  horizon and sunset glow, the haze in the distance, the tone's strength and color, and the glare;
  changing one of those by hand shows **Custom**. Stored by value in Look (append only).
- Performance's row is now named Performance, under one Presets heading with Look.

### The panel on ModsLibCS1

- The F10 panel, the camera popup (C) and the HUD button are built with ModsLibCS1 (a git submodule
  at the repo root, compiled into the DLL), as Volumetric Weather's and Real Glass's are. **Panel
  look** on the options page picks Frosted glass (the default), See-through, Blue, or Vanilla (the
  panel as it was), stored by value in PanelSkin. The old UI/UIBuilder.cs is gone.
- In the new looks the tabs are icons (Lucide's, drawn into Resources/PanelIcons.png), every tab is
  one height with its settings scrolling, choices are a row of buttons, or a list when the names
  don't fit. Every heading folds its group away and back (each tab's first open at first; the open
  ones kept in PanelOpenGroups). Every setting row ends in a reset icon, back to its default.
- **The Unlock tab**: the six rows that handed a group to Render It!'s profile (sun and moon,
  shadows, fog, texture sharpness, anti-aliasing, effects) and Keep my LUT moved off the Light and
  Picture tabs onto a tab of their own, named "Unlock ..." with no mod named anywhere in the panel.
  The six show only while Render It! is on; Unlock LUT always. The tone rows got a heading of their
  own. No text a player reads names Render It! any more.

### Performance presets

- **Performance -> Preset** (Light tab, under the master switch; High by default): the author's
  benchmark (4K, RTX 5070 Ti) had Light and Shade at 6.0 ms of a 30 ms frame, 5.4 of it the shade by
  pixel (1.8 inside that the sky hidden off the screen); every other feature 0-0.9 ms there, more on
  a slower graphics card. **High**: everything, as before. **Medium**: the shade by pixel at half
  size. **Low**: without the shade by pixel, contact shadows, shadows past their distance, light
  shafts, glare and real materials. A row of those changed by hand shows **Custom**.
- **Shade by pixel -> Its size** (Full by default, Half): the gather and its blur on a quarter of the
  pixels, the result brought back to each pixel from its four nearest by bilinear weights and how
  near their depth is to its own (joint bilateral upsampling, Kopf et al. 2007), so a wall's shade
  does not bleed onto the street behind it. On the light bench every view probe within 2.6% of the
  full size's light (most under 1%), at every height of the sun. The shader now takes the picture's
  and the gather's sizes from Light and Shade rather than the engine's screen size.
- The benchmark measures the half size and the Low preset too (23 steps, about five minutes).

### The benchmark

- **Run the benchmark** (the game's options page, Light and Shade, Diagnostics; in a city): what each
  heavier feature costs on this machine, on the view the camera is parked on. It waits for the
  options to close, counts down 5 seconds, pauses the simulation, then times every frame of 8
  seconds with the player's settings, with each feature switched off alone (shade by pixel, its
  real color, the sky hidden off the screen, shadows past their distance, light shafts, the three
  height-field features together, contact shadows, the sun pass, real materials, reflections, one
  atmosphere, the moon, the distance haze, glare, sharpening, tone by the sun, the picture), with
  all of them off, with Light and Shade off, and with the settings again -- about four minutes. Each
  step's frame time, frames a second, the mean of its slowest 5% of frames and what the step saves
  against the player's settings (read on the line between the first and last measurement, so the
  GPU warming up doesn't count). Into LightAndShade.log and "LightAndShade benchmark <date>.txt" next to it.
  The settings file isn't written while it runs; a dialog, another window in front or leaving the
  city stops it and gives everything back.

### Light and Shade's moon; fixes after a run

- **Sunset glow** (Sky tab, under the horizon rows; 80% by default): the low sun's glow on the
  horizon toward it, softened (the author: just before sunset and after sunrise "the horizon is way
  too bright / orange / yellow ... I like it as it is but it's too aggressive"). With the sun under 5
  degrees the sky's saturation takes its whole color, the sunset's orange too, and the horizon
  toward the sun stood over the screen's white -- the game's tonemapper, which the sky goes through,
  keeps the color's ratios, so the orange clipped toward yellow. The glow's brightness and the
  saturation's boost are taken down there: by the slider on the horizon toward the sun, half as much
  across, none away from it or 30 degrees up; from 5 degrees of sun up it fades out by 15. 100%: the
  sky as before.
- Fixed: **the sun could not be seen**. The disc was drawn every frame -- a log line read the
  finished picture at the sun and 3 degrees off it: 230 and 230. "Tone by the sun" takes white to
  231 (DLSS 5's soft whites), and the bright sky round the sun and the sunlit clouds end there too.
  After every image effect, the disc's own pixels (the sky's, through what the clouds leave, the
  disc's soft edge) are now lifted x1.5 on the finished picture -- the sky's fourth pass, a command
  buffer after the image effects, what is there times 1 + the lift, so its hue is kept: white at
  noon, warm low down, orange setting; nothing in front of it lifted. Read in game afterwards:
  #FFFFA3 at the sun, #E6DD9A beside it. Checked in Unity 5.6 (`DiscProbe.cs`: x1.5 exactly after an
  image effect, the depth read the right way up, a box in front of the sun untouched).
- Fixed: **black clouds for a few minutes at sunrise and sunset**. Volumetric Weather lights its
  clouds by whichever of the sun and the moon has the higher Light.intensity, and gives them its
  sunset light only while that is the sun. Light and Shade wrote its dimmed sun with the color at most 1,
  so between about 1 and 2.5 degrees down its intensity fell under the game's moon's (0.58 against
  1.24 at -1.7) though its light was 2-3x the moon's: the moon lit the clouds, almost nothing, black
  against the twilight. While the sun outshines the moon its intensity is now kept above the moon's,
  the color scaled down to match -- the same light drawn.
- Fixed: **green-ish clouds at twilight**, the far ones most. The game's ambient Light and Shade writes in
  Render It!'s place has a teal-gray key at sunrise and sunset (55, 65, 63) that the game warms
  toward olive; Volumetric Weather lights the clouds' shade with it (its log: (0.162, 0.164, 0.117)).
  The color handed to it now keeps that brightness in the hue of the light the real sky sheds (Light and
  Shade's shade: blue-gray after sunset, pink just before), from 4 degrees up to 12 down, fading out
  by 12 up and 18 down; the day's and the night's as they were.
- Fixed: **clouds black after sunset and yellow-green before it** (after the fixes above). Clouds
  over the sky went through Light and Shade's picture -- the city's curve -- while the sky behind them
  went through the game's tonemapper: at twilight the picture's toe crushed a dim cloud (0.02: code 7
  against 61) and its per-channel shoulder turned a sunlit orange one peach-yellow against a deep
  orange sky. Under Light and Shade's picture, clouds and smoke over the sky now take the sky's curve
  through the twilight band, from 4 degrees down, and the picture from 12 degrees up, smoothly
  between (the color LUT, when one is used, still grades them as it grades the city). All day on
  the sky's curve they came out tan and dull: it keeps the warm sun's color exactly and ends in a
  hard white (a white cloud #D0D0D0 where the picture shows #F4F7F6; brighter in Volumetric Weather
  they lost their detail). And the clouds' light
  multiplier (their light against the sun Light and Shade draws) is read from 10 degrees up and held
  below, eased by the real sky's weight instead of its daytime opacity: the twilight sky stays at
  the day's scale down to -9 degrees, and the clouds in front of it now do too. Worked through on the
  author's logged values: the shade at -3.6 degrees #06070A before, #464D59 now; a sunset-lit cloud
  at 1 degree #FFE4BE before, #F69B5C now.
- **Sun brightness** and **Sun size** (Sky tab, "The sun"; the author: "Can we also control the
  sun's size and brightness?"): the disc's light and its lift together (0%: no disc), its radius
  (100%: 0.4 degrees full, fading out by 0.8 -- about twice the real sun across). Neither changes
  the light.

- **Light and Shade's moon** (Sky tab, on by default, with **Moon brightness** and **Moon size**): the
  game's moon stands opposite the sun (DayNightProperties.UpdateMoon turns its light to the sun's
  direction), always full. Light and Shade's stands where the game's sun stood the elongation's worth
  of hours earlier (the sun's own turn, Quaternion.Euler(0, longitude, latitude) x Euler(t x 15 - 90,
  0, 0), that many degrees behind), the elongation by the game's day/night cycles -- (frame +
  m_dayTimeOffsetFrames) / DAYTIME_FRAMES, not its calendar, which runs far faster than the sun --
  over the mean synodic month (Meeus); a city's first night is full. Drawn by the sky shader's
  third pass from its own command buffer after the real sky: a ball lit by the sun
  (Lommel-Seeliger), the near side's maria and four rayed craters laid out where they lie, a little
  earthshine on the dark side; by day half again the sky behind it, pale; at night it hides the
  stars behind it. Its brightness found on the curve the sky's pixels go through (Light and Shade's
  picture at night, the camera's own tonemapper under the real sky): a full moon's highlands at
  code ~220, the maria ~35 codes darker at night. The game's moon and its coronas are hidden in its
  skybox (a clear texture, black coronas, every frame after the game writes them); its light turned
  to where this moon stands, held at least 20 degrees up on its bearing while it is low or set, its
  strength as before at every phase; given back off. `tools\test-light.ps1`: the phases, a day's
  12.2 degrees, the lit share, the earthshine, the law at the edge, the brightness through both
  curves, the color, the stars hidden, the light's height.
- Fixed: **white road markings yellow in the shade**, near-black shade with sparkles. The city's
  height field read the terrain with TerrainManager.SampleFinalHeightSmooth(x, z) in meters; that
  overload takes the terrain grid's cells and gives its raw units, 64 a meter (IL): the city stood
  under a field many times its height, every point's sky hidden, the shade left with the sun's
  leak through the shadows and the bounce -- orange. Now SampleDetailHeightSmooth(Vector3), meters in
  and out, the roads' and buildings' flattening at 4 m.
- Fixed: **a square round the camera's focus**. The height field's map round the focus (2 m) ended
  at a line where the whole map's (8.4 m) took over, and the march's first step with it; it now
  fades into the whole one over its outer 256 m. `tools\test-city-height.ps1` passes as before.
- Fixed: **pixelating at sunrise and sunset**, the clouds too: the game's film grain (fresh noise
  every frame, by a curve over the hour, strongest in the dark of dusk) went through Light and Shade's
  anti-aliasing and sharpening and crawled. Held at none while Light and Shade's effects are the look
  (FilmGrainEffect.m_AmountScalar, which only the game's Refresh writes; a scalar of 0 leaves the
  picture exactly).
- The sun's disc behind the clouds: through what they leave of the sky, T, cut to none below 5%
  (smoothstep to 30%), in place of T^4 -- Volumetric Weather's sky layer covers much of the sky by
  half or so, which left the sun 6%. Checked in Unity 5.6 as the game draws it
  (`UnityProject\Assets\Editor\DiscProbe.cs`). The sun is still not seen in the author's game; with
  Detailed logging, every 5 seconds while it is on the screen, the log gives the cover read at the
  sun and the finished picture's color there and beside it (`SunCheck.cs`).

### Light and Shade's LUT

- **Light and Shade Cinematic** and **Light and Shade Natural**, Light and Shade's color LUTs: Light and Shade's own
  grades, measured from DLSS 5 against the plain game (no LUT) over a hilltop view and a downtown
  view -- Cinematic DLSS 5's look over a Relight-style LUT, Natural its look over the plain game.
  They need no other LUT (Relight is no longer a requirement). They are made each time a city
  loads and kept as ordinary LUTs in the game's folder (`Addons\ColorCorrections\Light and Shade
  Cinematic.png` and `Light and Shade Natural.png`, written again only when they change), so the game's
  options, Render It! and Theme Mixer all list them.
- **Use Light and Shade LUT** (Light tab; off by default since the defaults are the author's, below): one of Light and Shade's LUTs is the LUT while it is
  on -- Cinematic, or Natural once it is picked in the game's options or Render It! -- chosen in
  the game's graphics options and in Render It!'s active profile (its LUT row on, saved), and
  chosen again within a quarter of a second when a LUT that is not Light and Shade's is picked there or
  by a theme mix; Theme Mixer keeps the game's choice in its mix. Turned off, it puts back the LUT
  from before Light and Shade chose its own (the game's options and Render It!'s profile, its LUT row as
  it was; remembered across sessions); off, Light and Shade never chooses the LUT. Light and Shade has no LUT
  list of its own: the LUT is chosen where it always was.
- **By the sun's height**: each LUT has three grades -- the day's, the sunset's and the night's,
  measured together from DLSS 5 at every hour, the night's from the night's own frames (the first
  build reused a daylight grade at night: a gray, washed-out night). The day's keeps the shadows'
  tones in order from black (the first build lifted every shadow into one flat, brownish murk); the
  night's and the sunset's keep DLSS 5's dark tones, without their tints --
  blended by the sun's height while it is the LUT and the light is on (night to sunset from 6
  degrees below the horizon to the horizon, sunset to day from 2 to 8 degrees up). The file in the
  game's folder holds the day's, drawn wherever Light and Shade is not.
- Light and Shade Cinematic is read as its grade was measured: Unity's PNG loader applies a PNG's gamma
  note, which made the first build up to 0.4 stops darker in the shadows; Light and Shade now reads the
  pictures' codes as stored.
- "Light and Shade over Render It!" was kept out of the panel until there was something under it; it
  is gone since Light and Shade sets those things itself (below, "In Render It!'s place").

### Glare

- **Glare** (Picture tab, on by default, with **Its strength** 4%): a little of all the light spread
  wide, as an eye or a lens spreads it -- the sun's disc, sunlit glass, lamps and lit windows at
  night, the sky round a skyline give some of theirs to what is round them. No threshold: every
  pixel spreads by the same function (Spencer, Shirley, Zimmerman and Greenberg, "Physically-Based
  Glare Effects for Digital Images", SIGGRAPH 1995), here the progressive down- and up-sampling of
  Call of Duty: Advanced Warfare (Jimenez, SIGGRAPH 2014): six levels from half size, 13 taps down,
  a 3 x 3 tent up, each level 70% the wider one's, so the spread has a long tail. On the scene's
  light, before any tonemapper (a command buffer before the camera's image effects, the last
  there: after the sun's disc), and the picture becomes lerp(picture, glare, strength): every level
  is a normalized blur, so the light is moved, not made. Light and Shade's own while its effects are
  (Render It!'s bloom is the other: "Let Render It! set" its effects and the glare stands aside).
  `tools\test-glare-shader.ps1` (Unity 5.6, an HDR picture through the pyramid as it is built): the
  picture's light kept, the spot keeping 96% of its own and a little back, the light round it
  falling with distance and reaching 100 pixels, strength 0 the picture as it was, a uniform
  picture uniform, alpha untouched.
- Fixed: **black squares** across the picture. One pixel that is no number (a NaN or an infinity,
  from any shader) went down the pyramid, each level spreading it over a wider block, and
  lerp(picture, NaN, strength) is black: squares about a thousand pixels across. Going down, such
  a pixel now gives nothing (the rest is held under the half floats' largest), and a glare that is
  no number leaves the picture as it was. The test now draws a NaN and an infinity into the
  picture: before, 2 bad pixels became 127,584; now none spread, and every other pixel is exactly
  as it is without them.

### The city as a height field

- The screen only knows what it shows: seen from above, a street's walls are edge-on and its
  shade by pixel found 37% of its sky hidden where 75% is; past the shadow distance (1.9 km close
  in) the city had no shadows at all. **The city as a height field**: the game's own data -- the
  terrain as drawn (TerrainManager's final heights) and every building's mesh top (the 17 x 17 grid
  the game measures for each building, BuildingInfoGen.m_heights, placed and turned as the game
  places its mesh) -- rasterised on a worker thread into two maps, 1024 x 2 m round the camera's
  focus (again when it moves a quarter of a map away) and 2048 x 8.4 m over the whole map (again
  when a building changes: a checksum every 5 s); and for the sun, each map's **shadow height**,
  the height below which a point there is in the shadow of what stands toward the sun, swept along
  the sun's way (rays a texel apart, each one's running maximum: one pass, exact for what the map
  holds; again when the sun moves 0.1 degrees). Uploaded as half-float textures; no extra render.
  Three uses:
- **The sky hidden off the screen** (Light tab, under Shade by pixel, on by default): each point's
  horizon all round from the map out to 400 m (8 directions, 10 steps each, turned by the pixel),
  the sky it hides counted as the screen counts it; where it hides more than the screen found, the
  rest is hidden too, in a wall's light (the two are not summed: the one that hides more stands).
  On the light bench, against ray casts out to 400 m: the canyon's street 36.6% -> 69.8% hidden
  (75.5% true), its sides 52% -> 72% (77%); a tower's foot 41.5% (39.0%); roofs and open ground as
  before. The map read texel by texel there (a filtered read ramped a wall's height a texel out
  from it: the foot read 45%).
- **Shadows past their distance** (Light tab, under the contact shadows, on by default): where
  Unity fades the shadow map out (and its collector writes nothing at all: what the mask holds
  there is stale), the city's own shadow from the shadow height, handed over along Unity's own
  fade, at the sun's shadow strength, in Light and Shade's lighting pass (the cookie -- Volumetric
  Weather's cloud shadows -- kept); with no shadow map drawn at all (a camera high over the far
  city: Unity draws none when nothing it would shade is near), everywhere. The light bench, the
  shadow distance cut to 150 m, the light the lighting pass wrote against ray casts toward the sun:
  the tower's, the canyon's and a 3.7 km view's shadows read lit 100% -> 0-1.2%; lit ground read
  shadowed 0-1%, 98.9-99.9% lit on average; inside the shadow distance nothing changed. No
  overhangs (a balcony's or a bridge's shadow), and nothing under a texel and a half tall.
- **Light shafts** (Sky tab, under the distance haze, on by default, with **Their strength**
  100%): the haze in the city's shadow scatters no sunlight. Along each pixel's ray, 16 steps out
  to 4 km, whether the sun reaches each point by the shadow height, weighted by the in-scatter
  its stretch gives; the haze's light loses the sun's share of it (the real sun against it and the
  sky's light from all round: 76% at noon, 65% at 5 degrees) where the sun does not reach -- darker
  haze down a shaded street, shafts through a skyline. Needs some haze (the author's is 0%).
  `tools\test-picture-shader.ps1`: the shader against the CPU's march, the ray all in shadow, none
  of it and its first kilometer (49% of its light sunlit), within 0.03 of the tolerance.
  Fixed: with the haze raised, the shafts' noise crawled over the picture as hundreds of small
  pixels (each pixel's 16 steps of 250 m start at a point turned by the pixel and the frame, left
  to the anti-aliasing to average). Now marched at half size, blurred both ways (9 taps, a
  Gaussian of 2 texels, only over what lies at the same depth, never the sky) and read back by
  depth: the pixel-to-pixel spread about 20 times smaller, the same mean, a quarter of the cost.
  The test's CPU march now averages the half-size texels as the blur does.
- `tools\test-light.ps1`: a turned building rasterised where it stands (its area within a texel's
  rim), a 3 m hut on 8.4 m texels still standing, the swept shadow height against a ray marched
  through the map at 4000 points for three suns (every one told otherwise on a shadow's edge, none
  away from one), a near map taking a tower's shadow from the whole one, the half floats.
  `tools\test-city-height.ps1`: the bench's checks above. The bench (`-City`) casts its scene down
  into the mod's own HeightMap (LightAndShade.dll by reflection) and sweeps its suns with the same code.
  Left out: trees, props, elevated roads' decks.

### One atmosphere: its twilight, and the shade's light

- **Its twilight** (Sky tab, under One atmosphere, on by default): the real sky carries the twilight
  on down to 12 degrees under the horizon (the end of its tables, where the game's sky is night),
  fading out over the last three -- the Earth's shadow rising opposite the sun, the glow sinking
  where it set, the blue hour. The game's own sky is no longer the twilight: its day dome is off
  from 1 degree under (the sky shader's in-scatter, _SkyMultiplier.y), its night -- the moon, the
  stars, its night colors -- showing through from there, whole by 4 degrees under. Before, the
  real sky handed over to the game's yellowish dome by 3 degrees under. The haze, the LUT's
  bypass and the sky below the horizon follow the real sky down; the clouds' light, the
  reflections and the materials keep the day's. **Its brightness at twilight** (100%, up to 1000%):
  the physical twilight is dark beside a bright night -- at the author's night level (1100%) the
  sky's light on the level is already 3.6 stops under the night's at sunset and 10.5 at 6 degrees
  under -- eased in over the first 3 degrees.
- **The shade's light from it** (Sky tab, on by default): the shade's sky light was the daylight
  table's (SPCTRAL2), its shape by direction the CIE clear sky's. It is now the sky as drawn, from
  the same tables: integrated over the hemisphere (648 directions, within 0.2% of 10,368) on the
  level and by direction -- toward the sun's side, along its line, tilted toward it -- per color,
  the aureole (single Mie scattering) left out as before. By day the level light is x1.21-1.28 the
  table's (60/30/15 degrees: 1.28/1.22/1.21); with the author's settings the shade overhead 0.530
  -> 0.662 at 60 degrees, a shaded wall facing the sun's side +38%, one facing away +8%. At dusk and
  twilight the physical light (x5-16 the table's twilight at 0 to -4 degrees) -- though at the
  author's night level the night floor lights the shade from about 15 degrees down, so it shows by
  day. Not Bruneton's irradiance table: within 3% of the drawn sky by day, 10-45% over it from 2 to
  8 degrees under (its precompute's coarse hemisphere). Built on a worker thread when the tables
  are (46 ms in .NET); the sun (by its height, the follow scale) untouched.
- `tools\test-atmosphere.ps1`: the twilight's hand-over (the game's dome never shows: its gain x
  what the real sky lets through = 0 at every height; the weights' ends; without the twilight the
  old opacity exactly); the shade's light keeps the table's sun exactly and is the drawn sky's;
  printed, the level light and the lobes against the table's and the CIE's by height, and the
  twilight sky against the night floor.

### One atmosphere (the sky, first)

- **One atmosphere** (Sky tab, on by default): the real sky was two fitted models -- Hosek-Wilkie's
  color held to the daylight locus, the CIE clear sky's brightness -- neither of which knows the sun
  below the horizon. It is now drawn from physical scattering: Bruneton's precomputed model of the
  clear air (his 2017 reference implementation, BSD 3-clause), ported to Unity 5.6. A round Earth,
  Rayleigh and Mie scattering thinning with height, ozone, the ground's albedo, every order of
  scattering to the fourth, fifteen wavelengths summed through the CIE observer; the aerosol from
  the visibility and the Sky tab's haze as before. Its tables (a 256 x 128 x 32 volume of
  scattering, transmittance, irradiance) are built on the graphics card after a city loads, a
  little each frame (about 0.25 s of GPU on a fast card in all), read back for the CPU, and built
  again when the visibility, the haze or the ground changes; until then, and with the switch off,
  the fitted sky. The sky, the haze's color, the sky below the horizon, the reflections and Real
  Glass's sky light all take it. The sky's light on the level is the model's own (x1.17-1.23 the
  daylight table's by day: the shade's light is unchanged for now).
- **Brightness at the horizon 200% -> 100%** (the default and the author's): the fitted sky's
  horizon was dim (the CIE clear sky: 1.1-3.5x the zenith), and 200% lifted it to about what the
  physics gives by itself (2.7-5x); on the new sky it doubled it. At 100% the new sky by day is
  within -0.12 stops of the author's look on average, the zenith deeper, the glow round the sun
  brighter.
- **Fixed: a purple horizon by day.** A clear sky's lowest degrees take the color of the sunlight
  through the air, and the model's sun lies a little below the daylight locus, toward magenta (y
  -0.005 to -0.008: the sun is near a black body, and the fifteen wavelengths add -0.002; the exact
  integral shows the same, not a table error). Faint by itself, but the Sky tab's "how blue" saturated
  the whole color: at the author's 210% the horizon read lavender, pink toward the sun. By day the
  saturation now goes along the daylight locus only (how blue or warm), the rest of the color as
  the model gives it -- the horizon a pale blue (red 11 codes under green where it was even with it),
  the sky from 3 degrees up within a code or two. From 15 degrees of sun up, fading out by 5: sunset
  and twilight saturated as before (their pinks and purples are the light's own). The fitted sky
  was held to the locus all along. `tools\test-atmosphere.ps1`: by day (sun 20-51 degrees) the
  horizon no further toward magenta than the model, with the sun at 0-4 degrees the colors as
  before; the editor test now imports its test shader afresh (it kept an old RealSky.cginc).
- The light bench's engine probe (Unity 5.6, the game's UnityEngine 5.6.7 has the same calls): 3D
  float targets drawn slice by slice, several at once, additive blending into them and filtered
  reads at shader target 3.5 are exact; ReadPixels on a slice reads nothing (a copy pass reads it).
  `tools\test-atmosphere.ps1` replays the mod's own plan in the editor: the transmittance table =
  the CPU's integral within 5e-4, the first order of scattering = the CPU's within 0.73% (the same
  table read), the irradiance table = the sky integrated over the hemisphere within 3.2%, the sky
  shader with the author's look = the CPU's within 0.17% in 46 directions; printed, the twilight's
  fall (the zenith x0.15 at 3 degrees under the horizon, x0.004 at 6) and its colors (the
  anti-sun side warm at 1-2 degrees under, blue from 3: the Earth's shadow rising).

### Sharpening

- **Sharpening** (Picture tab, on by default, with **Its strength** 63% -- AMD's default): Light and
  Shade's temporal anti-aliasing blends 99% of each pixel from its history, which softens fine
  detail (the author's Render It! profile had its own sharpening at 0). Its picture now goes
  through AMD's contrast adaptive sharpening (FidelityFX CAS, ported from `ffx_cas.h`): a negative
  lobe on the four neighbors, as strong as the local contrast leaves room for before 0 or 1, so
  flat areas and fine texture sharpen and hard edges against black or white do not ring. The
  history is never sharpened (CAS's ring would build up in it); only the picture on its way out.
  The strength is a share of CAS's strongest lobe (-1/5): AMD's default (-1/8) is 63%. Values over
  1 are left as they are. `tools\test-taa-shader.ps1`: the pass = CAS's formula worked on the CPU
  within 2e-7 at AMD's default and strongest lobes, alpha kept, values over 1 untouched, the rest
  within 0..1; with the anti-aliasing running, the sharpened picture = CAS on the unsharpened one
  within 2.4e-4 (the history as it was).

### The bounce's real color; no halos round trees

- **Its real color** (Light tab, under Shade by pixel, on by default): the light the shade by
  pixel takes from the surfaces round a point was a guess -- one albedo for every wall, one for
  the ground, times the light where they stand -- since the engine's light pass knows no colors.
  Now the picture each frame finishes with (the real albedos, the game's reflections and lit
  windows, the shade by pixel's own change) is kept at half size with its depth, and the next
  frame finds each surface there again through the last frame's camera and takes its light; where
  the last frame did not see it (off its screen, something else at that depth) the guess stands.
  Fed back, the light bounces on: each bounce times an albedo, it settles in a few frames. The
  light bench (`tools\test-bounce.ps1`, the walls and ground in the guessed albedos, then a
  brick-red row): the first frame reads as the guess within 0.14% of the light, the further
  bounces settle by the third frame and stay within half the first bounce's change, a last frame
  taken 15 m to the side reads within 0.7%, and the red row puts its red into the street as its
  light and albedo say (the change's red, green and blue within 4% of the physics).
- **Fixed: the city turning black with Its real color on.** One pixel of the picture that was no
  number (a NaN or an infinity, from any shader) was kept in the history, came back the next frame
  in the light of every point whose gather met it, and spread frame after frame until the screen
  was black (on the light bench, 200 such pixels became 526,000 in six frames). The history now
  keeps only numbers -- and only where the four pixels it copies are one surface, so an edge no
  longer mixes a surface with what lies behind it -- and the gather changes nothing where it read
  no number. The same 200 pixels now stay 200 (`tools\test-bounce.ps1`).
- **No dark halo round a tree**: the shade by pixel took whatever the screen shows in front of a
  point as solid all the way back, so the ground seen past a tree lost the sky behind the tree
  too -- on the light bench 63, 85 and 37% of its sky 10, 20 and 35 m behind a tree where the tree
  really hides 3.6, 0.6 and 0.1%. Each slice of the gather is now cut into 32 sectors (a
  visibility bitmask), each surface covering them only as deep as it is: the game's trees write 0
  into the normals buffer's alpha (its grass and wires their coverage; everything else 1), so
  those are taken 5 m deep, and everything else stays solid -- a roof seen over a street still
  hides the wall under it. Behind the tree now 5.3, 0.6 and 0.6%; every building probe reads as
  before (`tools\test-shade-halo.ps1`).

### Contact shadows

- **Contact shadows** (Light tab, under Light and Shade's sun pass, on by default, with **Their
  length** 100%): the sun's shadow map is a texel or more coarse -- centimeters close in, meters
  zoomed out -- and the sun pass lifts each surface the sun grazes three texels off itself (no
  acne), so a prop, a balcony, a cornice, a car or a curb lost its shadow where it touches the
  ground or the wall, and zoomed out whole houses did. Light and Shade's shadow collector now also walks
  a short ray from each surface toward the sun through the depth buffer: anything standing in its
  way (in front of the ray, within a thickness of 0.5% of its distance, above the surface's own
  plane, so no flat surface shades itself) shades it, the first such caster decides, and the shadow
  fades out over the ray's last half. The ray is 8% of the picture's height long wherever it starts
  (1.5 m seen from 35 m, 13 m from 300 m: it scales with the zoom), in 24 steps dense near the
  surface, its start turned by pixel and frame for the anti-aliasing to average; the shadow's
  strength is applied after, as ever. The light bench checks it against ray casts toward the sun's
  disc in game-like views of a yard of small casters, the tower and the canyon at nine sun heights
  (`tools\test-contact-shadows.ps1`): of the shadows cast from within 1 m, 3 to 12% read lit in the
  views from 270-365 m (47 to 88% before), 9.5% from 35 m (40%); from 1 to 4 m 2 to 11% (12 to
  53%); zoomed out (1.35 km, 9.5 km of shadows) a third of those from 1-4 m before, a tenth after;
  the tower's and the canyon's shadows as they were, and no new shadow on lit ground. What it
  cannot give back: the far end of a low sun's long shadow, which the lift cuts (a 1 m wall's at 6
  degrees ends ~3 m short close in) -- the ray would have to be as long as the shadow.

### Real materials

- **Real materials** (Light tab, on by default, with **Their roughness** 100%, **Its strength**
  45% -- the author's after the first run; built at 70% and 100% -- and **Glints off the sun**
  0%): every real surface reflects a little of what is round it --
  paint, plaster, brick, concrete, asphalt and leaves are dielectrics, 4% at normal incidence
  before roughness, rising toward grazing -- where the game's matte surfaces reflect nothing at
  all (its final pass has no term for them that is not times the albedo; read off its building
  shader's disassembly). Light and Shade draws that layer after the game's final pass, over everything
  its shaders light: the real sky's reflection (Light and Shade's reflection cube, at the mip for the
  roughness), where the shade by pixel finds the sky hidden the city's walls in its place, the
  diffuse giving up what the layer reflects. GGX with the height-correlated Smith visibility and
  Schlick's Fresnel; the sky's share integrated for this very lobe (the common analytic fit gives
  half of it at grazing). One roughness for every surface: no CS1 asset carries its own; the
  game's own reflection and highlight stay on its shiny materials. In the author's street-level
  views, by day: walls -0.03 to +0.2 stops, dark ground and roofs +0.1 to +0.4 seen across or
  away from the sun, up to +1 seen low toward a low sun. The sun's own highlight is the glints
  slider: GGX puts 2.6 to 5.5 stops on sunlit ground seen low toward a low sun, where DLSS 5 makes
  that ground darker. The layer fades out with the real sky through the twilight: at night the
  cube holds the night's light as the shade has it, a look, and the night is as it was. The sun's
  shadow comes from Unity's own shadow mask, copied as it is collected, without the share a shadow
  strength under 1 lets in. `tools\test-material-shader.ps1` checks the shader against the CPU
  model point by point in Unity 5.6 (exactly), what it reads after the final pass (the position,
  the normal, the sky, the shadow) against the scene, and the two halves of the lobe against each
  other.
- **No seam at Real Glass's panes**: Real Glass copies the picture at the same moment, right after
  the final pass, for what each pane shows behind it, and the layer -- added again after that copy
  each time it came back (a toggle, an info view, the night) -- was missing from it: the glass
  showed the wall without the layer beside the wall with it, a seam that flickered along the panes'
  edges with the anti-aliasing's jitter. The layer now keeps itself first after the final pass, so
  whatever copies the picture there finds it in; the test checks a copy taken there against the
  picture.

### In Render It!'s place (plug and play)

- **The defaults are the author's look**: a new install (or Reset all settings) gets the author's
  own settings, not the real light's 100% -- the light in the shade 175%, light off the ground
  40%, buildings round the streets 200%, visibility 100 km, light at night 1100%; the sky 160%
  blue, +5 degrees deeper, 85% bright, no haze in it, the horizon 75% blue and 200% bright, the sky
  carrying on past the map with a 0.25 km edge fade; no distance haze; the tone 70% with its color
  at 50%; real materials at roughness 100% and 45%; Use Light and Shade LUT off. The keys, the logging,
  the panel's place and the camera's zoom stay everyone's own; the rows held off in this version
  are left as they were.

- Everything Render It! would set is **Light and Shade's own by default**, with Render It! installed or
  not, at the look Light and Shade was tuned under (the author's Render It! profile, read off its code):
  the sun's, the moon's and the exposure's strength and the light's colors through the day (into
  the game's own inputs before it lights each frame), the shadows (soft, Very High, stable fit, the
  sun's strength 80% and its bias 0, the moon's strength 94%), the fog rows (the day/night fog on,
  the classic fog off), the textures' sharpness (anisotropic level and mip bias by category), and
  the anti-aliasing. Render It!'s own ambient occlusion, bloom and color grading and the game's
  bloom are stood down (the shade by pixel is the AO, Light and Shade's picture the grade). Everything
  found is given back with Light and Shade off; a value someone else writes meanwhile (a Render It!
  profile, Theme Mixer, the game's options) is kept as theirs.
- **Light and Shade's anti-aliasing**: temporal, Unity's Post-processing Stack v1's (MIT) as Render It!
  draws it -- jitter 1, blending 0.99, no sharpening -- after the picture and the distance haze
  (Render It!'s drew before the haze, whose edge against the sky then flickered), before the tone;
  the game's SMAA held off under it.
- **Let Render It! set** (Light tab, all off by default, only with Render It! installed): its sun,
  moon and colors / its shadows / its fog / its texture sharpness / its anti-aliasing / its
  effects -- each hands one group back to Render It!'s profile. A LUT of your own stays "Keep my
  LUT" (Picture tab).
- **Snow**: on a winter map the ground's light is snow's (albedo 0.8 where the slider's is less):
  the shade from below and the reflections' city half were too dark there.
- Fixed: after switching Render It!'s profile away and back, the sky went white. Light and Shade's
  picture keeps the game's own tonemapper on the sky, and read whether that tonemapper was on when
  it took its place; Render It!'s profile had switched it off. The sky now always gets the game's
  tonemapper, and the tonemapper (and the LUT, unless kept) is held every frame, not every quarter
  second -- Render It! switches them on an info-view change too.

### The DLSS 5 comparison

- **Ctrl+F10** in a city, with ReShade and the DLSS 5 Feeder running: the same frame without and
  with ReShade's effects (DLSS 5 among them) through the day (see the sun's heights below), twice each, into
  `RealLight capture` next to the log. The simulation is paused, the game's free camera hides the
  interface and the clock moves; the pause, the camera and the hour are given back after.
  Ctrl+F10 again stops it, and so does another window coming to the front. It needs
  `SaveBeforeShot=1` under `[SCREENSHOT]` in ReShade.ini.
- `tools\dlss5-look.ps1` measures the captures: how much of DLSS 5's change one color grade
  reproduces (fitted on that frame, on the hours either side, on the other views, on the whole day),
  how much local contrast adds, and where the rest lies.
- The capture also saves a surface picture for the first shot of each hour: the normals and the
  distance, at a quarter of the screen's size. The sun's direction goes into `capture.tsv`.
- **The capture stops at the sun's heights**, not the clock's: 8, 5, 3 and 1.5 degrees below the
  horizon, then 0, 1, 2, 3, 4.5, 6, 8, 10, 13, 17 and 25 above, rising and setting, and noon -- dense
  where sunrise and sunset change fastest. The hours come from the game's own sun (its clock and
  the map's latitude); the drawn sun is read back and the hour corrected if another mod moves it;
  a height the sun never reaches on the map is left out. About five minutes a capture.
- **Ctrl+Shift+F10** puts the camera back at an earlier capture's view, the newest first, again
  for the next one: each capture now writes its camera (where it looks, its angle and distance,
  the field of view and zoom) into `capture.tsv`. The next Ctrl+F10 from there replays it, checks
  that the camera stands where it stood and notes the capture it replays.
- **The light bench** (`tools\bench.ps1`, for development): the game's way of lighting a city
  rebuilt in the Unity 5.6 editor -- legacy deferred lighting and the lighting of the game's
  building shader, read off its compiled programs -- lit at the capture's sun heights by the game's
  own daylight (ported from the game's code, with Render It!'s profile), by Light and Shade as it is,
  and by Light and Shade's sun as well; the light on walls by facing, roofs, ground and a street canyon,
  in numbers, about five seconds a run. `tools\test-game-light.ps1` checks the ported daylight
  against the game's own log (the sun within 1% at every stop). `tools\shaderdump.ps1` now prints
  each program's keywords and its parameters' original names.
- **DLSS 5's targets** (`tools\dlss5-targets.ps1`): from a DLSS 5 capture (and its twin without the
  LUT, when there is one), the light DLSS 5's picture implies for walls by their facing from the
  sun, for roofs and ground, lit or in a shadow, at every stop -- each frame read back through the
  game's tonemapper and LUT, lit or shaded told apart by the same pixel under the sun from the
  other side -- and how far the bench's lights are from it, in stops and on screen. The bench can
  now run at a capture's own hours (`-Capture`).
- **DLSS 5's tone curve apart from its light**: most of DLSS 5's change is its own tone curve --
  dark tones lifted (screen code 20 to 30-40), midtones left alone, bright ones rolled off (219 to
  195-209) -- the same for every surface, whatever the light. `tools\dlss5-targets.ps1` now fits
  that curve over a whole capture and gives the light's own target without it. What is left for
  the light: by day little (within about a third of a stop); at a low sun, the sunlit side about
  twice too bright. The bench's fourth light, **proposed** (Light and Shade's sun on the game's noon
  scale, never under half the game's), meets the light's targets best on all three captures.
  DLSS 5's whites are now taken as at least their threshold, not dropped.
- **DLSS 5's color, as light**: the game's tonemapper keeps a pixel's color ratios, so with Lush
  undone (checked on a plain twin: within a hundredth of a stop) DLSS 5's change of color reads as
  a change of the light's color. Split like the light: a grade (warmer dark tones, cooler bright
  ones) and the light's own color. The sun's color it asks for is Light and Shade's physical sun's from
  noon down to about 10 degrees, held there below -- not Render It!'s, warmer at every height, nor
  the physical one's deep orange at the horizon. The bench's fifth light, **color** (the proposed
  sun with that color), meets DLSS 5's colors best (`-RenderItProfile` picks the captures'
  Render It! profile).
- **Sun by its height** (Light tab, on by default): Render It!'s sun on the real sun's curve
  through the day and in the real sun's color -- the bench's fifth light, drawn by the same code.
  Its noon stays Render It!'s (its sun intensity and exposure); from there it fades as the real
  sun does, a little by 25 degrees (to 89%) and to half by 10, never under **Sun at a low height**
  (50% of Render It!'s by default). Its color is the real sun's down to 10 degrees, held at that
  color below (no deep orange at the horizon); a little cooler than Render It!'s at noon, far less
  orange at a low sun. The light in the shade still follows Render It!'s own sun, as before.
- **Light and Shade's sun pass** (Light tab, on by default): the first of the engine's own passes in
  Unity's place -- the lighting pass (every light onto the city) and the shadow collector (the
  sun's shadow map into the picture), made from Unity's built-in shaders (MIT) and put in with
  `GraphicsSettings.SetCustomShader`. No more shadow acne: the game's buildings cast with Unity's
  depth bias x5 and no normal offset, and Render It! sets the sun's bias (0 in 'REAL Light'), so
  Unity's collector striped open roofs and the ground under a low sun (13-25% of the sun lost
  below 8 degrees) and sun-facing walls all day (5-19%). Each surface is now compared along its
  own plane where the sun faces it and lifted three shadow-map texels off itself where the sun
  grazes it: every open surface gets all its sun, every shadow is as deep as its strength, and no
  shadow edge moves. The normals' 8-bit offset is taken off too: a flat roof under a 1-degree sun
  got 77% of its light, the morning and the evening differently. Off, Unity's own passes are back.
  `tools\test-light-passes.ps1` checks it on the bench (switched off it draws Unity's, cell for
  cell); the bench takes `-Passes builtin|copy|real` and now casts as the game's buildings do,
  with the sun's bias as Render It! leaves it, the game's shadow distance (2 km) and the shadow
  map the game's full screen gets (Unity had sized it from the bench's 16-pixel probes). At the
  game's distances Unity's passes lose 10-13% of the sun on sun-facing walls all day; these none.
- **Shade by direction** (Light tab, on by default): the shade as an ambient probe
  (`RenderSettings.ambientProbe`) in place of the trilight's three colors, which gave every wall
  in the shade the same light whichever way it faced. Roofs, ground and the walls' average keep
  the shade as it was; walls facing away from the sun get the sunlit walls across the street (lit
  over the share the street's own shade leaves them at the sun's height), walls facing it and
  along the street less, and the sky's brightness by direction without its bright patch round the
  sun (shaded with the sun, as EnergyPlus treats it). In streets as wide as their buildings are
  tall a shaded wall facing away gets +3% at 2 degrees, +9% at 10, +17% at 25, +27% at noon; DLSS 5's downtown capture asked
  for about the same by day. `tools\test-shade-probe.ps1` checks it on the bench (with no
  direction it draws the trilight cell for cell; the engine matches the probe's polynomial within
  0.05% on every wall facing); the bench takes `-Shade trilight|probe0|probe`.
- **Shade by pixel** (Light tab, on by default, with **Its strength**, 100%): dark corners and one
  bounce, per pixel. Before the game's final pass, what the surfaces within 50 m of each point
  hide of its sky is taken away and their own light given in its place -- the sun where it lands
  on them and their ambient, times a wall's or the ground's albedo (horizon-based, after GTAO;
  the bounce as horizon-based indirect lighting). It goes into the light buffer the game's
  surface shaders all finish with, so roads, terrain, trees, props, vehicles and buildings take
  it alike; water and glass keep the probe. It starts from the open land's light: the screen's
  own buildings hide the sky in place of "Buildings round the streets" (which still sets the
  probe for what is drawn without the light buffer). On the bench, against the probe alone: a
  canyon street's shaded back wall (streets half as wide as their buildings are tall) -36 to
  -61%, the street beside it -11 to -42%, the ground at a tower's shaded foot -8 to -32%, the
  ground at its sunlit foot +55% at a 2-degree sun (the wall's warm bounce), open roofs and ground
  +4 to +22% (the full open sky). `tools\test-shade-pixel.ps1` checks it on the bench from
  game-like views (the world position rebuilt within 0.5 m, strength 0 leaves the light buffer
  as it was, nothing below zero, open surfaces take only the open land's step); the bench takes
  `-Indirect off|on|debug`. At night (the moon on the bench) it darkens a canyon street by about
  a third and its deep walls by half; the game's street and window lights are deferred light
  volumes drawn into the same light buffer (at AfterLighting, IL), so their light is thrown back
  too.
- **The distance haze is back** (Sky tab, on by default; it was held off since the first version's
  scope): the far city fades into the horizon sky's color in place of the game's daytime fog,
  now **by color** -- the clean air at the game's own wavelengths (5.7 times as much blue as red)
  and the haze by Angstrom's law, the scene multiplied by what each color lets through and the
  sky's light added, so the distance turns blue as the sky in front of it fills in (DLSS 5's day
  frames asked for a bluer, darker far than the game's fog band). Green lets through within 1% of
  the old single share.
- **Sky at sunrise and sunset** (Sky tab, on by default): Light and Shade's sky stays in full down to the
  horizon -- from 6 degrees down the game's yellow dome used to show through it -- and fades into the
  game's night sky over the first 3 degrees under it, dimming with the daylight model's twilight,
  its glow round the sun sinking with it; the sun's disc sets with the sun. The night from 3 degrees
  under is the game's as before.
- **The distance haze takes the sky's color without the Sky tab's look** (its saturation, hue and
  horizon brightness are for a sky the color LUT leaves alone; the haze lies over the city and is
  graded with it): with a sky twice as bright at the horizon and 160% blue, the haze's light is
  about half what the first build added and a little less blue. `tools\test-picture-shader.ps1`
  checks the haze by color again (it set neither of the color terms and drew only the first of
  the two passes) and with a look far from neutral, which must not reach the haze.
- **Tone by the sun** (a Picture tab, on by default, with **Its strength** and **Its color**,
  100%): DLSS 5's tone on the finished picture, the last of the camera's image effects, after the
  game's tonemapper and the color LUT. `tools\dlss5-targets.ps1` splits DLSS 5's change of a
  capture into a tone by the level it was given and a change of the light; fitted stop by stop on
  the three captures, the dark tones' lift followed the sun's height (about 0.3 stops of light per
  stop below the midtones up to 2 degrees, half that by 6, none from 13 up), closer than it
  followed the frame's own brightness. Drawn as two contrasts in screen stops round code 130 (the
  split's pin), the dark tones' and the bright ones': 0.92 and 0.86 by day (41 -> 45, 242 -> ~222;
  the reference capture's 45.5 and 228), 0.45 and 0.65 with a low sun (7 -> 45, 41 -> 79, 242 ->
  195; measured 40, 84, 207), between by the sun's height, the change held below code 7 so the
  darkest tones run to black in a straight line; with DLSS 5's grade, warmer dark tones (code 27:
  red +0.2, blue -0.4 stops) and cooler bright ones (blue +0.15, red -0.15), a gray keeping its
  luminance. Nothing at night (6 degrees down): Light and Shade's night is liked as it is.
  `tools\test-light.ps1` checks the curve against the measured codes (within 6 by day, 12 with a
  low sun), that code 130 stays, that no tone turns over, and that night and 0% change nothing;
  `tools\test-tone-shader.ps1` checks the shader against the CPU model (exact) and through an
  image effect added last into an 8-bit picture (within half a code).
- **The distance haze is drawn on the picture as shown**, after the color LUT: each pixel fades
  toward the sky as the game's tonemapper shows it (the sky skips the LUT), each color by what the
  air lets through -- Koschmieder's law is one of apparent luminance. Added in the scene before the
  LUT, the haze's light was lifted by the LUT's S-curve out of its crushed shadows into its steep
  middle: measured on two screenshots, the far city's darkest tones were the haze's light alone
  (from black to code 135, cyan), a third of the near city's, and a fully hidden building would have
  come out whiter than the sky behind it. Its color is the sky's as drawn again, the Sky tab's look
  and all. The camera's tonemapper settings are read live; `tools\test-picture-shader.ps1` draws it
  as an image effect over lit boxes (straight ahead and off center) and the ground seen from above.
- **Haze in the distance takes the clean air too**: 0% is no haze at all, 100% what the visibility
  gives (at 0% the clean air alone still took 12% of the picture at 10 km).
- **Tone by the sun keeps the day's curve down to the horizon**, fading out over the twilight as
  before: DLSS 5's own lift with a low sun made sunrise and sunset "too flat ... like the vanilla
  LUT".
- **Fixed: the picture kind of blue-ish -- Tone by the sun's grade refitted.** The white walls on a
  screenshot of the author's showed blue 20-28 codes over red; with the tone undone they were
  neutral (241/241/241), the sunlit ones warm: the grade's "cooler bright ones" put blue on every
  white (a sunlit 255/253/248 -> 223/233/237). Measured pixel by pixel on DLSS 5's own frames, a
  neutral white stays neutral, a warm one keeps three quarters of its warmth, a bluish one four
  fifths of its blue: the grade fitted by level alone had read DLSS 5 pulling Lush's many warm
  whites toward neutral as a shift to blue. The grade is now, by level, what a gray becomes and how
  much of a color's own tint is kept (`tools\dlss5-grade.ps1`: four captures by day, every tint
  weighing the same): the dark tones warmer and paler, the midtones and whites near neutral with
  80% and 72% of their tint, every pixel at the tone's luminance as before. On the same pixels the
  new grade meets DLSS 5 within 2-4 codes of blue over red on neutral, warm and bluish whites (it
  was 9-32 off); the author's walls come out 220/222/222 and 225/225/220 (the sunlit top). What a
  picture-wide grade cannot do: downtown's bluish shade loses half its blue under DLSS 5, the
  hills' and water's teal darks keep it -- the grade sits between. `tools\test-light.ps1` (a white
  within 3 codes of white, colors at the tone's luminance, 79-80% of a bright tint kept) and
  `tools\test-tone-shader.ps1` (the shader = the CPU, exact) pass.
- **Reflections show the real sky** (Sky tab, on by default, with **Their brightness**, 100%): the
  game's shiny surfaces -- buildings and their far groups, props, vehicles, citizens, wet roads and
  ground, the map's water where Real Glass does not hold it -- reflected one fixed picture, the map
  theme's cubemap, set once when the city loads: for the Sunny theme a pale, hazy noon, at sunset
  and at night too (the game lights a reflection by its surface's light and adds it once more
  unlit, so by night the noon picture shows). Now they reflect Light and Shade's sky as its model gives
  it (without the Sky tab's look, as the haze), under the cloud, into the sky the shade's light
  comes from as it fades, and below the horizon the city: the walls across a street lit as the
  light draws them, fading into the horizon's sky. Divided by one plus the shade on a wall, so a
  wall in the shade reflects the sky's own light times the game's reflectance. With nothing fitted
  it lands on the theme's brightness by day (the whole cube 0.38-0.50 against 0.34 under the
  author's settings); at sunset the city below dims and the horizon round the sun turns orange; at
  night the city below goes dark. A 128 px cube re-drawn four times a second, put in the theme's
  cubemap's place only while the main camera draws: other cameras, and Real Glass, which reads the
  global, see the theme's (or Cubemap Replacer's) as before. `tools\test-light.ps1` checks the
  model and its brightness against the theme's cube (decoded from the game's files);
  `tools\test-reflection-shader.ps1` checks 1536 texels of the shader's cube against it (within
  0.1%) in four skies, and that a cube set in the camera's pre-cull is what that camera draws with
  and no other.
- **Light and Shade's picture** (Picture tab, on by default, with **Keep my LUT**, off): the look the
  author had only with the Relight2 Lush LUT, with no LUT -- the mod may go to the Workshop, where
  nobody can be expected to have it. In the game's tonemapper's place (the first picture's takeover,
  back): a channel mixer, a filmic curve of Hable's form with Light and Shade's numbers (no clipping:
  its white is at infinity) on the brightness and half of it per channel, the saturation and a tint
  by level. Fitted by `tools\picture-bench.ps1`, which turns three plain captures (4.25 million
  pixels, 59 sun heights) back into the scene's light and works out the picture they had through
  the game's tonemapper, Lush (the author's local copy, read, never shipped) and the tone by the
  sun: within 5.6 / 4.5 / 3.1 screen codes by day / at dusk / at night, where the game's camera
  without a LUT is 32-35 off. Still different: blue midtones (water, the far haze) bluer than
  Lush bleached them, midtone greens a little brighter, saturated reds. The sky, and the map's edge
  fading into it, keep the game's camera as they kept off the LUT (one weight, now shared:
  `LutBypass.cginc`). The color LUT is off under it; **Use Light and Shade LUT** stands aside then.
  The exposure stays as the captures had it (Render It!'s), the first picture's sliders held.
  `tools\test-picture-shader.ps1` checks the shader against `Picture.cs` (exactly, ten colors)
  and, in a camera, that the sky keeps the game's tonemapper and a box takes the picture;
  `tools\test-light.ps1` its grays against Lush's within 7 codes.
- **The light bench has the moon**: the game's, from the anti-sun (DayNightProperties.UpdateMoon,
  IL), Render It!'s intensity and moon shadow strength; the engine check adds moon x N.L.
- **Shadows follow the sun** (Light tab, on by default): the sun's shadow strength is Render It!'s
  from 45 degrees up, then lightens smoothly as the sun goes down, to **Shadows at a low sun** (70%
  of it) from 10 degrees down. A change to Render It!'s row is picked up as it happens, and Render
  It!'s value goes back on the light when the switch is off. DLSS 5 leaves 0.65 alone at noon and
  lightens it to about 0.45-0.5 at 07:00.

### After the sixth run (the shade and the sky, next to Render It!)

- **Light and Shade does two things now**: the light in the shade and the sky. The sun, the distance
  haze, the picture with its exposure, and the shadows are held off -- built and kept, their rows out
  of the panel (the Picture tab with them), their values kept in `LightAndShade.xml` under a section of
  their own -- and Render It! draws them.
- **The shade follows the game's sun**: its light (and the sky's) is scaled to the sun Render It!
  draws, so a sunlit wall keeps the real ratio to one in shade whatever Render It!'s sun, exposure
  or Rayleigh scattering do. With the author's profile (a sun 1.7 times the real one) the shade and
  the sky come up by that much. The scale is taken while the sun stands 10 degrees or higher and
  held below.
- **A bluer sky**: twice the real sky's color by default (the author's own setting), up to 400% --
  the zenith reaches the screen's bluest at about 300%, the horizon after it. The pale band the
  game's fog paints over the bottom of the sky fades out by day under the sky (before, only under
  the distance haze).
- The night's row is now "Light at night": the night sky's light in the shade (the moon is Render
  It!'s).
- **More control over the sky's color** (neutral until moved; the light is not touched):
  - **Shade of blue**: the sky's hue turned at the same brightness, + toward ultramarine, - toward
    turquoise (up to 30 degrees). A deep ultramarine also needs a darker sky (Sky brightness): at
    full brightness it can only be a light periwinkle on a screen.
  - **Blue at the horizon** and **Brightness at the horizon**: the bottom of the sky against the
    rest, fading out by 30 degrees up -- a bluer or a darker band above the city.
- **The color LUT stays off the sky** ("Keep the LUT off the sky", on by default): whichever LUT is
  on -- the map's, the game options', or the one Render It! picks -- it colors the city and not
  Light and Shade's sky. The game's own LUT effect draws with a copy of its shader that passes the sky's
  pixels through; at twilight and night the game's own sky takes the LUT as before.

### After the fifth run (the light of a sunny photograph)

- **Color as a camera renders it**: the picture's color is 125% by default (hue kept, never off
  the screen's colors) -- the author's reference photograph averages three times the game's
  saturation.
- **The sky at its true brightness again** by default (100%; the 50% tried before is still a
  setting away): a bright sky over a sunlit scene is pale, as in the photograph; lower it for a
  deeper blue.

### After the fourth run (sunny, not blue)

- **The camera's white is 6500 K** (D65, UE5's default and the sRGB white) instead of the model's
  own daylight (5590 K): the sun now reads warm, the shade a little cool instead of blue, the
  distant haze gray-blue.
- **The sky is drawn a stop under its true light** by default (Sky brightness 50%), as the eye
  adapts to a big bright sky and as photographers hold it with a graduated filter: at 100% it was as
  bright as the city, so the camera could only show it pastel. The far air follows it, so distant
  hills stay darker than the sky behind them. The light in the shade is not touched.

### After the third run (a blue sky, a brighter picture)

- **The sky is blue to the horizon**: its color now comes from the Hosek-Wilkie sky model (the
  first model's color went violet to pink in the last few degrees) and its brightness from the CIE
  standard clear sky (Hosek-Wilkie's own lit the horizon to 3-4x the zenith, which the camera
  turned white). Its color is held to the colors real daylight has, so no green band toward a
  low sun either.
- **How blue the sky is** keeps the sky's hue at any setting: at 200% it no longer clips to
  electric cyan.
- **The picture keeps colors**: the film curve now works on the brightness, so bright blues stay
  blue instead of fading to white or turning cyan. Grays are exactly as before.
- **Brighter**: half a stop over the Relight-matched curve, and an eye that opens as the light
  falls (a low sun, an overcast sky, the dusk; up to 3.5 stops by night, as before).
- The distance haze takes the sky's color from 2 degrees up (bluer gray, no cyan).

### After the second run (the picture, the air, the shadows)

- **The picture is Light and Shade's**: a film curve (ACES) in the game's tonemapper's place, the color
  LUT off. The game's tonemapper turns black into gray; with Relight2 Average on top, the
  pair is matched by this curve at 123% contrast (calculated from the LUT's own texture), without
  the LUT's bleached sky. Exposure, contrast, color, warmth and tint (Render It!'s numbers), and a
  switch to keep the map's LUT. The eye opens up by night.
- **Haze in the distance**: by day the far city fades into the horizon sky as real air makes it
  fade, thinner from high up; the game's daytime fog and the pale band it painted over the bottom
  of the sky are faded out meanwhile.
- **Shadows** as Render It! sets them: soft, Very High, steady, at full strength.
- **A clearer sky by default**: visibility 60 km (was 30), the deep blue of a clear day. The shade
  keeps its color.
- The exposure moves to the Picture tab: it now works on the camera, not the light (on the light
  again when the picture is the game's).

### After the first run

- **A real sky by day** (Preetham's daylight model, drawn over the game's): blue down to the last
  few degrees, as bright as the light it sheds; the game's own sky at sunset and night.
- **Clouds gray the light**: Volumetric Weather's cover (or the game's weather) makes the shade
  brighter and more neutral, as broken cloud does.
- **Buildings round the streets**: walls in shade see less sky and more walls, which throw back
  warm-gray light.
- "Haze in the sky" now scales the real sky's haze; it is stored under a new name, so an older
  setting of it is dropped.

### New

- **The sun** from the real air by its height: its color and strength (a clear-sky spectral
  model), scaled so that a 60-degree sun is the game's usual noon sun.
- **The light in the shade** from the real sky and the sunlit ground, for surfaces facing up,
  sideways and down, written past the way Unity mixes the game's three ambient colors.
- **The sky** with real air: the game's own sky shader, its sunset formula only at sunset, with
  its own blue, brightness and haze.
- **One slider, one thing**: exposure (all of it), the sun, the shade, the ground's bounce, the
  visibility, the night; the sky's blue, brightness and haze. A switch for each of the sun, the
  shade and the sky hands it back to the game.
- **Priority over Render It! and Theme Mixer** without touching them: the finished light is
  written after the game's, every frame.
- **Shift+F10** turns Light and Shade on and off, to compare with the game's own light.
- The in-game panel (F10), `LightAndShade.xml` (editable while the game runs), Unified UI or a button of
  its own, English texts ready for translation.
