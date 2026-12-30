// Tone by the sun (RealLight/Lighting/Tone.cs, TonePass): DLSS 5's tone, measured, on the finished
// picture -- the last image effect on the main camera, after the colour LUT. Read from a table by
// the pixel's screen luminance (Tone.Table: the dark and the bright tones' contrasts round code 130
// by the sun's height, and the grade) and interpolated between its entries: a grey's change in
// stops per channel and the share of a colour's own tint the grade keeps, less one. Each channel is
// multiplied by 2^(change + (keep - 1) x its tint), the tint its stops over the luminance, then the
// whole brought to the luminance the tone gives a grey. Tone.Apply on the CPU.
//
// Definition (Lighting/Definition.cs), after the tone in the same pass: the toned stops near the
// pixel (its 4 x 4 block's mean, _RLDefNear) against their surroundings' (a Gaussian _RLDefBlur.x
// quarter texels wide, _RLDefMean), the sky left out of both: below them taken further below by
// _RLDefinition.x of the difference, above them toward them by _RLDefinition.y; lifted
// _RLDefinition.z stops x (1 - the screen luminance); the colour's ratios kept, the sky untouched.
// Pass 1 makes the blocks at a quarter size (the toned stops x (not sky), and (not sky) itself),
// pass 2 blurs them one way and the other (drawn twice).
// THE DEFINITION BY DEPTH (2026-12-06, the author: "a visible dark border around the trees" at sunset, the sun behind them).
// Both of its means were taken across silhouettes: the surroundings' Gaussian (123 px at 4K) over a backlit palm AND the
// sea behind it, so the sea beside the palm stood well above its surroundings and was taken toward them (Bright): a dark
// aura about a sigma wide on whatever stands behind a dark silhouette (the sky alone untouched), the palm itself deepened
// against the sea; and the near blocks read bilinear whatever stood in them, the palm's stops in the sea's block mean: a
// rim. Measured (tools\test-tone-shader.ps1, a dark square 10 stops of depth before the ground): the ground at its edge
// 0.4 stop under the far ground, the dip 4 px out. Now pass 1 keeps each block's mean log2 depth (b; DEF_NO_DEPTH where it
// is all sky). Pass 2 is a cross-bilateral Gaussian (Tomasi and Manduchi 1998; Kopf et al. 2007's joint form): each tap x
// a Gaussian of its depth less the centre's, DEF_AROUND_SIGMA stops of depth (a factor 2: the ground along the view, a
// tree before the facade behind it still count; the far sea behind a palm does not), the centre's depth carried in b
// through both directions. Pass 0 weighs the four nearest blocks by a tighter likeness (DEF_DEPTH_SIGMA, 15%) x their
// bilinear weights: on one surface (a window in its wall, a railing on its balcony) the bilinear ones within a few per
// cent -- the definition as fitted; across a silhouette the other depth drops out. Within half a block of the edge none of
// the four may be at the pixel's depth: then the 3 x 3 blocks round its own count by likeness. Where no block is at the
// pixel's depth (a pole a pixel or two wide before the far sea), DEF_DEPTH_KEEP of the bilinear weights stays: as before.
// At the horizon (2026-12-20) the whole change fades out by the same weight as the haze that draws the far ground and sea
// into the sky (LutBypass.cginc's RLEdgeFaded x the real sky's day weight): its surroundings leave the sky out, so a pixel
// hazed whole into the sky stood above the sea below it and was taken down by up to 8 codes against the sky beside it.
// Trees and grass (the normals' alpha under a half: they are dark of themselves, not in shade) keep
// _RLDefTrees of the gain below the surroundings: a quarter-size share of them per 4 x 4 block, whole
// from half the block so the ground seen through a canopy is left too. Pass 3 makes it before the
// final pass (TonePass's command buffer), where the shade by pixel reads the same alpha.
//
// The dusk and night tone (Tone.GroundTable, the row DuskTone; 2026-11-19), after the tone in pass 0:
// the same form from its own table (_RLGroundTable), on everything the depth says is not sky -- the
// sky's pixels (and Volumetric Weather's clouds over it, which write no depth) are left as they are.
// The day tone (Tone.DayTable, the row DayTone; 2026-12-27), Cinematic's: the same table by day (_RLGroundTone 2), less where a colour is
// strong or near the top of the range (Tone.DayTakes), and less where the pixel is hazed into the sky, so no line stands at the horizon.
// THE CLOUDS KEEP THEIR WHITES (2026-12-30, the author: Volumetric Weather's clouds "still too dark, even at 300% brightness"). The
// tone takes the bright end down (white to code 244, the clouds' whites from 246 to 236), as DLSS 5 does a city's walls; on a
// cloud it was a ceiling no brightness could pass, level with the sky behind it. So what covers the sky (_RLCover, by day, as far
// as Camera.shader shows it through the picture) keeps its bright tones; its darks take the tone as before. Over the ground only
// what is hazed into the sky at the horizon, and everything with the camera up at the clouds (_RLCloudsBelow): from the city
// the cover there is water, glass and smoke, which stay as they were.
Shader "RealLight/Tone"
{
    Properties
    {
        _MainTex ("", 2D) = "white" {}
        _RLDefThin ("", 2D) = "black" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"
    #include "LutBypass.cginc" // the depth texture, and how far a pixel is faded into the distance

    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    sampler2D _CameraNormalsTexture;

    // x: the table's first entry in stops of screen luminance; y: 1 / its span in stops;
    // z: its last entry's index (Tone.Size - 1).
    float4 _RLToneRange;

    // A grey's change in stops (r, g, b) and the tint kept less one (w) at each entry (Tone.Size of them).
    float4 _RLToneTable[64];

    // The dusk and night tone (Tone.GroundTable, the row DuskTone): the same form over the same range,
    // drawn after the tone on everything but the sky (the depth at the far plane); _RLGroundTone 1
    // while there is one (unset 0: none, the pass as before).
    float4 _RLGroundTable[64];
    float _RLGroundTone;

    // 1 while the tone's own table is all 0 (TonePass.SetTable): pass 0 leaves the colour as it came.
    float _RLToneKeep;

    // The Quick settings' grade (Lighting/Grade.cs, TonePass.SetGrade), the last step of pass 0: x contrast, y 1 / gamma,
    // z saturation, w 1 while drawn (unset 0: none, the pass as before); the white balance's gains (rgb).
    float4 _RLGrade;
    float4 _RLGradeWarm;

    // x: the gain below the surroundings, y: above them (toward them), z: the lift in stops at black
    // (all x the strength and the day), w: 1 while drawn.
    float4 _RLDefinition;

    // The share of the gain below the surroundings trees and grass keep; their share of each block;
    // xy: a texel of the picture.
    float _RLDefTrees;
    sampler2D _RLDefThin;
    float4 _RLDefThinSize;

    // x: the surroundings' Gaussian in quarter texels (sigma), y: its taps a side, z: the step between them.
    float4 _RLDefBlur;
    float4 _RLDefBlurDir;

    // At a quarter size, r = the stops x the weight, g = the weight (not sky): each 4 x 4 block, and
    // the blocks blurred. b: the block's mean log2 depth (DEF_NO_DEPTH where it is all sky); blurred, the centre's own.
    sampler2D _RLDefNear;
    sampler2D _RLDefMean;

    // The near blocks by depth (Definition.DepthSigma / DepthKeep): the Gaussian's sigma in stops of depth, and the share of
    // the bilinear weights every block keeps whatever its depth.
    #define DEF_DEPTH_SIGMA 0.2
    #define DEF_DEPTH_KEEP 0.001
    // The surroundings by depth (Definition.AroundSigma): the blur's Gaussian over the blocks' log2 depth less the centre's.
    #define DEF_AROUND_SIGMA 1.0
    // A block with no ground: its depth, far from any real one (log2 of the depth is clamped to -14..30).
    #define DEF_NO_DEPTH 1000.0

    static const float3 Lum = float3(0.2126, 0.7152, 0.0722);

    float3 Toned(float3 c)
    {
        float y = dot(c, Lum);
        float x = saturate((log2(max(y, 1e-6)) - _RLToneRange.x) * _RLToneRange.y) * _RLToneRange.z;
        float k = min(floor(x), _RLToneRange.z - 1.0);
        int n = (int)k;
        float4 t = lerp(_RLToneTable[n], _RLToneTable[n + 1], x - k);
        float3 tint = clamp(log2(max(c, 1e-7) / max(y, 1e-7)), -8.0, 8.0);
        float3 o = c * exp2(t.rgb + t.w * tint);
        float have = dot(o, Lum);
        float want = y * dot(exp2(t.rgb), Lum);
        return have > 1e-12 ? o * (want / max(have, 1e-12)) : o;
    }

    // The Quick settings' grade on display-linear colour (Grade.Apply, number for number): warmth, saturation, then in
    // display values (a 2.2 power) the gamma and an S-curve round 0.5 that keeps 0 and 1 (on the part 0..1, the rest
    // passed on). Every power's base held above 0, both sides of the select finite (OpenGL's mix keeps the side not taken).
    #define GRADE_TINY 1e-10
    #define GRADE_DISPLAY 2.2

    float3 Graded(float3 c)
    {
        c *= _RLGradeWarm.rgb;
        float y = dot(c, Lum);
        c = max(y + (c - y) * _RLGrade.z, 0.0);
        float3 p = pow(max(c, GRADE_TINY), 1.0 / GRADE_DISPLAY);
        p = pow(max(p, GRADE_TINY), _RLGrade.y);
        float3 q = saturate(p);
        float3 low = 0.5 * pow(max(2.0 * q, GRADE_TINY), _RLGrade.x);
        float3 high = 1.0 - 0.5 * pow(max(2.0 - 2.0 * q, GRADE_TINY), _RLGrade.x);
        p = lerp(high, low, step(q, 0.4999999)) + (p - q);
        return pow(max(p, GRADE_TINY), GRADE_DISPLAY);
    }

    // The same through the dusk and night tone's table.
    float3 GroundToned(float3 c)
    {
        float y = dot(c, Lum);
        float x = saturate((log2(max(y, 1e-6)) - _RLToneRange.x) * _RLToneRange.y) * _RLToneRange.z;
        float k = min(floor(x), _RLToneRange.z - 1.0);
        int n = (int)k;
        float4 t = lerp(_RLGroundTable[n], _RLGroundTable[n + 1], x - k);
        float3 tint = clamp(log2(max(c, 1e-7) / max(y, 1e-7)), -8.0, 8.0);
        float3 o = c * exp2(t.rgb + t.w * tint);
        float have = dot(o, Lum);
        float want = y * dot(exp2(t.rgb), Lum);
        return have > 1e-12 ? o * (want / max(have, 1e-12)) : o;
    }

    // The day tone (Tone.ApplyDay): the table, as far as the colour takes it (Tone.DayTakes).
    float3 DayToned(float3 c, float keep)
    {
        float most = max(c.r, max(c.g, c.b));
        float least = min(c.r, min(c.g, c.b));
        float pure = (most - least) / max(most, 1e-5);
        float takes = (1.0 - smoothstep(0.35, 0.85, pure)) * (1.0 - smoothstep(0.90, 1.0, most)) * keep;
        float y = dot(c, Lum);
        float x = saturate((log2(max(y, 1e-6)) - _RLToneRange.x) * _RLToneRange.y) * _RLToneRange.z;
        float k = min(floor(x), _RLToneRange.z - 1.0);
        int n = (int)k;
        float4 t = lerp(_RLGroundTable[n], _RLGroundTable[n + 1], x - k);
        // What is cool of itself is not warmed (Tone.DayCool).
        t.rgb *= 1.0 - smoothstep(0.0, 0.15, (c.b - c.r) / max(most, 1e-5)) * saturate((t.r - t.b) / 0.1);
        float3 tint = clamp(log2(max(c, 1e-7) / max(y, 1e-7)), -8.0, 8.0);
        float3 o = c * exp2(t.rgb + t.w * tint);
        float have = dot(o, Lum);
        o = have > 1e-12 ? o * (y / max(have, 1e-12)) : o;
        return lerp(c, o, takes);
    }

    // The depth texture the right way up for a picture drawn upside down (Direct3D's flipped image effects).
    float2 DepthUv(float2 uv)
    {
        #if UNITY_UV_STARTS_AT_TOP
        if (_MainTex_TexelSize.y < 0.0)
            uv.y = 1.0 - uv.y;
        #endif
        return uv;
    }

    // The sky: nothing drawn, the depth as cleared (the far plane; reversed on Direct3D 11).
    float Ground(float2 uv)
    {
        float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, DepthUv(uv));
        #if defined(UNITY_REVERSED_Z)
        return raw > 1e-6 ? 1.0 : 0.0;
        #else
        return raw < 0.999999 ? 1.0 : 0.0;
        #endif
    }

    // How far the pixel is drawn into the sky at the horizon (the haze's own weight).
    float Hazed(float2 uv)
    {
        float2 at = DepthUv(uv);
        return saturate(_RLSkyLutBypass) * RLEdgeFaded(at, Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, at)));
    }

    // 1 with the camera up at the clouds' height and over it (CloudCover.Aloft): what covers the ground then is cloud.
    float _RLCloudsBelow;

    // How much of the pixel is cloud over the sky, shown through the picture.
    float Clouds(float2 uv)
    {
        float2 at = DepthUv(uv);
        float shown = RLCoverAt(at) * saturate(_RLCoverPicture) * saturate(_RLSkyLutBypass);
        UNITY_BRANCH
        if (shown > 0.0 && Ground(uv) > 0.5)
            shown *= max(saturate(_RLCloudsBelow), Hazed(uv));
        return shown;
    }

    float Stops(float3 c)
    {
        return log2(max(dot(c, Lum), 1e-6));
    }

    // A pixel's depth in stops (log2 of the linear eye depth), held finite whatever the depth's parameters (the sky's far
    // plane included: its weight is 0 wherever it is read).
    float DepthStops(float2 uv)
    {
        float z = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, DepthUv(uv)));
        return clamp(log2(max(z, 1e-4)), -14.0, 30.0);
    }

    // A block (_RLDefNear's texel) against a pixel's depth in stops: 1 at the same depth, a Gaussian of DEF_DEPTH_SIGMA away
    // from it; a sky block (no weight) 0.
    float DepthLike(float4 t, float own)
    {
        float dz = min(abs(t.b - own), 1e3);
        return exp(-0.5 * dz * dz / (DEF_DEPTH_SIGMA * DEF_DEPTH_SIGMA));
    }

    // The pixel's 4 x 4 blocks (_RLDefNear) as r = the stops x the weight, g = the weight: the four nearest blocks by their
    // bilinear weights (`plain`, as a bilinear read gives it) and those weights x the blocks' likeness in depth to the
    // pixel's own (`kept`); the surroundings (_RLDefMean, the same grid) at the same blocks by the same weights (`around`):
    // a block across a silhouette has its own surroundings, which a bilinear read would carry over the edge. See THE
    // DEFINITION BY DEPTH above.
    void NearBlocks(float2 uv, out float2 plain, out float2 kept, out float2 around)
    {
        float2 size = max(floor(abs(_MainTex_TexelSize.zw) / 4.0), 1.0);
        float2 q = uv * size - 0.5;
        float2 base = floor(q);
        float2 f = q - base;
        float own = DepthStops(uv);
        plain = 0.0;
        kept = 0.0;
        around = 0.0;
        float best = 0.0;
        float sum = 0.0;
        for (int k = 0; k < 4; k++)
        {
            float2 o = float2(k & 1, k >> 1);
            float2 at = clamp(base + o, 0.0, size - 1.0);
            float4 t = tex2Dlod(_RLDefNear, float4((at + 0.5) / size, 0.0, 0.0));
            float2 m = tex2Dlod(_RLDefMean, float4((at + 0.5) / size, 0.0, 0.0)).rg;
            float2 w2 = lerp(1.0 - f, f, o);
            float w = w2.x * w2.y;
            float like = DepthLike(t, own);
            best = max(best, like);
            plain += w * t.rg;
            kept += w * (like + DEF_DEPTH_KEEP) * t.rg;
            around += w * (like + DEF_DEPTH_KEEP) * m;
            sum += w * (like + DEF_DEPTH_KEEP);
        }
        // Within half a block of a silhouette none of the four may be at the pixel's depth (its own block mixed, the
        // bilinear neighbour across the edge): then the 3 x 3 blocks round its own, by likeness alone, as far as the four
        // fall short (none: all of them; one half alike or more: none, the four as they are).
        float ring = saturate(1.0 - 2.0 * best);
        UNITY_BRANCH
        if (ring > 0.0)
        {
            float2 centre = clamp(floor(uv * size), 0.0, size - 1.0);
            UNITY_UNROLL // the compiler warns on j % 3 and j / 3 in a loop it keeps
            for (int j = 0; j < 9; j++)
            {
                float2 at = clamp(centre + float2(j % 3, j / 3) - 1.0, 0.0, size - 1.0);
                float4 t = tex2Dlod(_RLDefNear, float4((at + 0.5) / size, 0.0, 0.0));
                float2 m = tex2Dlod(_RLDefMean, float4((at + 0.5) / size, 0.0, 0.0)).rg;
                float like = ring * DepthLike(t, own);
                kept += like * t.rg;
                around += like * m;
                sum += like;
            }
        }
        // A weighted mean (its g a share of ground, as a bilinear read gives it): sum >= DEF_DEPTH_KEEP x the bilinear weights.
        around /= max(sum, 1e-9);
    }

    // Pass 0: the tone, then the definition.
    float4 frag(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, i.uv);
        // Under the dusk and night tone with the tone's own table all 0 (the night: TonePass.SetGround) the
        // colour as it came, to the bit (Toned's luminance step is a float's last place off 1 there), so the
        // sky's pixels are exactly what they were without the pass; unset 0: Toned as before.
        float3 o = c.rgb;
        UNITY_BRANCH
        if (_RLToneKeep < 0.5)
            o = Toned(c.rgb);
        float clouds = Clouds(i.uv);
        o = lerp(o, c.rgb, clouds * smoothstep(0.2, 0.45, dot(c.rgb, Lum)));
        UNITY_BRANCH
        if (_RLGroundTone > 0.5)
        {
            if (Ground(i.uv) > 0.5)
            {
                UNITY_BRANCH
                if (_RLGroundTone > 1.5)
                    o = DayToned(o, (1.0 - Hazed(i.uv)) * (1.0 - clouds));
                else
                    o = GroundToned(o);
            }
        }
        UNITY_BRANCH
        if (_RLDefinition.w > 0.5)
        {
            float2 near, kept, around;
            NearBlocks(i.uv, near, kept, around);
            // kept.g >= DEF_DEPTH_KEEP x near.g: finite on both sides of the select (OpenGL's mix keeps the side not taken).
            float d = near.g > 1e-3 && around.g > 1e-3 ? clamp(kept.r / max(kept.g, 1e-9) - around.r / max(around.g, 1e-3), -6.0, 6.0) : 0.0;
            float dark = _RLDefinition.x * lerp(1.0, _RLDefTrees, saturate(tex2D(_RLDefThin, DepthUv(i.uv)).r * 2.0));
            float change = (d < 0.0 ? dark * d : _RLDefinition.y * d) + _RLDefinition.z * (1.0 - saturate(dot(o, Lum)));
            o *= exp2(change * Ground(i.uv) * (1.0 - Hazed(i.uv)) * (1.0 - clouds));
        }
        UNITY_BRANCH
        if (_RLGrade.w > 0.5)
            o = Graded(o);
        return float4(o, c.a);
    }

    // Pass 1: a quarter-size texel from the 4 x 4 below it: the toned stops x (not sky), (not sky), and the depth's
    // stops x (not sky).
    float4 fragDown(v2f_img i) : SV_Target
    {
        float3 sum = 0.0;
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                float2 uv = i.uv + (float2(x, y) - 1.5) * abs(_MainTex_TexelSize.xy);
                float w = Ground(uv);
                sum += float3(w * Stops(Toned(tex2Dlod(_MainTex, float4(uv, 0.0, 0.0)).rgb)), w, w * DepthStops(uv));
            }
        }
        float depth = sum.g > 1e-3 ? sum.b / max(sum.g, 1e-3) : DEF_NO_DEPTH;
        return float4(sum.rg / 16.0, depth, 1.0);
    }

    // Pass 3: trees and grass's share of each 4 x 4 block, before the final pass: the normals' alpha
    // under a half (Indirect.shader's thin), on the picture's own pixels (the same way up as the depth).
    float4 fragThin(v2f_img i) : SV_Target
    {
        float2 centre = i.pos.xy * 4.0 * _RLDefThinSize.xy;
        float sum = 0.0;
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                float2 uv = centre + (float2(x, y) - 1.5) * _RLDefThinSize.xy;
                sum += tex2Dlod(_CameraNormalsTexture, float4(uv, 0.0, 0.0)).a < 0.5 ? Ground(uv) : 0.0;
            }
        }
        return sum / 16.0;
    }

    // Pass 2: the Gaussian along _RLDefBlurDir (quarter texels), each tap also weighed by its depth against the centre's
    // (DEF_AROUND_SIGMA stops; a sky block 0); r and g blurred, b the centre's depth carried through.
    float4 fragBlur(v2f_img i) : SV_Target
    {
        float2 step = _RLDefBlurDir.xy * _MainTex_TexelSize.xy * _RLDefBlur.z;
        float k = -0.5 / max(_RLDefBlur.x * _RLDefBlur.x, 1e-4);
        float3 centre = tex2Dlod(_MainTex, float4(i.uv, 0.0, 0.0)).rgb;
        float2 sum = centre.rg;
        float total = 1.0;
        float kz = -0.5 / (DEF_AROUND_SIGMA * DEF_AROUND_SIGMA);
        for (int t = 1; t <= 24; t++)
        {
            if (t > (int)_RLDefBlur.y)
                break;
            float r = t * _RLDefBlur.z;
            float w = exp(k * r * r);
            float3 a = tex2Dlod(_MainTex, float4(i.uv + t * step, 0.0, 0.0)).rgb;
            float3 b = tex2Dlod(_MainTex, float4(i.uv - t * step, 0.0, 0.0)).rgb;
            float da = min(abs(a.b - centre.b), 1e3);
            float db = min(abs(b.b - centre.b), 1e3);
            float wa = w * exp(kz * da * da);
            float wb = w * exp(kz * db * db);
            sum += wa * a.rg + wb * b.rg;
            total += wa + wb;
        }
        return float4(sum / total, centre.b, 1.0);
    }
    ENDCG

    SubShader
    {
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragDown
            #pragma target 3.5
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragBlur
            #pragma target 3.5
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragThin
            #pragma target 3.5
            ENDCG
        }
    }
}
