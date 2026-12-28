// Real Light's shade by pixel: what the surfaces round each point hide of its sky, and the light
// they throw onto it in its place -- dark corners and one bounce -- added into the light buffer
// before the game's final pass (Lighting/IndirectLight.cs). Every surface shader of the game
// finishes with colour = (light buffer + ambient(vertex normal)) x albedo, so whatever is added
// here reaches roads, terrain, trees, props, vehicles and buildings alike, per pixel (the bench,
// 10-24). Forward-drawn things (water, glass, particles) keep the ambient probe alone.
//
// Horizon-based, after GTAO (Jimenez, Wu, Pesce, Jarabo, "Practical Realtime Strategies for
// Accurate Indirect Occlusion", 2016): a few slices round the view direction, each marched both
// ways on the screen; the cosine-weighted share of the slice that each nearer surface raises the
// horizon over (GTAO's arc integral) loses the open land's light from that direction -- the sky's
// or the ground's, as Real Light's light model has them -- and gets that surface's own light
// instead: the sun in the light buffer where it stands plus its ambient, times an albedo
// (horizon-based indirect lighting, Mayaux 2018). It starts from the open land's probe, so the
// screen's own buildings hide the sky, not the "Buildings" canyon average (which the probe keeps
// for what is drawn without the light buffer). An open wall over open ground changes by little
// (the ground it sees is what the model assumed), a canyon street loses its sky to the walls, a
// wall's foot by sunlit ground gets its warmth.
//
// Units are the shader's own: light x albedo is the radiance a surface sends (Unity leaves out
// the 1/pi), so a hidden share s of the hemisphere changes the light by s x (theirs - the sky's).
//
// The bounce's real colour (step 11b): the light pre-pass has no albedo, so "theirs" was a guess
// (one albedo for walls, one for the ground). The picture the final pass drew -- light x the real
// albedo, the game's reflections and lit windows with it, this pass's own change in it -- is kept
// at half size with its depth after each frame (pass 3, IndirectLight's history), and each surface
// the gather meets is found there again through the last frame's camera (as Godot's SSIL reads the
// last frame, after Intel's ASSAO); where the last frame did not see it (off its screen, another
// surface at that depth) the guess stands. Fed back each frame, the bounce gathers its further
// bounces too (each times an albedo: it settles).
//
// The sky hidden beyond the screen (step 11d): the screen knows only what it shows within its
// reach -- seen from above, a street's walls are the rows' roofs, and the far rows hide nothing.
// The city's height field (HeightField.cginc: the terrain and every building) gives each point its
// horizon all round out to CITY_REACH (horizon mapping, Max 1988), the sky it hides counted as the
// screen counts it (cosine-weighted over the point's own hemisphere); where that hides more sky
// than the screen found, the rest is hidden too and gets the light of a wall facing back (the
// screen's "unseen"). The two are not summed: the one that hides more stands.

