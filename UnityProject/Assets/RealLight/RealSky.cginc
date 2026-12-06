// The real daytime sky, shared by the sky (Sky.shader) and the air (Air.shader, whose haze takes
// the sky's horizon colour): its colour from the Hosek-Wilkie model (SIGGRAPH 2012, their RGB
// dataset), its brightness from the CIE standard clear sky (CIE S 011 / ISO 15469) -- or, with
// "One atmosphere" (step 11c), both from Bruneton's precomputed scattering (Atmosphere.cginc, the
// tables RealLight's AtmosphereTables builds). The uniforms are GLOBALS set every frame by
// RealLight's SkyOverlay from RealLight/Lighting/RealSky.cs (RealSky.Uniforms), which evaluates the
// same formulas on the CPU (the shader tests check they agree).
#ifndef REALLIGHT_REALSKY_INCLUDED
#define REALLIGHT_REALSKY_INCLUDED

#include "Atmosphere.cginc"

// One atmosphere's finished tables (AtmosphereTables publishes them) and x: 1 to draw the sky from
// them, y: game units per unit of their XYZ (the sky's brightness in), z: the camera's height above
// the ground (km), w: unused.
sampler2D _RLAtmoTransmittance;
sampler3D _RLAtmoScattering;
sampler3D _RLAtmoSingleMie;
float4 _RLAtmo;

// Hosek-Wilkie's coefficients, rgb = the three channels' (A..I in the model's order).
float4 _RLSkyA;
float4 _RLSkyB;
float4 _RLSkyC;
float4 _RLSkyD;
float4 _RLSkyE;
float4 _RLSkyF;
float4 _RLSkyG;
float4 _RLSkyH;
float4 _RLSkyI;

// rgb: the model's radiance per channel; w: how far (in y) the colour may lie off the daylight locus.
float4 _RLSkyRad;

// XYZ -> the game's white-balanced linear RGB, row by row.
float4 _RLRow0;
float4 _RLRow1;
float4 _RLRow2;

// The CIE standard sky: (a, b, c, d); (e, exp(d pi / 2), game units per unit, unused).
float4 _RLCie;
float4 _RLCie2;

// xyz: towards the sun (world); w: the sky's opacity over the game's (the day weight).
float4 _RLSunDir;

// x: unused (it was the sky look's saturation, gone 2026-11-14); y: cos of the sun disc's inner
// radius; z: how much of the real sky's light is drawn (Sky.shader; RealSky.Weight).
float4 _RLSkyParams;

// The wash round a bright sun on the sky's curve (2026-11-14, "Sun glare"; GameTonemap.Wash on the CPU):
// x: 1 / a level white card's scene luminance (0: no wash, the colour as shown); y: the wash's start in
// white cards; z: 1 / ln(its end over its start); w: the sun disc's share over the horizon (the wash is round a
// bright SUN: none once it has set).

float4 _RLSkyWash;

// A shown colour (the sky's curve, ratios kept) whose scene colour stands over _RLSkyWash.y white cards
// goes toward the white of its brightest channel, smoothly on the log of the ratio: the other channels
// catch up as a camera's do once the first has clipped (highlights desaturated by how far they are into
// the shoulder: Fry, "High Dynamic Range Color Grading and Display in Frostbite", GDC 2017), x a gate on
// the shown colour itself, smoothstep(0.8, 1, its brightest channel before any clamp): only a colour at the
// display's ceiling is washed (a dim twilight sky stands many cards over a fallen card, and nothing of it
// clips). Exactly the colour as shown at or under the start, a grey always.
float3 RLSkyWash(float3 shown, float3 scene)
{
    float cards = dot(scene, float3(0.2126, 0.7152, 0.0722)) * _RLSkyWash.x;
    float3 o = shown;
    [branch]
    if (_RLSkyWash.x > 0.0 && cards > _RLSkyWash.y && _RLSkyWash.w > 0.0)
    {
        float x = saturate(log(cards / _RLSkyWash.y) * _RLSkyWash.z);
        float top = max(shown.r, max(shown.g, shown.b));
        float ceiling = smoothstep(0.8, 1.0, top);
        o = lerp(shown, float3(top, top, top), x * x * (3.0 - 2.0 * x) * ceiling * saturate(_RLSkyWash.w));
    }
    return o;
}

