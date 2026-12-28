# Third-Party Notices

Light and Shade's source is under the MIT license (the repository's `LICENSE`), copyright the author,
EXCEPT what is described under "Shaders standing in for the game's own" below: that is neither
MIT-licensed nor Light and Shade's copyright. The third-party components it includes stay under their
own licenses, reproduced below as those licenses require.

| Component | Used for | License |
| --- | --- | --- |
| [`UnifiedUILib.dll`](https://github.com/kianzarrin/UnifiedUI) (kianzarrin), shipped beside `LightAndShade.dll` | The mod's button in Unified UI | MIT |
| [`CitiesHarmony.API.dll`](https://github.com/boformer/CitiesHarmony) (boformer), shipped beside `LightAndShade.dll` | Finding the Harmony mod, or asking the player to install it | MIT |
| Unity's built-in shaders `Hidden/Internal-PrePassLighting` and `Hidden/Internal-ScreenSpaceShadows` (Unity 5.6.7f1), adapted | The lighting pass and the shadow collector | MIT |
| Unity's [Post-processing Stack v1](https://github.com/Unity-Technologies/PostProcessing/tree/v1) temporal anti-aliasing, adapted | The anti-aliasing | MIT |
| Playdead's [temporal](https://github.com/playdeadgames/temporal), adapted (through the Post-processing Stack) | The anti-aliasing's solver | MIT |
| AMD [FidelityFX CAS](https://github.com/GPUOpen-Effects/FidelityFX-CAS) 1.20190610, ported | The sharpening | MIT |
| Jimenez, Echevarria, Sousa & Gutierrez's [SMAA](https://github.com/iryoku/smaa) 2.8 (`SMAA.fxh` as copied in ReShade's [SweetFX](https://github.com/CeeJayDK/SweetFX), and its `AreaTex` / `SearchTex` lookup textures), included unchanged | "SMAA + Temporal": SMAA 1x before the anti-aliasing's solver | MIT |
| AMD [FidelityFX Super Resolution 3.1](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK)'s upscaler, by way of Nico de Poel's [FSR3Unity](https://github.com/ndepoel/FSR3Unity), adapted | "SMAA + FSR 3.1" | MIT |
| David Hoskins' [Hash without Sine](https://www.shadertoy.com/view/4djSRW) (`hash33`, its MIT revision), ported | The street lamps' shadow noise | MIT |
| Eric Bruneton's [precomputed atmospheric scattering](https://github.com/ebruneton/precomputed_atmospheric_scattering), ported | The atmosphere | BSD 3-clause |
| The Hosek-Wilkie sky model 1.4a's RGB data (`ArHosekSkyModelData_RGB.h`, as distributed with [pbrt-v4](https://github.com/mmp/pbrt-v4/tree/master/src/ext/skymodel)) | The sky's color | BSD 3-clause |
| [Lucide](https://lucide.dev) icons (lucide-static 0.460.0) | The panel's icons | ISC |

## Licenses

```
UnifiedUILib -- MIT License

Copyright (c) 2022 UnifiedUI

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

```
CitiesHarmony.API -- MIT License

Copyright (c) 2017 Felix Schmidt

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

```
Unity built-in shader source -- MIT License

Copyright (c) 2016 Unity Technologies

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to do
so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

```
Post-processing Stack v1 -- The MIT License (MIT)

Copyright (c) 2014-2017, Unity Technologies

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

```
temporal -- The MIT License (MIT)

Copyright (c) [2015] [Playdead]

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

```
FidelityFX CAS -- MIT License

Copyright (c) 2017-2019 Advanced Micro Devices, Inc. All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or
substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES
OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

```
FidelityFX Super Resolution 3.1 -- MIT License

Copyright (C) 2024 Advanced Micro Devices, Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

```
FSR3Unity -- MIT License

Copyright (c) 2024 Nico de Poel

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

```
SMAA -- MIT License

Copyright (C) 2013 Jorge Jimenez (jorge@iryoku.com)
Copyright (C) 2013 Jose I. Echevarria (joseignacioechevarria@gmail.com)
Copyright (C) 2013 Belen Masia (bmasia@unizar.es)
Copyright (C) 2013 Fernando Navarro (fernandn@microsoft.com)
Copyright (C) 2013 Diego Gutierrez (diegog@unizar.es)

Permission is hereby granted, free of charge, to any person obtaining a copy
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to
do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software. As clarification, there
is no requirement that the copyright notice and permission be included in
binary distributions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

```
Hash without Sine -- MIT License

Copyright (c) 2014 David Hoskins.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

```
Precomputed Atmospheric Scattering -- BSD 3-Clause License

Copyright (c) 2017 Eric Bruneton
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
this list of conditions and the following disclaimer in the documentation
and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its contributors
may be used to endorse or promote products derived from this software without
specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

```
Hosek-Wilkie sky model -- BSD 3-Clause License

This source is published under the following 3-clause BSD license.
Copyright (c) 2012 - 2013, Lukas Hosek and Alexander Wilkie
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:
    * Redistributions of source code must retain the above copyright
      notice, this list of conditions and the following disclaimer.
    * Redistributions in binary form must reproduce the above copyright
      notice, this list of conditions and the following disclaimer in the
      documentation and/or other materials provided with the distribution.
    * None of the names of the contributors may be used to endorse or promote
      products derived from this software without specific prior written
      permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDERS BE LIABLE FOR ANY
DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

```
ISC License

Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2022 as part of Feather (MIT). All other copyright (c) for Lucide are held by Lucide Contributors 2022.

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
```

## Shaders standing in for the game's own

The game draws its buildings, props, vehicles, trees and lamps with its own shaders, and reads its
materials when it draws them. A shader that computes what the game's does, plus Light and Shade's
change, is the only way to change how those surfaces are drawn, so Light and Shade carries shaders that
stand in for the game's: its building, prop, vehicle, tree, lamp and light halo shaders and its color
LUT lookup. They exist for interoperability, and each keeps the original's name, because other mods
recognize the materials by it.

They ship in their built form only, in the shader bundles in `RealLight/Resources`, and so in the
built `LightAndShade.dll`, which embeds them; their source is not published.
`RealLight/Lighting/GameLight.cs`, in this repository and compiled into `LightAndShade.dll`, follows the
game's daylight computations (`DayNightProperties`), so that Light and Shade can compute the light the
game would give.

These follow the game's own shaders and code, the work of **Colossal Order Ltd.**, who hold
whatever rights attach to them. Light and Shade claims no ownership of them and grants no rights in
them; they are not under the MIT license. Do not copy them into other projects. Wherever else Light and
Shade reproduces the game's formulas, constants or behavior, those remain the game's and are not
licensed here. If the rights holders object, these will be removed or replaced.

## References

Every paper and source the light is calculated from, by number:

1. Bird & Riordan, "Simple Solar Spectral Model for Direct and Diffuse Irradiance on Horizontal and
   Tilted Planes at the Earth's Surface for Cloudless Atmospheres", J. Climate Appl. Meteor. 25
   (1986) -- the clear sky's direct and diffuse light (SPCTRAL2).
2. Kasten & Young, "Revised optical air mass tables and approximation formula", Applied Optics 28
   (1989).
3. Iqbal, *An Introduction to Solar Radiation* (1983) -- the aerosol turbidity from the visibility.
4. Wyman, Sloan & Shirley, "Simple Analytic Approximations to the CIE XYZ Color Matching
   Functions", JCGT 2(2) (2013).
5. IEC 61966-2-1 (sRGB); Lam (1985), the Bradford chromatic adaptation.
6. McCamy, "Correlated color temperature as an explicit function of chromaticity coordinates",
   Color Res. Appl. 17 (1992).
7. Hosek & Wilkie, "An Analytic Model for Full Spectral Sky-Dome Radiance", SIGGRAPH 2012 (their
   RGB data, BSD) -- the real sky's color; CIE S 011 / ISO 15469, the CIE standard general sky
   (Kittler, Perez & Darula 1998) -- its brightness; the CIE daylight locus (Judd, MacAdam &
   Wyszecki 1964) -- the colors daylight has. Preetham, Shirley & Smits, SIGGRAPH 1999 -- the
   turbidity from the haze (the first real sky was theirs; Zotti, Wilkie & Purgathofer 2007 review
   why its horizon goes violet).
8. Kasten & Czeplak, "Solar and terrestrial radiation dependent on the amount and type of cloud",
   Solar Energy 24 (1980) -- the light under clouds.
9. Oke, *Boundary Layer Climates* (1987), and Hottel's crossed-strings view factors -- the light in
   a street between buildings.
10. Koschmieder, "Theorie der horizontalen Sichtweite" (1924), and Wenzel, "Real-time Atmospheric
    Effects in Games", SIGGRAPH 2006 -- the distance haze.
11. Hable, "Uncharted 2: HDR Lighting", GDC 2010 -- the form of the picture's filmic curve (the one
    the game's own tonemapper uses), with Light and Shade's numbers; applied to the brightness with the
    color's ratios kept as in Reinhard et al., "Photographic Tone Reproduction for Digital Images",
    SIGGRAPH 2002, and in part per channel. The look it was fitted to (by measurement, on the
    author's own copy) is Relight2 Lush's; nothing of Relight is in the mod. Stephen Hill's fit of
    the ACES transforms (BakingLab, MIT) -- one of the curves the picture bench compares.
12. Jimenez, "Next Generation Post Processing in Call of Duty: Advanced Warfare", SIGGRAPH 2014 --
    interleaved gradient noise; and its bloom's progressive down- and up-sampling (13 taps down, a
    tent up) -- the glare's pyramid. Sigg & Hadwiger, "Fast Third-Order Texture Filtering", GPU
    Gems 2, ch. 20, 2005 -- the cubic B-spline in four bilinear taps the night air reads it through.
13. (No longer used: W3C, *Filter Effects Module Level 1*, feColorMatrix "hueRotate" -- the sky's
    shade of blue, a row removed 2026-11-14 with the rest of the sky's look.)
14. Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique", EGSR 2020
    (Unreal Engine's sky atmosphere) -- the idea of drawing the planet's ground below the horizon
    through the air (the idea only: Light and Shade's air is its own closed form).
15. Moon & Spencer, "Illumination from a non-uniform sky", Illuminating Engineering 37 (1942), the
    CIE standard overcast sky (CIE S 011 type 1) -- the sky's light under heavy cloud, for Real
    Glass's water, the shape of the sky the shade's light comes from in the reflections, and the
    clouds' share of the shade (a wall gets 0.396 of the level light, not half).
16. Unity Technologies, the built-in shaders of Unity 5.6.7f1 (MIT) -- the lighting pass and shadow
    collector Light and Shade's are made from; Isidoro, "Shadow Mapping: GPU-based Tips and Techniques",
    GDC 2006 -- the receiver-plane depth bias (here from the surface's normal); Holbert, "Saying
    Goodbye to Shadow Acne", GDC 2011 -- the normal offset.
17. Ramamoorthi & Hanrahan, "An Efficient Representation for Irradiance Environment Maps",
    SIGGRAPH 2001 -- the shade as spherical harmonics; Perez, Ineichen, Seals, Michalsky & Stewart,
    "Modeling daylight availability and irradiance components from direct and global irradiance",
    Solar Energy 44 (1990), and the EnergyPlus Engineering Reference -- the circumsolar sky
    shaded with the sun (drawn as its own soft light through the sun's shadow); Oke (9) -- the sunlit share of a street's walls by the sun's profile angle.
18. Jimenez, Wu, Pesce & Jarabo, "Practical Realtime Strategies for Accurate Indirect Occlusion",
    SIGGRAPH 2016 course (GTAO) -- the shade by pixel's slices and their cosine-weighted arc
    integral, and its bent normal (the open directions' mean) and GTSO (the specular occlusion from
    the open cone round the bent normal, the cap intersection by the spherical law of cosines);
    Mayaux, "Horizon-Based Indirect Lighting" (2018) -- the light of the surfaces that
    raise the horizon given in place of the sky they hide; Jimenez (SIGGRAPH 2014) -- the
    interleaved gradient noise that turns the slices; Kopf, Cohen, Lischinski & Uyttendaele, "Joint
    Bilateral Upsampling", SIGGRAPH 2007 -- the half-size shade by pixel brought back to every pixel
    by its depth; Strugar (Intel), XeGTAO (MIT) -- the faster gather's depth pyramid (a coarse level of
    the depth for the far steps, by their distance in pixels), from its published description.
19. Unity Technologies, Post-processing Stack v1 (MIT) -- the temporal anti-aliasing, as Render It!
    draws it; Playdead, "temporal" (INSIDE's TAA, MIT; Pedersen, "Temporal Reprojection
    Anti-Aliasing in INSIDE", GDC 2016) -- its solver; Karis, "High Quality Temporal Supersampling",
    SIGGRAPH 2014 -- the history clipped to the neighborhood and the tonemapped blend. Render It!
    (keallu, Steam Workshop 1794015399) -- what its rows set, read off its IL, so Light and Shade's own
    light, shadows, fog, texture sharpness and anti-aliasing reproduce the author's profile without it.
    AMD, FidelityFX Contrast Adaptive Sharpening 1.20190610 (MIT; `ffx_cas.h`) -- the sharpening
    after the anti-aliasing, ported. Jimenez, Echevarria, Sousa & Gutierrez, "SMAA: Enhanced
    Subpixel Morphological Antialiasing", Computer Graphics Forum 31(2), Eurographics 2012 (MIT, above)
    -- SMAA 1x on each frame before the solver ("SMAA + Temporal", since 0.1.3); Jimenez, "Filmic SMAA:
    Sharp Morphological and Temporal Antialiasing", SIGGRAPH 2016 course, and Karis 2014 (above) -- the
    history read by Catmull-Rom from five bilinear taps (since 0.1.3). AMD, FidelityFX Super Resolution 3.1
    (MIT, above) and Nico de Poel, FSR3Unity (MIT, above) -- the solver of "SMAA + FSR 3.1", AMD's passes
    split into one file an option and one texture a mip for Unity 5.6, without texture atomics on OpenGL and Metal, two of its
    fixed numbers (a new frame's weight, the history's floor in motion) made settings.
20. Walter, Marschner, Li & Torrance, "Microfacet Models for Refraction through Rough Surfaces",
    EGSR 2007 -- the GGX distribution; Heitz, "Understanding the Masking-Shadowing Function in
    Microfacet-Based BRDFs", JCGT 3(2), 2014 -- the height-correlated Smith visibility; Schlick, "An
    Inexpensive BRDF Model for Physically-based Rendering", Computer Graphics Forum 13(3), 1994 --
    the Fresnel term; Karis, "Real Shading in Unreal Engine 4", SIGGRAPH 2013 course -- the split
    sum, its DFG term integrated by importance sampling here for the layer's own lobe, and Unity's
    mip for a roughness; Lagarde & de Rousiers, "Moving Frostbite to Physically Based Rendering",
    SIGGRAPH 2014 course -- the specular occlusion from an ambient occlusion: the real materials.
21. Epic Games, Unreal Engine 4's "Contact Shadows", and Unity's High Definition Render Pipeline
    "Contact Shadows" (their documentation) -- a short shadow ray through the depth buffer for what
    the shadow map misses; Aldridge (Bend Studio, Sony Interactive Entertainment), "Screen Space
    Shadows", SIGGRAPH 2023 / Sony Creators Conference (sample code Apache 2.0, not used) -- the
    ray's reach set on the screen, a thickness by depth, a soft end. Light and Shade's ray, its tests
    and the receiver's own plane are its own; Jimenez (SIGGRAPH 2014) -- the interleaved gradient
    noise that turns its start: the contact shadows.
22. Godot Engine 4's screen-space indirect lighting (SSIL, MIT; built on Intel's Adaptive Screen
    Space Ambient Occlusion, Strugar 2016, MIT) -- the last frame's lit picture, reprojected, as the
    light the surfaces round a point send (the technique; no code used); Therrien, Levesque &
    Gilet, "Screen Space Indirect Lighting with Visibility Bitmask", The Visual Computer (2023),
    arXiv 2301.11376 -- each slice cut into 32 sectors, a surface covering only as deep as it is
    thick. Light and Shade's sectors are equal shares of GTAO's cosine-weighted arc (18), and its
    thickness by the kind of surface the game's normals buffer marks: the bounce's real color and
    the visibility bitmask in the shade by pixel.
23. Bruneton, "A Qualitative and Quantitative Evaluation of 8 Clear Sky Models", IEEE TVCG 23(12),
    2017, and its reference implementation "Precomputed Atmospheric Scattering" (BSD 3-clause; after
    Bruneton & Neyret, "Precomputed Atmospheric Scattering", EGSR 2008) -- the precomputed
    transmittance, scattering and irradiance tables, every order to the fourth, fifteen wavelengths
    through the CIE 1931 observer, its Earth; ported to Unity 5.6 and built on the GPU slice by slice:
    one atmosphere. ASTM G-173 (the sun's spectrum above the air), the University of Bremen IUP's
    ozone cross-sections, the CIE 1931 2-degree observer -- its data.
24. Max, "Horizon mapping: shadows for bump-mapped surfaces", The Visual Computer 4(2), 1988, and
    Timonen & Westerholm, "Scalable Height Field Self-Shadowing", Eurographics 2010 -- the horizon
    of a height field, and the sun's swept once along its direction: the city as a height field.
25. Spencer, Shirley, Zimmerman & Greenberg, "Physically-Based Glare Effects for Digital Images",
    SIGGRAPH 1995 -- glare as every pixel spread by one wide point-spread function, no threshold.
26. Seeliger, "Zur Photometrie zerstreut reflectirender Substanzen", Sitzungsberichte der
    mathematisch-physikalischen Classe der k. b. Akademie der Wissenschaften zu München 18, 1888
    (after Lommel, 1887) -- the Lommel-Seeliger law, 2 mu0 / (mu0 + mu): the moon lit as bright to
    its edge as at its center. Meeus, *Astronomical Algorithms*, 2nd ed., Willmann-Bell 1998 -- the
    mean synodic month, 29.530588853 days: Light and Shade's moon.

27. Fernando, "Percentage-Closer Soft Shadows", NVIDIA, SIGGRAPH 2005 sketch -- the blocker
    search, the edge as wide as the light's size times the blockers' distance, the filter that wide;
    Vogel, "A better way to construct the sunflower head", Mathematical Biosciences 44, 1979 -- the
    spiral the taps lie on: soft shadows.
28. Barré-Brisebois & Bouchard, "Approximating Translucency for a Fast, Cheap and Convincing
    Subsurface Scattering Look", GDC 2011 -- light through a thin surface, wrapped past edge-on,
    more seen toward the light; Jacquemoud & Ustin, *Leaf Optical Properties*, Cambridge University
    Press 2019 -- a leaf passes on about as much light as it reflects: light through leaves.

29. Garstang, "Model for Artificial Night-Sky Illumination", Publications of the Astronomical Society
    of the Pacific 98, 1986 -- a city's light scattered back by the air over it, falling off away from
    it: the night air; and with "Night-Sky Brightness at Observatories and Sites", PASP 101, 1989, its single
    scattering by Rayleigh's air and the aerosol: the Cinematic look's glow dome over the city.
30. Kyba, Ruhtz, Fischer & Hölker, "Cloud coverage acts as an amplifier for ecological light pollution
    in urban ecosystems", PLoS ONE 6(3), 2011 -- a city's overcast night sky many times its clear one:
    the city glow, stronger under cloud.
31. Karis, "Real Shading in Unreal Engine 4", SIGGRAPH 2013 course -- a lamp's inverse square with
    its size and the window that takes it to nothing at its reach: the lamps; Monsi & Saeki, "Über den
    Lichtfaktor in den Pflanzengesellschaften und seine Bedeutung für die Stoffproduktion", Japanese
    Journal of Botany 14, 1953 -- light falling off exponentially through a canopy: the shade inside
    trees under a lamp.
32. Kang, Moon, Hong, Lee, Cho & Kim, "Design of Advanced Color Temperature Control System for HDTV
    Applications", Journal of the Korean Physical Society 41(6), 2002 -- the Planckian locus in cubic fits:
    the colors of headlights.
33. Mikkelsen, "Bump Mapping Unparametrized Surfaces on the GPU", Journal of Graphics, GPU, and Game
    Tools 15(1), 2010 -- bump mapping from a height's screen derivatives: the relief on near buildings.
34. Kaplanyan, Hill, Patney, Lefohn, "Filtering Distributions of Normals for Shading Antialiasing", HPG 2016,
    and Tokuyoshi, Kaplanyan, "Improved Geometric Specular Antialiasing", I3D 2019 -- fine detail in the roughness.
35. Fritsch & Carlson, "Monotone Piecewise Cubic Interpolation", SIAM Journal on Numerical Analysis 17(2), 1980 -- the Cinematic
    look's twilight level by the sun's height, between its knots without overshoot.
36. Mitchell, "Volumetric Light Scattering as a Post-Process", GPU Gems 3, ch. 13, 2007 -- light shafts from the sun
    through what hides it, a radial blur of the sky seen toward the sun (the Sky tab's "Sun shafts"); the sky seen kept
    over the frames before as a temporal anti-aliasing's history is (Karis, "High Quality Temporal Supersampling",
    SIGGRAPH 2014: reprojected, held inside the frame's own neighbourhood), so the TAA's jitter does not make them flicker.
37. Krisciunas & Schaefer, "A model of the brightness of moonlight", PASP 103, 1991; the Sky Quality Meter's (Unihedron)
    sky-brightness-to-naked-eye-limit conversion; Ballesteros, "New insights into black bodies", EPL 97,
    2012; Blaauw, Gum, Pawsey & Westerhout, "The new I.A.U. system of galactic coordinates", MNRAS 121, 1960; Dravins,
    Lindegren, Mezey & Young, "Atmospheric intensity scintillation of stars", PASP 109, 1997; Hoffleit & Warren, *The
    Bright Star Catalogue*, 5th ed., 1991 (the game's own copy, read at load) -- Light and Shade's stars: each seen or not by
    the naked eye's limit under the sky's own brightness (twilight, moon, the city), colored by its temperature, and the
    Milky Way by its contrast.
38. Uludag, "Hi-Z Screen-Space Cone-Traced Reflections", GPU Pro 5, CRC Press, 2014 (the cone's footprint only); Valient,
    "Taking Killzone Shadow Fall Image Quality into the Next Generation", GDC 2014 (the last frame's picture reprojected);
    Jimenez (SIGGRAPH 2014) -- the interleaved gradient noise that turns the walk's start: the screen-space reflections on
    the materials by pixel (100% by default since 0.1.2).
39. Belcour, Pacanowski, Delahaie, Laville-Geay & Eupherte, "BRDF Measurements and Analysis of Retroreflective
    Materials", JOSA A 31(12), 2014 -- the back vector in place of the half vector: the sun's glints' back-scatter lobe,
    shine with the sun behind the camera (50% by default since 0.1.2).
40. Tomasi & Manduchi, "Bilateral Filtering for Gray and Color Images", ICCV 1998, and Kopf et al. 2007 (18) -- the
    definition's near blocks and their surroundings weighed by depth, so a silhouette's stops stay off what stands behind
    it.
41. Hoskins, "Hash without Sine", Shadertoy, 2014 (MIT, above) -- its hash33: white noise, a new draw for every pixel and
    frame, for the street lamps' screen-space shadow walk's start and its soft disc (since 0.1.2; in 0.1.1 Roberts's
    golden-ratio R1 and R2 sequences moved them on from frame to frame).
42. Penner, "Shader Amortization using Pixel Quad Message Passing", GPU Pro 2, A K Peters / CRC Press, 2011 (the street lamps' shadows: the
    four pixels of a quad each look along a quarter of the way to the lamp and share what they found).

The panel's icons are drawn from [Lucide](https://lucide.dev)'s, ISC.

The light halos' fine rays and spikes (the Lighting tab's "Small light halos", on by default; Volumetric Weather's, by the
same author) follow Spencer, Shirley, Zimmerman & Greenberg 1995 and Ritschel et al., "Temporal Glare: Real-Time Dynamic
Simulation of the Scattering in the Human Eye", Eurographics 2009.

The sun's own glare (the Sky tab's "Sun glare", on by default) follows Spencer, Shirley, Zimmerman & Greenberg 1995 (the
veil: a point spread round a bright source), Kakimoto et al. 2005 (rays as the diffraction of the camera's aperture),
Hullin, Eisemann, Seidel & Lee 2011 (lens ghosts as images of the aperture; their line through the sun and the picture's
center is the reference picture's), Vogel 1979 (the sunflower spiral the sun's visibility is sampled on), the PDF blend modes' Screen
(the glare onto the finished picture) and Fry 2017 (highlights desaturated by how far they are into the curve's shoulder:
the sky's wash round a bright sun); its constants are fitted to two reference pictures, measured.

The far markings (the Performance tab's "Far IMT fillers") work with MacSergey's Intersection Marking Tool, when it is installed: Light and Shade
finds its markings by name while the game runs and draws them with that mod's own meshes and materials. None of its code or files are included here.

The camera work (the Camera tab, off by default) follows Potmesil & Chakravarty 1981 (the thin lens), McIntosh et al. 2011 (scatter
as gather), Jimenez 2014 (the depth of field's base), McGuire et al. 2012 (motion blur), Sharpless 2010 (the panini projection),
Brown 1966 (the distortion), Chapman 2013 (the flare) and Lottes 2016 (the eye's adaptation).

The sunlit surface detail follows Durand & Dorsey, "Fast Bilateral Filtering for the Display of High-Dynamic-Range Images" (SIGGRAPH 2002): a base
taken down and a detail layer kept. Here the base is the light itself, which the mod knows, in place of a blur of the picture.

## Trademarks

Cities: Skylines is © Colossal Order Ltd. and published by Paradox Interactive AB; the names are
trademarks of their respective owners. Unity is a trademark of Unity Technologies. Light and Shade is
unofficial and fan-made, and is not affiliated with or endorsed by any of them.