Shader "RealLight/Indirect"
{
SubShader
{
ZTest Always ZWrite Off Cull Off

CGINCLUDE
#include "UnityCG.cginc"
#include "HeightField.cginc"

// The slices round the view and the city's directions: High's and Ultra's (pass 0), and the lighter gather's (pass 6,
// ShadeByPixelSlices 2, the Medium tier 2026-12-23): half the rays each way, the noise and the blur the same.
#define SLICES 4
#define SLICES_LIGHT 2
#define STEPS 8

// The city's height field: the directions round each point, the steps along each (from two of its
// texels, spaced evenly in log out to the reach, metres).
#define CITY_AZIMUTHS 8
#define CITY_AZIMUTHS_LIGHT 4
#define CITY_STEPS 10
#define CITY_REACH 400.0

sampler2D_float _CameraDepthTexture;
sampler2D _CameraNormalsTexture;
sampler2D _RLLightCopy;
sampler2D _RLIndirectRaw;
// The bent normal (step 12, BentNormals): the open directions' mean in the gather's result, world space
// (its length is the open share's, 2/3 for a whole open hemisphere; zero where none is drawn); the same
// blur, its own texture.
sampler2D _RLBentRaw;

float4 _RLAmb[9];        // the ambient probe the surfaces get (ShadeSH9's polynomial, rgb)
float4 _RLBase[9];       // the open land's probe: the light the shade by pixel starts from
float4 _RLSkyRadiance;   // the open land's sky as radiance: uniform part (rgb; w: the overcast's share of it),
float4 _RLSkyToward;     // its rise toward the sun (x the level cosine to it),
float4 _RLGroundRadiance;// and the ground's
float4 _RLSunLevel;      // xy: the sun's level direction (world x, z)
float4 _RLIndirect;      // x: reach (m), y: most reach (share of the picture's height), z: least rise over the surface (sine), w: strength
float _RLLightLdr;       // 1: the light buffer holds exp2(-light) (a camera without HDR)
float4 _RLWallAlbedo;
float4 _RLGroundAlbedo;
float4 _RLSunLight;      // rgb: the sun as it lands in the light buffer on a surface square to it; w: what a shadow lets through
float4 _RLSunToward;     // xyz: toward the sun (world); w: 1 to light the faces the screen cannot show with it
float4 _RLAureole;       // the sky round the sun as the lighting pass draws it (SunLight.shader): rgb, w its wrap
float4 _RLAureoleDir;    // xyz: toward the sun (world), the day through
// The sun as a cone the close surfaces hide part of: x its share (the gather's: the larger of the share cloud
// spreads -- SunLight.shader's _RLWideSun.x, which the lighting pass alone reads -- and the Creases in sunlight
// row's, never their sum), y the half angle (radians), z how far a surface hides it (m), w how deep one is (m).
float4 _RLGatherSun;
float4 _RLShine;         // w > 0.5: the light buffer's alpha holds the highlight by material over light + probe (SunLight.shader)
float4 _RLBlurDir;
// The bent normal's switch: x its share of the change (0 off, the row's by default), y the bench's
// variant (0: the probe's step from the normal to the bent normal; 1: the same times the open share).
float4 _RLBent;
float _RLIndirectDebug;

// The sizes, in pixels (xy) and their inverse (zw): the camera's picture, and the gather's and the
// blur's target -- the same, or half each way (the Performance presets' Medium). Set by
// IndirectLight, not read from _ScreenParams: what that holds while a smaller target is drawn is the
// engine's business. Reach and steps stay in the picture's pixels, so half size gathers the same
// metres from a quarter of the points; the composite brings it back to every pixel by depth.
float4 _RLFullSize;
float4 _RLGatherSize;

// The bounce's real colour: the last frame's picture (rgb) and depth (a, metres ahead) at half
// size, its camera (world to its own space, z ahead; its projection's _m00, _m11), and x: 1 when
// the history is the last frame's of this camera, y: the depth's tolerance (a share).
sampler2D _RLBounceHistory;
sampler2D _RLColourHalf;
float4x4 _RLPrevWorldToView;
float4 _RLPrevProj;
float4 _RLBounce;
float4 _RLHistorySize;   // xy: the history's size in pixels, zw: 1 / that

// The visibility bitmask (step 11b): the thickness taken behind each surface the gather meets, in
// metres along the view -- x a solid one's (a huge one: infinite, the horizon as it was), y a thin
// one's. Thin: the normals' alpha under a half, which the game's trees write 0 (Custom/Trees/Default
// and Group), its wires their coverage; its grass writes no alpha at all (Custom/Decoration/Default's
// normals pass is ColorMask RGB: a grass pixel keeps the ground's alpha under it, 2026-11-14); every
// other surface shader writes its specular power there, at least 1 (dumped 2026-10-25). z: an OVERHANG's
// depth (0 off: every solid surface infinite, as before 2026-11-19): a solid surface standing over
// OVERHANG_CLEAR above the city's height field (the terrain and the buildings) -- a sign, a gantry, a bridge's
// deck, an elevated road, a prop -- has nothing solid under it, so the street below sees the sky past it.
// Infinite there, the road under a sign or a bridge lost the sky on every slice that crossed it: black under
// the Cinematic look's bright shade (the author, 2026-11-19).
float4 _RLThickness;
#define OVERHANG_CLEAR 1.0

// How deep behind a solid surface at q (world normal ns) the gather takes it, metres along the view: the solid
// depth, or the overhang's where q stands over OVERHANG_CLEAR above the city's height field -- read inside the
// surface (a texel and a half against its level normal: a wall reads its own building's top, not the street
// beside it), on the near map only (its 2 m texels; the whole map's 8.4 m ones would read past a narrow building).
float SolidDepth(float3 q, float3 ns)
{
	float deep = _RLThickness.x;
	[branch]
	if (_RLThickness.z > 0.0 && _RLCity.x > 0.5 && RLCityNearWeight(RLCityUv(q.xz, _RLCityNearMap)) >= 1.0)
	{
		float level = dot(ns.xz, ns.xz);
		float2 inward = level > 1e-4 ? -ns.xz * rsqrt(level) * (1.5 * _RLCityNearMap.w) : float2(0.0, 0.0);
		float top = RLCityHeightTexel(q.xz + inward);
		deep = top > CITY_NOTHING + 1.0 && q.y > top + OVERHANG_CLEAR ? _RLThickness.z : deep;
	}
	return deep;
}

// The depth pyramid (the row ShadeByPixelFast, off by default): the gather's far steps read a coarse level of
// the view depth instead of the full-size depth and normals, so their reads stay in cache (as Intel's XeGTAO,
// MIT: the level by the sample's distance from the pixel in pixels, log2 of it less an offset; a 2 x 2 filter
// weighted toward the farthest depth, so an edge does not get a mid-depth occluder no surface has). Levels 1-4
// (half, quarter, eighth, sixteenth of the picture each way), RFloat: the depth ahead in metres, NEGATIVE where
// the texel is thin (every pixel it covers thin: the normals' alpha under a half). x: 1 on; y: the bench's bias
// (levels coarser by it); z: the offset (log2 pixels); w: the coarsest level. Off (x 0): level 0 everywhere,
// today's reads exactly.
sampler2D_float _RLDepthMip1;
sampler2D_float _RLDepthMip2;
sampler2D_float _RLDepthMip3;
sampler2D_float _RLDepthMip4;
sampler2D_float _RLDepthMipSrc;
float4 _RLDepthMips;
float4 _RLDepthMipDst;   // the level being drawn: xy its size in texels, zw 1 / that
// The gather's noise turned by the frame (the same row, only while Real Light's anti-aliasing runs; else 0):
// the pattern moves and the anti-aliasing averages it, as the contact shadows' does.
float _RLNoiseFrame;

// The most light the history keeps (shader units: the noon sun on a white wall is ~20).
#define HISTORY_MOST 1000.0

// A number in every channel, not an infinity or a NaN -- told by its bits: the compiler may fold
// away a comparison only a NaN fails.
bool Finite(float4 c)
{
	return all((asuint(c) & 0x7F800000u) != 0x7F800000u);
}

// Every channel that is no number (NaN, infinity) made 0, by integer arithmetic on its bits. Unity 5.6's OpenGL
// translation writes a select as mix(0, c, b), and a NaN times 0 is a NaN: a value going into a select must be a number
// on BOTH sides. Not by a mask made from a comparison either: the compiler folds that back into a select (2026-12-05);
// this mask it cannot (0x7F800000 - the exponent is 0 only for no number).
float4 ZeroNonFinite(float4 c)
{
	uint4 m = min(0x7F800000u - (asuint(c) & 0x7F800000u), 1u) * 0xFFFFFFFFu;
	return asfloat(asuint(c) & m);
}

// c where every channel is a number, else 0.
float4 KeepFinite(float4 c)
{
	return Finite(c) ? ZeroNonFinite(c) : float4(0.0, 0.0, 0.0, 0.0);
}

// The probe's polynomial at n (ShadeSH9).
#define SH_LIGHT(c, n) (c[0].rgb + c[1].rgb * n.y + c[2].rgb * n.z + c[3].rgb * n.x + c[4].rgb * (n.x * n.y) + c[5].rgb * (n.y * n.z) + c[6].rgb * (3.0 * n.z * n.z - 1.0) + c[7].rgb * (n.x * n.z) + c[8].rgb * (n.x * n.x - n.y * n.y))

// The open land's sky as radiance from world direction w, brighter toward the sun (below the
// horizon the open land is _RLGroundRadiance). Not the probe turned back into radiance: the
// walls-across lobe and the band-2 terms ring when inverted (x4), and a deep canyon's shaded wall
// went negative. The overcast's share takes the CIE overcast sky's shape, (1 + 2 sin h) / 3 of the
// zenith: as a factor on the uniform sky of the same level light, 3/7 + 6/7 sin h (its mean over
// the hemisphere by the cosine is 1) -- what a building low across the street hides is the dim part.
float3 SkyRadiance(float3 w)
{
	float u = dot(w.xz, _RLSunLevel.xy);
	float rise = 1.0 + _RLSkyRadiance.w * (6.0 / 7.0 * saturate(w.y) - 4.0 / 7.0);
	return max(_RLSkyRadiance.rgb * rise + _RLSkyToward.rgb * u, 0.2 * _RLSkyRadiance.rgb);
}

// The sun and the aureole on a face the screen cannot show -- the side of what stands in reach that
// turns toward the pixel while its far side shows (a row seen from behind, an overhang's underside),
// facing n. The probe gives such a face the shade alone; a row across a street has its sunlit face
// toward the street. Whether the sun reaches it: the city's shadow heights at the face, found along
// the way there (start .. start + way x dist) as the first texel the height field rises over the
// line; the share of it lit as the pixel (its normal's height ny) sees it. None where no heights are
// built (the shade alone, as before).
float3 UnseenSun(float3 start, float3 way, float dist, float3 n, float ny)
{
	float cosL = dot(n, _RLSunToward.xyz);
	float wrapped = saturate((cosL + _RLAureole.w) / (1.0 + _RLAureole.w));
	// The aureole is sky: none on a face turned down.
	float3 light = _RLSunLight.rgb * max(cosL, 0.0) + _RLAureole.rgb * (wrapped * wrapped * saturate(n.y * 2.0 + 1.0));
	float lit = 0.0;
	[branch]
	if (_RLSunToward.w > 0.5 && max(light.r, max(light.g, light.b)) > 0.0 && _RLCity.x > 0.5 && _RLCitySun.w > 0.5)
	{
		// The first of 8 steps under the height field, then halved down three times; none (the line
		// passes over what it reaches: a roof seen from above it) -- no face toward the pixel.
		// 2026-12-12 (0.1.3, the same result for fewer reads): the walk stops at that first step, and
		// with none found nothing more is read (HLSL's && does not short-circuit: the old test read all
		// 8 heights every time, and the halving and the face's 3 reads ran for a result thrown away).
		// This function was ~60% of the gather by day in game (Dynamic Resolution 200%).
		float found = -1.0;
		[loop]
		for (int k = 1; k <= 8; k++)
		{
			float3 at = start + way * (dist * k / 8.0);
			if (RLCityHeightTexel(at.xz) > at.y + 0.25)
			{
				found = k;
				break;
			}
		}
		[branch]
		if (found > 0.0)
		{
			float lo = max(found - 1.0, 0.0) / 8.0, hi = found / 8.0;
			[unroll]
			for (int b = 0; b < 3; b++)
			{
				float mid = 0.5 * (lo + hi);
				float3 at = start + way * (dist * mid);
				bool under = RLCityHeightTexel(at.xz) > at.y + 0.25;
				lo = under ? lo : mid;
				hi = under ? mid : hi;
			}
			float3 face = start + way * (dist * hi);
			// The face as the pixel sees it: from its foot (the ground a texel and a half off it, toward
			// the pixel) to its top (the height field there), lit above the sun's shadow height at its
			// foot -- each band by the light it sends the pixel, by its elevation e from there: a wall
			// takes d(sin e), level ground d(-cos e) (a slice of the projected solid angle).
			float texel = RLCityTexel(face.xz);
			float2 back = -way.xz * rsqrt(max(dot(way.xz, way.xz), 1e-8));
			float2 foot = face.xz + back * (1.5 * texel);
			float top = RLCityHeightTexel(face.xz);
			float bottom = min(RLCityHeightTexel(foot), top - 1.0);
			float shade = clamp(RLCitySunHeight(foot), bottom, top);
			float across = max(length(face.xz - start.xz), 0.5);
			float3 e = atan2(float3(bottom, shade, top) - start.y, across);
			float level = saturate(abs(ny));
			float3 weight = (1.0 - level) * sin(e) - level * cos(e);
			lit = saturate((weight.z - weight.y) / max(weight.z - weight.x, 1e-4));
		}
		light = found > 0.0 ? light : 0.0;
	}
	return _RLSunToward.w > 0.5 && _RLCity.x > 0.5 && _RLCitySun.w > 0.5 ? light * lerp(_RLSunLight.w, 1.0, lit) : 0.0;
}

struct v2f
{
	float4 pos : SV_POSITION;
};

v2f vert(float4 v : POSITION)
{
	v2f o;
	o.pos = float4(v.xy, 0.5, 1.0);
	return o;
}

float RawDepth(float2 uv)
{
	return tex2Dlod(_CameraDepthTexture, float4(uv, 0.0, 0.0)).r;
}

// The world normal from the normals buffer's texel, without its 8-bit offset (as RealLight/SunLight).
float3 NormalOf(float3 texel)
{
	float3 n = texel * 2.0 - 1.0;
	n = (abs(n) > 1.5 / 255.0) * n;
	return normalize(n + float3(0.0, 1e-6, 0.0));
}

float3 WorldNormal(float2 uv)
{
	return NormalOf(tex2Dlod(_CameraNormalsTexture, float4(uv, 0.0, 0.0)).rgb);
}

// The camera's own space (x right, y up, z ahead: unity_CameraToWorld's) at this screen point and
// depth. The camera draws its buffers flipped into textures, so v runs up the picture as y does.
float3 ViewPos(float2 uv, float depth)
{
	return float3((uv * 2.0 - 1.0) / float2(unity_CameraProjection._m00, unity_CameraProjection._m11) * depth, depth);
}

// The light a surface the gather met sends (light x albedo): the last frame's picture where that
// frame saw this very surface (the same depth along its own view, within _RLBounce.y), else the
// guess -- the light buffer here plus the probe, times the albedo of its kind.
float3 Theirs(float2 uvs, float depth, float3 guess)
{
	float3 world = mul(unity_CameraToWorld, float4(ViewPos(uvs, depth), 1.0)).xyz;
	float3 pv = mul(_RLPrevWorldToView, float4(world, 1.0)).xyz;
	float2 uvp = float2(_RLPrevProj.x, _RLPrevProj.y) * pv.xy / max(pv.z, 1e-4) * 0.5 + 0.5;
	float4 h = tex2Dlod(_RLBounceHistory, float4(uvp, 0.0, 0.0));
	bool seen = _RLBounce.x > 0.5 && pv.z > 0.0 && all(uvp > 0.0) && all(uvp < 1.0) && abs(h.a - pv.z) < _RLBounce.y * pv.z;
	return seen ? h.rgb : guess;
}

// Interleaved gradient noise (Jimenez 2014): the slices' turn and the steps' offset by pixel.
float Noise(float2 pixel)
{
	return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

// The depth pyramid at a level 1-4 (signed: negative where thin), its texel under uv.
float DepthMip(int level, float2 uv)
{
	float4 at = float4(uv, 0.0, 0.0);
	float m;
	[branch]
	if (level <= 1)
		m = tex2Dlod(_RLDepthMip1, at).r;
	else if (level == 2)
		m = tex2Dlod(_RLDepthMip2, at).r;
	else if (level == 3)
		m = tex2Dlod(_RLDepthMip3, at).r;
	else
		m = tex2Dlod(_RLDepthMip4, at).r;
	return m;
}

// One texel of a pyramid level from the four it covers (depths ahead d, solid 1 / thin 0 in s): the depths
// weighted by how far each lies in front of the farthest, against the gather's reach (_RLIndirect.x): whole
// within 40% of the reach, none from the whole reach on -- so a step across an edge keeps the background's
// depth rather than a mid-depth no surface has, while a slope or a wall seen aslant averages as it is.
// Thin only where all four are.
float DepthDown(float4 d, float4 s)
{
	float farthest = max(max(d.x, d.y), max(d.z, d.w));
	float4 w = saturate(1.0 - max(farthest - d - 0.4 * _RLIndirect.x, 0.0) / (0.6 * _RLIndirect.x));
	float depth = dot(d, w) / max(dot(w, float4(1.0, 1.0, 1.0, 1.0)), 1e-6);
	return max(max(s.x, s.y), max(s.z, s.w)) > 0.5 ? depth : -depth;
}

// Pass 4: the pyramid's first level (half the picture each way) from the depth and the normals' alpha.
float4 fragDepthFirst(v2f i) : SV_Target
{
	float2 uv = i.pos.xy * _RLDepthMipDst.zw;
	float2 q = 0.25 * _RLDepthMipDst.zw;
	float2 uv0 = uv - q, uv1 = uv + float2(q.x, -q.y), uv2 = uv + float2(-q.x, q.y), uv3 = uv + q;
	float4 d = float4(LinearEyeDepth(RawDepth(uv0)), LinearEyeDepth(RawDepth(uv1)), LinearEyeDepth(RawDepth(uv2)), LinearEyeDepth(RawDepth(uv3)));
	float4 s = float4(tex2Dlod(_CameraNormalsTexture, float4(uv0, 0.0, 0.0)).a, tex2Dlod(_CameraNormalsTexture, float4(uv1, 0.0, 0.0)).a,
	                  tex2Dlod(_CameraNormalsTexture, float4(uv2, 0.0, 0.0)).a, tex2Dlod(_CameraNormalsTexture, float4(uv3, 0.0, 0.0)).a);
	return DepthDown(d, step(0.5, s)).xxxx;
}

// Pass 5: each further level from the one before (_RLDepthMipSrc).
float4 fragDepthNext(v2f i) : SV_Target
{
	float2 uv = i.pos.xy * _RLDepthMipDst.zw;
	float2 q = 0.25 * _RLDepthMipDst.zw;
	float4 m = float4(tex2Dlod(_RLDepthMipSrc, float4(uv - q, 0.0, 0.0)).r, tex2Dlod(_RLDepthMipSrc, float4(uv + float2(q.x, -q.y), 0.0, 0.0)).r,
	                  tex2Dlod(_RLDepthMipSrc, float4(uv + float2(-q.x, q.y), 0.0, 0.0)).r, tex2Dlod(_RLDepthMipSrc, float4(uv + q, 0.0, 0.0)).r);
	return DepthDown(abs(m), step(0.0, m)).xxxx;
}

// GTAO's arc integral: the cosine-weighted share of a slice from the view direction to the angle
// h in it, the normal at angle n (signed by the side, so a span is Arc(b) - Arc(a)).
float Arc(float h, float n, float cosN, float sinN)
{
	return sign(h) * 0.25 * (cosN + 2.0 * h * sinN - cos(2.0 * h - n));
}

// The angle in the slice [lo, hi] at which the cosine-weighted arc reaches the share m of its measure
// (arcLo + m arcWhole): two Newton steps from the even guess. Arc's slope is |sin h| cos(h - n).
float BentAngle(float m, float lo, float hi, float arcLo, float arcWhole, float n, float cosN, float sinN)
{
	float target = arcLo + m * arcWhole;
	float h = lerp(lo, hi, m);
	[unroll]
	for (int it = 0; it < 2; it++)
	{
		float slope = max(abs(sin(h)) * cos(h - n), 0.05);
		h = clamp(h - (Arc(h, n, cosN, sinN) - target) / slope, lo, hi);
	}
	return h;
}

// The visibility bitmask (Therrien, Levesque, Gilet, "Screen Space Indirect Lighting with
// Visibility Bitmask", The Visual Computer 2023): each slice's half-circle cut into 32 sectors, a
// sector hidden once a surface covers it; a surface covers the angles from its front to a point
// its thickness behind it along the view. Buildings, terrain, roads stay solid (the thickness
// infinite: a roof seen over a street hides the wall under it, which the screen does not show);
// a tree is a few metres deep, so the light passes behind it. Here the sectors are equal shares of
// the slice's COSINE-WEIGHTED measure (GTAO's arc integral), so a count of sectors is a share of
// light at once. SM 4 has no countbits.
uint Popcount(uint x)
{
	x = x - ((x >> 1) & 0x55555555u);
	x = (x & 0x33333333u) + ((x >> 2) & 0x33333333u);
	x = (x + (x >> 4)) & 0x0F0F0F0Fu;
	return (x * 0x01010101u) >> 24;
}

// The sectors from share a to share b of the slice (0..1), each set when covered over half.
uint Sectors(float a, float b)
{
	uint lo = (uint)clamp(round(a * 32.0), 0.0, 32.0);
	uint hi = (uint)clamp(round(b * 32.0), 0.0, 32.0);
	uint upper = hi >= 32u ? 0xFFFFFFFFu : (1u << hi) - 1u;
	uint lower = lo >= 32u ? 0xFFFFFFFFu : (1u << lo) - 1u;
	return upper & ~lower;
}

// The sectors of the slice [lo, hi] that look above the world's horizon: its height goes through 0
// upward at angle "zero" and stays above for half a turn.
uint SkySectors(float lo, float hi, float zero, float arcLo, float arcWhole, float n, float cosN, float sinN)
{
	uint mask = 0u;
	[unroll]
	for (int k = -1; k <= 1; k++)
	{
		float from = max(lo, zero + 2.0 * UNITY_PI * k);
		float to = min(hi, zero + UNITY_PI + 2.0 * UNITY_PI * k);
		if (to > from)
			mask |= Sectors((Arc(from, n, cosN, sinN) - arcLo) / arcWhole, (Arc(to, n, cosN, sinN) - arcLo) / arcWhole);
	}
	return mask;
}

// The sky the city's height field hides from a world point and its normal (a share of the light the
// point's whole hemisphere would give, as the gather's), and what it changes of the light: a wall
// facing back, lit by the probe, in that sky's place. The point first taken off its own building
// (a texel and a half of its map along its level normal, half a metre up). Per direction the band
// from the level to its horizon h, weighted by the cosine to n: (2 / K) max(0, a (h/2 + sin 2h / 4)
// + n.y sin^2 h / 2), a the normal's level part along the direction.
float CityHidden(float3 pw, float3 nw, float turn, float offset, const int azimuths, out float3 change, out float3 hiddenDir)
{
	change = 0.0;
	hiddenDir = 0.0;
	float hidden = 0.0;
	float texel = RLCityTexel(pw.xz);
	float2 nh = nw.xz;
	float3 start = pw + float3(nh.x, 0.0, nh.y) * (1.5 * texel) + float3(0.0, 0.5, 0.0);
	float first = 2.0 * texel;
	float ratio = log2(CITY_REACH / first) / CITY_STEPS;

	[loop]
	for (int k = 0; k < azimuths; k++)
	{
		float phi = (k + turn) * (2.0 * UNITY_PI / azimuths);
		float2 d = float2(cos(phi), sin(phi));
		float a = dot(nh, d);
		float rise = 0.0, at = 0.0;

		[loop]
		for (int j = 0; j < CITY_STEPS; j++)
		{
			float dist = first * exp2((j + offset) * ratio);
			float r = (RLCityHeightTexel(start.xz + d * dist) - start.y) / dist;
			at = r > rise ? dist : at;
			rise = max(rise, r);
		}

		float h = atan(rise);
		float s = sin(h);
		float share = max(0.0, a * (h * 0.5 + sin(2.0 * h) * 0.25) + nw.y * s * s * 0.5) * (2.0 / azimuths);
		float3 w = float3(d.x * cos(h * 0.5), sin(h * 0.5), d.y * cos(h * 0.5));
		hidden += share;
		hiddenDir += share * w;
		// The wall that raises the horizon faces back along d, with the sun on it where it gets any
		// (half way up what the point sees of it).
		// A branch, not ?: (HLSL works out both sides of ?:, so the walk ran for every direction; 2026-12-12).
		float3 sun = 0.0;
		[branch]
		if (rise > 0.0)
			sun = UnseenSun(start, float3(d.x, 0.5 * rise, d.y), at, float3(-d.x, 0.0, -d.y), nw.y);
		change += share * (_RLWallAlbedo.rgb * (SH_LIGHT(_RLAmb, -w) + sun) - SkyRadiance(w));
	}

	return hidden;
}

// rgb: what the surfaces in reach change of the pixel's light (theirs in place of the sky's, by
// the share each hides); a: the share of the hemisphere left open.
// The gather's two results: the change and open share, and the bent normal (world, unnormalised).
struct GatherOut
{
	float4 indirect : SV_Target0;
	float4 bent : SV_Target1;
};

// slices, azimuths: compile-time constants from each pass's own fragment function (inlined, so each unrolls its own).
float4 Gather(v2f i, const int slices, const int azimuths, out float4 bent)
{
	float2 uv = i.pos.xy * _RLGatherSize.zw;
	float raw = RawDepth(uv);
	float4 result = float4(0.0, 0.0, 0.0, 1.0);
	bent = 0.0;
	if (Linear01Depth(raw) < 0.9999)
	{
		float depth = LinearEyeDepth(raw);
		float3 p = ViewPos(uv, depth);
		float3 v = normalize(-p);
		float3 n = normalize(mul((float3x3)unity_WorldToCamera, WorldNormal(uv)));
		float reach = clamp(_RLIndirect.x / (depth / unity_CameraProjection._m11) * 0.5 * _RLFullSize.y, 2.0, _RLIndirect.y * _RLFullSize.y);
		float turn = Noise(i.pos.xy + 5.588 * _RLNoiseFrame);
		float offset = Noise(i.pos.yx + 23.0 + 5.588 * _RLNoiseFrame);
		float3 sum = 0.0;
		// The bent normal's sum (camera space): each open sector's direction, weighted as its arc's measure.
		float3 bentCam = 0.0;
		float open = 0.0, whole = 0.0, skyHidden = 0.0;
		// The sun spread by cloud (or, as a look, by the Creases in sunlight row), as a cone round its direction:
		// what of it each slice's chord sees.
		bool wide = _RLGatherSun.x > 0.0;
		float3 sunView = mul((float3x3)unity_WorldToCamera, _RLAureoleDir.xyz);
		float coneOpen = 0.0, coneWhole = 0.0;
		float vy = mul((float3x3)unity_CameraToWorld, v).y;
		// Where the way to a face the screen cannot show starts: the pixel taken off its own building
		// (a texel and a half of the city's map along its level normal, half a metre up), as CityHidden.
		float3 nWorld = WorldNormal(uv);
		float3 pWorld = mul(unity_CameraToWorld, float4(p, 1.0)).xyz;
		float3 start = pWorld + float3(nWorld.x, 0.0, nWorld.z) * (1.5 * RLCityTexel(pWorld.xz)) + float3(0.0, 0.5, 0.0);

		[unroll]
		for (int s = 0; s < slices; s++)
		{
			float phi = (s + turn) * UNITY_PI / slices;
			float2 dir = float2(cos(phi), sin(phi));
			float3 ortho = normalize(float3(dir, 0.0) - dot(float3(dir, 0.0), v) * v);
			float3 axis = cross(ortho, v);
			float3 np = n - axis * dot(n, axis);
			float len = length(np);
			float na = atan2(dot(np, ortho), dot(np, v));
			float cosN = cos(na), sinN = sin(na);
			float hiEdge = na + UNITY_PI * 0.5, loEdge = na - UNITY_PI * 0.5;
			float arcLo = Arc(loEdge, na, cosN, sinN);
			float arcWhole = max(Arc(hiEdge, na, cosN, sinN) - arcLo, 1e-6);
			float zero = atan2(-vy, mul((float3x3)unity_CameraToWorld, ortho).y);
			uint skyMask = SkySectors(loEdge, hiEdge, zero, arcLo, arcWhole, na, cosN, sinN);
			uint occluded = 0u;
			uint cone = 0u, coneHidden = 0u;
			float chord = 0.0;
			[branch]
			if (wide)
			{
				float toOrtho = dot(sunView, ortho), toEye = dot(sunView, v);
				float off = acos(saturate(length(float2(toOrtho, toEye))));
				chord = sqrt(max(_RLGatherSun.y * _RLGatherSun.y - off * off, 0.0));
				if (chord > 0.0)
				{
					float gap = atan2(toOrtho, toEye) - na;
					float centre = na + atan2(sin(gap), cos(gap));
					float from = clamp(centre - chord, loEdge, hiEdge), to = clamp(centre + chord, loEdge, hiEdge);
					cone = Sectors((Arc(from, na, cosN, sinN) - arcLo) / arcWhole, (Arc(to, na, cosN, sinN) - arcLo) / arcWhole);
				}
			}
			float3 slice = 0.0;
			float sliceSky = 0.0;
			// The sun on the face turned toward the pixel, found once each way along the slice (the
			// samples further out that way mostly show the same row): the first such sample's way and
			// distance kept each way, every sample's share of that sun summed, and the walk made once
			// each way AFTER the steps (2026-12-12, 0.1.3: inside the steps, neighbouring pixels needed it
			// at different steps and the GPU ran it for each; the same sum, reordered). Floats as flags
			// (OpenGL: a bool's ! is never 0 there).
			float3 wayAhead = 0.0, wayBehind = 0.0;
			float distAhead = 0.0, distBehind = 0.0, sunShareAhead = 0.0, sunShareBehind = 0.0, haveAhead = 0.0, haveBehind = 0.0;

			[loop]
			for (int j = 0; j < STEPS; j++)
			{
				float t = (j + offset) / STEPS;
				float pixels = 1.0 + t * t * (reach - 1.0);
				float2 step = dir * pixels * _RLFullSize.zw;
				// The depth pyramid's level for this step (both sides alike): 0 near, and always with it off.
				int level = _RLDepthMips.x > 0.5 ? (int)clamp(floor(log2(pixels) - _RLDepthMips.z + _RLDepthMips.y), 0.0, _RLDepthMips.w) : 0;

				[unroll]
				for (int side = 0; side < 2; side++)
				{
					float2 uvs = side == 0 ? uv + step : uv - step;
					// The sample's depth ahead, whether it is a surface at all (not the sky) and whether it is
					// thin: from the full-size depth and normals near (exactly as without the pyramid), from a
					// level of the pyramid further out -- the normal then read only where it is needed.
					float eye;
					bool surface;
					float4 texel;
					[branch]
					if (level == 0)
					{
						float rs = RawDepth(uvs);
						eye = LinearEyeDepth(rs);
						surface = Linear01Depth(rs) < 0.9999;
						texel = tex2Dlod(_CameraNormalsTexture, float4(uvs, 0.0, 0.0));
					}
					else
					{
						float m = DepthMip(level, uvs);
						eye = abs(m);
						surface = eye < 0.9999 * _ProjectionParams.z;
						texel = float4(0.5, 0.5, 0.5, m < 0.0 ? 0.0 : 1.0);
					}
					float3 d = ViewPos(uvs, eye) - p;
					float dist = length(d);
					float3 w = d / max(dist, 1e-4);
					bool near = all(uvs > 0.0) && all(uvs < 1.0) && surface &&
					            dist < _RLIndirect.x && dot(w, n) > _RLIndirect.z;
					// The sectors this surface covers: from its front to the point its thickness
					// behind it along the view (v = -the view's way, so atan2 of that point needs no
					// normalising and stays on its side), those not hidden yet its share.
					// A solid one infinitely deep, but an overhang (SolidDepth) only as deep as _RLThickness.z; near
					// samples only (the pyramid's far ones carry no normal: solid, as before).
					// 2026-12-12 (0.1.3): only for a near sample -- the rest's sectors were worked out (two atan2s,
					// two arcs) and then thrown away by near ? ... : 0; the same result.
					uint fresh = 0u;
					[branch]
					if (near)
					{
						float deep = texel.a < 0.5 ? _RLThickness.y : _RLThickness.x;
						[branch]
						if (level == 0 && texel.a >= 0.5)
							deep = SolidDepth(pWorld + mul((float3x3)unity_CameraToWorld, d), NormalOf(texel.rgb));
						float front = atan2(dot(d, ortho), dot(d, v));
						float back = atan2(dot(d, ortho), dot(d, v) - deep);
						float a = clamp(min(front, back), loEdge, hiEdge), b = clamp(max(front, back), loEdge, hiEdge);
						fresh = Sectors((Arc(a, na, cosN, sinN) - arcLo) / arcWhole, (Arc(b, na, cosN, sinN) - arcLo) / arcWhole) & ~occluded;
						occluded |= fresh;
						// The spread sun: only what stands close and only as deep as a ledge is -- the sky's
						// infinite depth would throw a wall in front of the pixel across a light this strong.
						[branch]
						if (cone != 0u && dist < _RLGatherSun.z)
						{
							float behind = atan2(dot(d, ortho), dot(d, v) - min(deep, _RLGatherSun.w));
							float ca = clamp(min(front, behind), loEdge, hiEdge), cb = clamp(max(front, behind), loEdge, hiEdge);
							coneHidden |= Sectors((Arc(ca, na, cosN, sinN) - arcLo) / arcWhole, (Arc(cb, na, cosN, sinN) - arcLo) / arcWhole);
						}
					}
					if (fresh != 0u)
					{
						float hidden = Popcount(fresh) / 32.0 * arcWhole;
						float sky = Popcount(fresh & skyMask) / 32.0 * arcWhole;
						[branch]
						if (level > 0)
							texel.rgb = tex2Dlod(_CameraNormalsTexture, float4(uvs, 0.0, 0.0)).rgb;
						float3 ns = NormalOf(texel.rgb);
						float3 ww = mul((float3x3)unity_CameraToWorld, w);
						// What the screen shows there faces the pixel (its own light), or turns away
						// from it -- the side that hides the sky is off the screen, as a row's roof
						// seen over its wall: then a wall facing back, in the probe's light.
						float facing = saturate(-dot(ns, ww) * 4.0);
						float3 albedo = lerp(_RLWallAlbedo.rgb, _RLGroundAlbedo.rgb, saturate(ns.y * 2.5 - 1.5));
						float3 seen = Theirs(uvs, eye, albedo * (tex2Dlod(_RLLightCopy, float4(uvs, 0.0, 0.0)).rgb + SH_LIGHT(_RLAmb, ns)));
						// The face turned toward the pixel is a wall (what shows is its roof or its far
						// side): level, back along the way there; an overhang's underside gets no sun.
						// Its sun is added after the steps (above): here its share, (1 - facing) of hidden.
						float away = 1.0 - facing;
						if (side == 0)
						{
							float first = facing < 1.0 && haveAhead < 0.5 ? 1.0 : 0.0;
							wayAhead = first > 0.5 ? ww : wayAhead;
							distAhead = first > 0.5 ? dist : distAhead;
							haveAhead = max(haveAhead, first);
							sunShareAhead += hidden * away;
						}
						else
						{
							float first = facing < 1.0 && haveBehind < 0.5 ? 1.0 : 0.0;
							wayBehind = first > 0.5 ? ww : wayBehind;
							distBehind = first > 0.5 ? dist : distBehind;
							haveBehind = max(haveBehind, first);
							sunShareBehind += hidden * away;
						}
						float3 unseen = _RLWallAlbedo.rgb * SH_LIGHT(_RLAmb, -ww);
						float3 theirs = lerp(unseen, seen, facing);
						slice += hidden * theirs - sky * SkyRadiance(ww) - (hidden - sky) * _RLGroundRadiance.rgb;
						sliceSky += sky;
					}
				}
			}

			// The sun on the faces turned toward the pixel, each way: the walk once (the first such sample's
			// way and distance), times the share summed over the samples that took it.
			[branch]
			if (haveAhead > 0.5)
			{
				float3 back = float3(-wayAhead.x, 0.0, -wayAhead.z) * rsqrt(max(wayAhead.x * wayAhead.x + wayAhead.z * wayAhead.z, 1e-8));
				slice += _RLWallAlbedo.rgb * (sunShareAhead * max(UnseenSun(start, wayAhead, distAhead, back, nWorld.y), 0.0));
			}
			[branch]
			if (haveBehind > 0.5)
			{
				float3 back = float3(-wayBehind.x, 0.0, -wayBehind.z) * rsqrt(max(wayBehind.x * wayBehind.x + wayBehind.z * wayBehind.z, 1e-8));
				slice += _RLWallAlbedo.rgb * (sunShareBehind * max(UnseenSun(start, wayBehind, distBehind, back, nWorld.y), 0.0));
			}

			// The bent normal (GTAO's, Jimenez et al. 2016): the open sectors' directions, four to a group, each
			// group at the angle where its measure sits (BentAngle); the same weights as the open share.
			[branch]
			if (_RLBent.x > 0.0)
			{
				float3 bentSlice = 0.0;
				[unroll]
				for (int g = 0; g < 8; g++)
				{
					float openG = 4.0 - (float)Popcount((occluded >> (4 * g)) & 15u);
					float h = BentAngle((4.0 * g + 2.0) / 32.0, loEdge, hiEdge, arcLo, arcWhole, na, cosN, sinN);
					bentSlice += openG * (cos(h) * v + sin(h) * ortho);
				}
				bentCam += len * arcWhole / 32.0 * bentSlice;
			}

			sum += len * slice;
			open += len * (32.0 - Popcount(occluded)) / 32.0 * arcWhole;
			whole += len * arcWhole;
			skyHidden += len * sliceSky;
			if (cone != 0u)
			{
				coneOpen += chord * float(Popcount(cone & ~coneHidden)) / float(Popcount(cone));
				coneWhole += chord;
			}
		}

		result = float4(sum / max(whole, 1e-4), open / max(whole, 1e-4));
		// What the close surfaces hide of the spread sun goes from the light as it lands here.
		if (coneWhole > 0.0)
			result.rgb -= tex2Dlod(_RLLightCopy, float4(uv, 0.0, 0.0)).rgb * (_RLGatherSun.x * (1.0 - coneOpen / coneWhole));

		// The sky the city's height field hides beyond what the screen found (step 11d).
		// The far sky's hidden directions come out of the bent normal too (the same share as its change).
		float3 bentFar = 0.0;
		[branch]
		if (_RLCity.x > 0.5 && _RLCity.y > 0.5)
		{
			float3 pw = mul(unity_CameraToWorld, float4(p, 1.0)).xyz;
			float3 farChange, farDir;
			float far = CityHidden(pw, WorldNormal(uv), turn, offset, azimuths, farChange, farDir);
			float extra = max(far - skyHidden / max(whole, 1e-4), 0.0);
			result.rgb += far > 1e-4 ? farChange * (extra / max(far, 1e-4)) : 0.0;
			bentFar = far > 1e-4 ? farDir * (extra / max(far, 1e-4)) : 0.0;
			result.a = max(result.a - extra, 0.0);
		}
		// No change where anything it read was no number (a NaN in the blur would spread too).
		result = Finite(result) ? ZeroNonFinite(result) : float4(0.0, 0.0, 0.0, 1.0);
		float3 bentWorld = mul((float3x3)unity_CameraToWorld, bentCam / max(whole, 1e-4)) - bentFar;
		bent = KeepFinite(float4(bentWorld, 0.0));
	}
	return result;
}

GatherOut fragGather(v2f i)
{
	GatherOut o;
	o.indirect = Gather(i, SLICES, CITY_AZIMUTHS, o.bent);
	return o;
}

GatherOut fragGatherLight(v2f i)
{
	GatherOut o;
	o.indirect = Gather(i, SLICES_LIGHT, CITY_AZIMUTHS_LIGHT, o.bent);
	return o;
}

// Depth- and normal-aware blur along _RLBlurDir (the noise's turns spread over a few pixels), at
// the gather's size.
struct BlurOut
{
	float4 indirect : SV_Target0;
	float4 bent : SV_Target1;
};

// The two results blurred with the same weights (the bent normal from _RLBentRaw, the change from _RLIndirectRaw).
BlurOut fragBlur(v2f i)
{
	float2 uv = i.pos.xy * _RLGatherSize.zw;
	float depth = LinearEyeDepth(RawDepth(uv));
	float3 n = WorldNormal(uv);
	float4 sum = 0.0;
	float4 bentSum = 0.0;
	float weight = 0.0;

	[unroll]
	for (int k = -4; k <= 4; k++)
	{
		float2 uvk = uv + _RLBlurDir.xy * k * _RLGatherSize.zw;
		float dk = LinearEyeDepth(RawDepth(uvk));
		float wk = exp(-k * k / 12.0) * saturate(1.0 - abs(dk - depth) / (0.05 * depth)) * pow(saturate(dot(n, WorldNormal(uvk))), 8.0);
		sum += tex2Dlod(_RLIndirectRaw, float4(uvk, 0.0, 0.0)) * wk;
		bentSum += tex2Dlod(_RLBentRaw, float4(uvk, 0.0, 0.0)) * wk;
		weight += wk;
	}
	BlurOut o;
	o.indirect = sum / max(weight, 1e-4);
	o.bent = bentSum / max(weight, 1e-4);
	return o;
}

// The gather's result at a pixel of the picture. At half size, the four nearest of its texels
// weighted bilinearly and by how near their depth is to this pixel's (joint bilateral upsampling,
// Kopf, Cohen, Lischinski, Uyttendaele 2007), so a wall's shade does not bleed onto the street
// behind it; where none is near in depth, the nearest in depth alone. Each texel's depth is read
// where the gather read it (the same uv).
// The bent normal goes through the same taps and weights (out bent).
float4 IndirectAt(float2 uv, float depth, out float4 bent)
{
	float4 result;
	[branch]
	if (_RLGatherSize.x >= _RLFullSize.x - 0.5)
	{
		result = tex2Dlod(_RLIndirectRaw, float4(uv, 0.0, 0.0));
		bent = tex2Dlod(_RLBentRaw, float4(uv, 0.0, 0.0));
	}
	else
	{
		float2 at = uv * _RLGatherSize.xy - 0.5;
		float2 base = floor(at);
		float2 f = at - base;
		float4 sum = 0.0, nearest = float4(0.0, 0.0, 0.0, 1.0);
		float4 bentSum = 0.0, bentNearest = 0.0;
		float weight = 0.0, best = 1e30;

		[unroll]
		for (int k = 0; k < 4; k++)
		{
			float2 o = float2(k & 1, k >> 1);
			float2 uvk = (base + o + 0.5) * _RLGatherSize.zw;
			float4 c = tex2Dlod(_RLIndirectRaw, float4(uvk, 0.0, 0.0));
			float4 cb = tex2Dlod(_RLBentRaw, float4(uvk, 0.0, 0.0));
			float gap = abs(LinearEyeDepth(RawDepth(uvk)) - depth);
			float2 bilinear = lerp(1.0 - f, f, o);
			float wk = bilinear.x * bilinear.y * saturate(1.0 - gap / (0.05 * depth));
			sum += c * wk;
			bentSum += cb * wk;
			weight += wk;
			nearest = gap < best ? c : nearest;
			bentNearest = gap < best ? cb : bentNearest;
			best = min(best, gap);
		}

		result = weight > 1e-4 ? sum / max(weight, 1e-4) : nearest;
		bent = weight > 1e-4 ? bentSum / max(weight, 1e-4) : bentNearest;
	}
	return result;
}

// The light buffer written again from its copy: the change -- plus the step from the probe the
// surfaces get to the open land's the shade by pixel starts from (exact per pixel: no blur) --
// added (HDR) or, where it holds exp2(-light) (no HDR), multiplied in as exp2(-change): no blend
// could take light away there. Debug 1: the world position / 1000 in the change's place; 2: the
// share of the hemisphere the gather finds hidden (the bench's truth: ray casts).
// The highlight by material (_RLShine.w): the alpha was divided by the light + the probe before the
// change; the final pass multiplies it by the light after -- the ratio between them is put back
// (Shine.Corrected), so the highlight stays the lobe's.
float4 fragComposite(v2f i) : SV_Target
{
	float2 uv = i.pos.xy * _RLFullSize.zw;
	float raw = RawDepth(uv);
	float3 n = WorldNormal(uv);
	float4 light = tex2Dlod(_RLLightCopy, float4(uv, 0.0, 0.0));
	float4 bentRaw;
	float4 indirect = IndirectAt(uv, LinearEyeDepth(raw), bentRaw);
	// The open land's probe along the bent normal instead of the normal: the step from the normal's probe
	// to the bent one's (the surface's own ambient is along its normal, the game's), scaled by the switch
	// (variant 1: times the open share). Unbent (no bent normal) the step is nothing.
	float bentLength = length(bentRaw.xyz);
	float3 nb = bentLength > 1e-3 ? bentRaw.xyz / max(bentLength, 1e-3) : n;
	float3 bentStep = (SH_LIGHT(_RLBase, nb) - SH_LIGHT(_RLBase, n)) * _RLBent.x * (_RLBent.y > 0.5 ? indirect.a : 1.0);
	float3 change = (indirect.rgb + SH_LIGHT(_RLBase, n) - SH_LIGHT(_RLAmb, n) + bentStep) * _RLIndirect.w;
	float3 position = mul(unity_CameraToWorld, float4(ViewPos(uv, LinearEyeDepth(raw)), 1.0)).xyz * 0.001;
	float hidden = 1.0 - indirect.a;
	change = _RLIndirectDebug > 1.5 ? hidden.xxx : _RLIndirectDebug > 0.5 ? position : change;
	change = Linear01Depth(raw) < 0.9999 ? change : 0.0;
	float3 before = _RLLightLdr > 0.5 ? -log2(max(light.rgb, 1e-30)) : light.rgb;
	float3 probe = SH_LIGHT(_RLAmb, n);
	// The blur can carry the spread sun's loss over a shadow's edge: never less than no light.
	change = _RLLightLdr > 0.5 || _RLIndirectDebug > 0.5 ? change : max(change, -max(before + probe, 0.0));
	float ratio = max(dot(before + probe, float3(0.2126, 0.7152, 0.0722)), 1e-4) / max(dot(before + change + probe, float3(0.2126, 0.7152, 0.0722)), 1e-4);
	ratio = _RLShine.w > 0.5 ? ratio : 1.0;
	float alpha = _RLLightLdr > 0.5 ? pow(max(light.a, 1e-30), ratio) : light.a * ratio;
	return float4(_RLLightLdr > 0.5 ? light.rgb * exp2(-change) : light.rgb + change, alpha);
}

// The bounce's history: the picture just drawn (copied at half size) and its depth ahead, for
// the next frame's gather. A texel is kept only where the four pixels it was copied from are one
// surface (their depths within the tolerance, none the sky) and its colour is a number, held
// within 0..HISTORY_MOST; anything else gets the far plane's depth, which no surface matches (the
// guess stands there). The copy averages the four pixels: across an edge it mixed a surface with
// what lies behind it -- in the game the sky's pixels hold no picture yet after the final pass.
// And a NaN or an infinity anywhere in the picture, kept, came back next frame round every point
// whose gather met it, and so on frame after frame: the author's city turned black (2026-10-25;
// the bench, 200 bad pixels -> 526,000 in six frames).
float4 fragHistory(v2f i) : SV_Target
{
	float2 uv = i.pos.xy * _RLHistorySize.zw;
	float2 q = 0.25 * _RLHistorySize.zw;
	float4 d = float4(LinearEyeDepth(RawDepth(uv - q)), LinearEyeDepth(RawDepth(uv + float2(q.x, -q.y))),
	                  LinearEyeDepth(RawDepth(uv + float2(-q.x, q.y))), LinearEyeDepth(RawDepth(uv + q)));
	float nearest = min(min(d.x, d.y), min(d.z, d.w)), farthest = max(max(d.x, d.y), max(d.z, d.w));
	float4 c = float4(tex2Dlod(_RLColourHalf, float4(uv, 0.0, 0.0)).rgb, 0.0);
	bool keep = Finite(c) && farthest < 0.9999 * _ProjectionParams.z && farthest - nearest < _RLBounce.y * nearest;
	// Each side of the select a number (see ZeroNonFinite: a NaN here would be fed back every frame on OpenGL).
	return keep ? float4(clamp(ZeroNonFinite(c).rgb, 0.0, HISTORY_MOST), dot(d, 0.25)) : float4(0.0, 0.0, 0.0, _ProjectionParams.z);
}
ENDCG

Pass
{
	CGPROGRAM
	#pragma target 3.5
	#pragma vertex vert
	#pragma fragment fragGather
	ENDCG
}

Pass
{
	CGPROGRAM
	#pragma target 3.5
	#pragma vertex vert
	#pragma fragment fragBlur
	ENDCG
}

Pass
{
	CGPROGRAM
	#pragma target 3.5
	#pragma vertex vert
	#pragma fragment fragComposite
	ENDCG
}

Pass
{
	CGPROGRAM
	#pragma target 3.5
	#pragma vertex vert
	#pragma fragment fragHistory
	ENDCG
}

Pass
{
	CGPROGRAM
	#pragma target 3.5
	#pragma vertex vert
	#pragma fragment fragDepthFirst
	ENDCG
}

Pass
{
	CGPROGRAM
	#pragma target 3.5
	#pragma vertex vert
	#pragma fragment fragDepthNext
	ENDCG
}

// The lighter gather (IndirectLight.LightPass).
Pass
{
	CGPROGRAM
	#pragma target 3.5
	#pragma vertex vert
	#pragma fragment fragGatherLight
	ENDCG
}
}
Fallback Off
}