// Saturation round the luminance that keeps the hue and never leaves the screen's colours (eases
// in past 3/4 of the way to the first channel reaching zero); RealSky.Saturate on the CPU.
float3 RLSaturate(float3 c, float s)
{
    float l = dot(c, float3(0.2126, 0.7152, 0.0722));
    float3 limits = l / max(l - c, 1e-9);
    float limit = min(limits.x, min(limits.y, limits.z));
    float k = max(s, 0.0);
    if (limit <= 1.0)
    {
        k = min(k, limit);
    }
    else
    {
        float knee = 1.0 + 0.75 * (limit - 1.0);
        if (k > knee)
        {
            float room = limit - knee;
            k = knee + room * (1.0 - exp(-(k - knee) / room));
        }
    }

    return max(l + (c - l) * k, 0.0);
}

// Hosek-Wilkie's colour at the CIE clear sky's brightness, looking along d at the height cosTheta.
float3 RLHosekSky(float3 d, float cosTheta)
{
    cosTheta = saturate(cosTheta);
    float cosGamma = clamp(dot(d, _RLSunDir.xyz), -1.0, 1.0);
    float gamma = acos(cosGamma);
    float cg2 = cosGamma * cosGamma;

    float3 h = _RLSkyH.xyz;
    float3 mie = (1.0 + cg2) / pow(max(1.0 + h * h - 2.0 * h * cosGamma, 1e-6), 1.5);
    float3 f = (1.0 + _RLSkyA.xyz * exp(_RLSkyB.xyz / (cosTheta + 0.01))) *
               (_RLSkyC.xyz + _RLSkyD.xyz * exp(_RLSkyE.xyz * gamma) + _RLSkyF.xyz * cg2 + _RLSkyG.xyz * mie +
                _RLSkyI.xyz * sqrt(cosTheta));
    f = max(f, 0.0) * _RLSkyRad.xyz;

    // To XYZ (the model's RGB is linear sRGB, D65), its chromaticity held to the daylight locus.
    float3 xyz = float3(dot(float3(0.4124, 0.3576, 0.1805), f), dot(float3(0.2126, 0.7152, 0.0722), f),
                        dot(float3(0.0193, 0.1192, 0.9505), f));
    float sum = xyz.x + xyz.y + xyz.z;
    float cx = xyz.x / max(sum, 1e-12);
    float cy = xyz.y / max(sum, 1e-12);
    float locus = -3.0 * cx * cx + 2.87 * cx - 0.275;
    cy = locus + clamp(cy - locus, -_RLSkyRad.w, _RLSkyRad.w);
    xyz = float3(cx / cy * xyz.y, xyz.y, (1.0 - cx - cy) / cy * xyz.y);

    float3 c = float3(dot(_RLRow0.xyz, xyz), dot(_RLRow1.xyz, xyz), dot(_RLRow2.xyz, xyz));
    float y = sum > 1e-12 ? dot(c, float3(0.2126, 0.7152, 0.0722)) : 0.0;

    float gradation = 1.0 + _RLCie.x * exp(_RLCie.y / max(cosTheta, 0.01));
    float indicatrix = 1.0 + _RLCie.z * (exp(_RLCie.w * gamma) - _RLCie2.y) + _RLCie2.x * cg2;
    float luminance = max(gradation * indicatrix, 0.0) * _RLCie2.z;
    return y > 1e-12 ? c * (luminance / max(y, 1e-12)) : float3(0.0, 0.0, 0.0);
}

// One atmosphere's sky looking along d's azimuth at the height cosTheta (from the camera's height,
// the sun along _RLSunDir), its XYZ white-balanced as the daylight table's, in game units: the model
// and nothing else. RealSky.ColourAt (AtmosphereSky.SkyRadiance) on the CPU.
float3 RLAtmoSky(float3 d, float cosTheta)
{
    float c = saturate(cosTheta);
    float2 level = d.xz;
    float span = length(level);
    level = span > 1e-6 ? level / max(span, 1e-6) : float2(1.0, 0.0);
    float s = sqrt(1.0 - c * c);
    // The planet's frame is z up: world (x, y, z) -> (x, z, y).
    float3 view = float3(level.x * s, level.y * s, c);
    float3 sun = float3(_RLSunDir.x, _RLSunDir.z, _RLSunDir.y);
    float3 camera = float3(0.0, 0.0, BOTTOM_RADIUS + _RLAtmo.z);
    float3 transmittance;
    float3 xyz = GetSkyRadiance(_RLAtmoTransmittance, _RLAtmoScattering, _RLAtmoSingleMie, camera, view, sun, transmittance);
    float3 rgb = float3(dot(_RLRow0.xyz, xyz), dot(_RLRow1.xyz, xyz), dot(_RLRow2.xyz, xyz));
    return max(rgb, 0.0) * _RLAtmo.y;
}

// The sky's colour as the model gives it (linear, game units) looking along d (unit, world), at the
// height cosTheta (the sine of the elevation) -- below the horizon (Horizon.shader) the sky carried
// on downward. One atmosphere: Bruneton's sky as it is; the fitted sky: Hosek-Wilkie's colour at
// the CIE clear sky's brightness, brought onto the screen's colours (RLSaturate at 1). Since
// 2026-11-14 there is no look on it: the sky drawn, the air's colour (Air.shader), the sky below
// the horizon and the reflections are all this. RealSky.ColourAt on the CPU.
float3 RLSkyModelAt(float3 d, float cosTheta)
{
    cosTheta = saturate(cosTheta);
    float3 c;
    [branch]
    if (_RLAtmo.x > 0.5)
        c = RLAtmoSky(d, cosTheta);
    else
        c = RLSaturate(RLHosekSky(d, cosTheta), 1.0);
    return c;
}

// Cinematic's sky (2026-11-20; RealLight/Lighting/SkyStyle.cs, the Cinematic look's alone): a look on the sky DRAWN, never on
// its light. x: the grade's weight w (0: off -- unset, the model to the bit); y: the reference Yref (the model's scene
// luminance 5 degrees up toward the sun); z: R, the band's held level; w: the purple light's share by the sun.
float4 _RLSkyStyle;

// The purple light (SkyStyle.Tint, TintFrom / TintFull as sines of 3 and 14 degrees).
#define RL_STYLE_TINT float3(1.28, 0.72, 1.0)
#define RL_STYLE_TINT_FROM 0.0523359562
#define RL_STYLE_TINT_FULL 0.2419218956

float3 RLStyleFinite(float3 c)
{
    // By integer arithmetic on the bits, never a select between c and 0: Unity 5.6's OpenGL translation writes that
    // select as mix(c, 0, b), and a NaN times 0 is a NaN; a mask made from a comparison is folded back into a select by
    // the compiler (2026-12-05). 0x7F800000 - the exponent is 0 only for no number.
    uint3 m = min(0x7F800000u - (asuint(c) & 0x7F800000u), 1u) * 0xFFFFFFFFu;
    return asfloat(asuint(c) & m);
}

// The grade's colour deepening by Y / Yref (SkyStyle.ChromaFrom / ChromaFull) and the height of the ramp over eye level within
// which each direction keeps the model's own fall to the line (SkyStyle.RampTop, as its sine and cosine).
#define RL_STYLE_CHROMA_FROM 0.3
#define RL_STYLE_CHROMA_FULL 1.1
#define RL_STYLE_RAMP 0.0523359562
#define RL_STYLE_RAMP_COS 0.9986295348

// SkyStyle.Styled (since 2026-11-25): with s = smoothstep(0.3, 1.1, Y / Yref) and q = 1 + 2w (1 - s),
// sky' = Yref (R / Yref)^w (Y / Yref)^(1 + 2w) x (Ytop / Y)^(2w (1 - ramp)) x (c / Y)^q x lerp(1, 1 / Lum((c / Y)^q), 1 - ramp (1 - s))
// (Ytop: the model along d's azimuth at the ramp's top; read only under it): where s is 0 (the upper sky) and over the ramp
// the per-channel cube of 2026-11-20 exactly. Then the purple light (shares x RL_STYLE_TINT by the share x the height's ramp,
// the luminance kept). d: the direction looked along (its azimuth). Off (w 0): the colour as it came.
float3 RLSkyStyled(float3 c, float3 d, float cosTheta)
{
    float3 o = c;
    [branch]
    if (_RLSkyStyle.x > 0.0)
    {
        float w = saturate(_RLSkyStyle.x);
        float y = max(_RLSkyStyle.y, 1e-6);
        float3 lum = float3(0.2126, 0.7152, 0.0722);
        float lc = max(dot(c, lum), 1e-30);
        float lift = w * log2(max(_RLSkyStyle.z, 1e-30) / y) + (1.0 + 2.0 * w) * log2(lc / y);
        float u = saturate(saturate(cosTheta) / RL_STYLE_RAMP);
        u = u * u * (3.0 - 2.0 * u);
        [branch]
        if (u < 1.0)
        {
            float2 level = d.xz;
            float span = length(level);
            level = span > 1e-6 ? level / max(span, 1e-6) : float2(1.0, 0.0);
            float3 up = float3(level.x * RL_STYLE_RAMP_COS, RL_STYLE_RAMP, level.y * RL_STYLE_RAMP_COS);
            float top = max(dot(RLSkyModelAt(up, RL_STYLE_RAMP), lum), 1e-30);
            lift += 2.0 * w * (1.0 - u) * log2(top / lc);
        }
        float t = saturate((lc / y - RL_STYLE_CHROMA_FROM) / (RL_STYLE_CHROMA_FULL - RL_STYLE_CHROMA_FROM));
        t = t * t * (3.0 - 2.0 * t);
        float q = 1.0 + 2.0 * w * (1.0 - t);
        float3 g = exp2(q * log2(max(c / lc, 1e-30)));
        g *= y * exp2(lift) * (1.0 + (1.0 - u * (1.0 - t)) * (1.0 / max(dot(g, lum), 1e-30) - 1.0));
        t = _RLSkyStyle.w * saturate((cosTheta - RL_STYLE_TINT_FROM) / (RL_STYLE_TINT_FULL - RL_STYLE_TINT_FROM));
        float3 tinted = g * (1.0 + (RL_STYLE_TINT - 1.0) * t);
        float y1 = dot(tinted, lum);
        g = y1 > 1e-30 ? tinted * (dot(g, lum) / max(y1, 1e-30)) : g;
        o = RLStyleFinite(g);
    }
    return o;
}

float3 RLSkyColourAt(float3 d, float cosTheta)
{
    return RLSkyStyled(RLSkyModelAt(d, cosTheta), d, saturate(cosTheta));
}

float3 RLSkyColour(float3 d)
{
    return RLSkyColourAt(d, d.y);
}

// The Cinematic look's night floor where the sky is drawn by something else than the sky's pass (2026-11-21): below eye level
// (Horizon.shader's Beyond) and the air's fade-to colour (Air.shader). Sky pass 5 adds the navy base (a floor by luminance
// under the graded twilight) and the city's glow dome ABOVE eye level over the game's skybox; under it the Horizon pass
// drew the graded sky alone, up to 11 stops darker from sun -2.5 deg (away from the sun) to -12: a hard line at eye level
// (the author's 11-21 run: "at certain points, the horizon edge shows"). The same law and values as pass 5's
// (NightBaseOverlay publishes them as these globals while it is drawn; 0 otherwise: nothing added, the old output to the bit).
// _RLSkyFloor: x the base's share (0: off), y the real sky's weight the floor is reckoned against, z NightSky.MidSine,
// w NightSky.BelowFade. _RLSkyFloorH / M / T: the base's scene knots (horizon, 30 deg, zenith); H.w the dome's scale (its
// amplitude x the share; 0: not read), M.w the newer panorama's share (the ease).
float4 _RLSkyFloor;
float4 _RLSkyFloorH;
float4 _RLSkyFloorM;
float4 _RLSkyFloorT;
sampler2D _RLSkyDomeOld;
sampler2D _RLSkyDomeNew;

// SkyStyle.BaseAt above eye level (pass 5's NightBase): the knots straight in the sine.
float3 RLSkyFloorBase(float sine)
{
    float3 b;
    if (sine < _RLSkyFloor.z)
        b = lerp(_RLSkyFloorH.rgb, _RLSkyFloorM.rgb, saturate(sine) / max(_RLSkyFloor.z, 1e-6));
    else
        b = lerp(_RLSkyFloorM.rgb, _RLSkyFloorT.rgb, saturate((sine - _RLSkyFloor.z) / max(1.0 - _RLSkyFloor.z, 1e-6)));
    return b;
}

// What pass 5 puts over the sky drawn, for a sky colour c (the styled model, before the real sky's weight) read at the
// height whose sine is `sine`, along d: share x the base x its fill (SkyStyle.BaseAdded without the glow taken away: here
// nothing of the game's sky is under it) + the dome along d (CityDome.Sample: faded out under eye level as pass 5 fades it).
float3 RLSkyFloorAdded(float3 c, float sine, float3 d)
{
    float3 o = float3(0.0, 0.0, 0.0);
    [branch]
    if (_RLSkyFloor.x > 0.0)
    {
        float3 lum = float3(0.2126, 0.7152, 0.0722);
        float3 b = RLSkyFloorBase(sine);
        float yb = dot(b, lum);
        float ym = max(dot(c, lum), 0.0) * _RLSkyFloor.y;
        float fill = yb > 1e-12 ? max(1.0 - ym / max(yb, 1e-12), 0.0) : 0.0;
        o = saturate(_RLSkyFloor.x) * fill * b;
        [branch]
        if (_RLSkyFloorH.w > 0.0)
        {
            float u = frac(atan2(d.x, d.z) / 6.28318530718);
            float4 uv = float4((u * 64.0 + 0.5) / 65.0, (sqrt(saturate(d.y)) * 15.0 + 0.5) / 16.0, 0.0, 0.0);
            float3 g = lerp(tex2Dlod(_RLSkyDomeOld, uv).rgb, tex2Dlod(_RLSkyDomeNew, uv).rgb, saturate(_RLSkyFloorM.w));
            o += _RLSkyFloorH.w * g * (d.y < 0.0 ? smoothstep(-_RLSkyFloor.w, 0.0, d.y) : 1.0);
        }
    }
    return RLStyleFinite(o);
}

// The air's fade-to colour (Air.shader): the sky drawn from Air.HorizonLift up (a: that direction, unit), then under
// Cinematic's grade the floor at eye level along the horizontal. Off (w 0, the floor unset): RLSkyColourAt. (2026-11-21 to
// -25 the styled branch took the MODEL at the lift times the grade's change at eye level: the per-channel cube had made the
// sky's rise from the horizon to 2 degrees 1.1-2.6 stops; since 2026-11-25 the grade keeps the model's own fall in the last
// 3 degrees, so the sky drawn at the lift stands over the line as Natural's does, ~0.8 stop toward the sun, where the old
// product went 1.3-1.5 x white in red.)
float3 RLSkyAirColour(float3 a)
{
    float3 air;
    [branch]
    if (_RLSkyStyle.x > 0.0)
    {
        float level = length(a.xz);
        float3 h = level > 1e-4 ? float3(a.x, 0.0, a.z) / max(level, 1e-4) : float3(0.0, 0.0, 1.0);
        air = RLSkyColourAt(a, a.y);
        air += RLSkyFloorAdded(air, 0.0, h);
    }
    else
    {
        air = RLSkyColourAt(a, a.y);
        air += RLSkyFloorAdded(air, 0.0, a);
    }
    return air;
}

#endif
