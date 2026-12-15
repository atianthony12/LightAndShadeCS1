// Real Light's shadow collector: the sun's cascaded shadow map read into a screen-space mask,
// which the lighting pass (RealLight/SunLight) multiplies the sun by. Put in place of Unity's own
// with GraphicsSettings.SetCustomShader(ScreenSpaceShadows) (Lighting/LightPasses.cs).
//
// Based on Unity's built-in Hidden/Internal-ScreenSpaceShadows (5.6.7f1, the game's; the same in
// the 5.6.6f2 editor). Unity built-in shader source, Copyright (c) 2016 Unity Technologies, MIT
// license (THIRD-PARTY-NOTICES.md). Changed, under global switches -- 0 gives Unity's own result:
//
// _RLShadowPlane  each receiver compared with the shadow map along its OWN plane. The game's
//                 building shader casts with Unity's depth bias x5 and no normal offset, and
//                 Render It! sets the sun's bias (its row; 0 in the author's profile): a surface
//                 under a grazing sun then shadows itself in bands (acne), and a bias big enough to
//                 stop that lifts shadows off their casters. Here the receiver's depth slope across
//                 the shadow map comes from its normal (the normals buffer, its 8-bit offset taken
//                 off as in SunLight) and the cascade's matrix -- Unity's receiver-plane depth bias,
//                 which it ships off because it takes the slope from screen derivatives (wrong at
//                 every edge); from the normal it is exact for any flat surface. Each PCF tap then
//                 compares against the receiver's own depth at that tap, plus Unity's fractional
//                 sampling margin.
// _RLShadowOffset the receiver moved this many shadow-map texels along its normal first (normal
//                 offset, Holbert 2011): the margin for curved surfaces and the map's own steps.
// _RLContact      contact shadows (x > 0): a short shadow ray from each receiver toward the light
//                 through the depth buffer, for what a shadow map a texel or more coarse loses
//                 (props, balconies, cornices, cars; zoomed out, whole buildings) and what the two
//                 changes above keep off: x its reach as a share of the picture's height at the
//                 receiver's distance (so it scales with the zoom), y the thickness taken behind
//                 each surface as a share of its depth, z the share of the reach the shadow fades
//                 out over at its end, w the steps' spacing (the k-th of _RLContactSteps at
//                 (k/n)^w of the reach: dense near the receiver). The technique after UE4's and HDRP's contact shadows and
//                 Bend Studio's screen space shadows (Aldridge, SIGGRAPH 2023: the reach in pixels,
//                 a thickness by depth, a soft end); the ray, its tests and the receiver's plane
//                 are Real Light's own (RLContactLit). Lit share = min(the map's, the ray's), then
//                 the light's strength as ever.
// _RLPenumbra     soft shadows (x > 0; Direct3D 11 only -- the search reads the map's depths):
//                 percentage-closer soft shadows (Fernando, NVIDIA 2005). A blocker search over
//                 y texels finds the mean distance, along the light, from the receiver's own plane
//                 up to what the map holds closer to the light; the edge is x (the light's angular
//                 diameter, radians) times that wide, and a disk of taps that wide but no narrower
//                 than w texels (Vogel's spiral, turned by pixel and frame: the anti-aliasing
//                 averages it) filters the map in place of Unity's 5x5 (z texels across, radius,
//                 where the disk starts as the receiver turns from the sun). Sharp where a caster
//                 touches, soft further out. Only along the receiver's plane: where the sun grazes it
//                 the 5x5 stays (the plane runs too far there). The light bench (2026-10-26, the
//                 sun's whole disc ray cast): edges within 0.076 of the true lit share on the tower
//                 (the 5x5's 0.080), none read wrong more; at 2x the sun 0.094, at 3x 0.106.
// _RLAureoleShadow the aureole's own shadow (x > 0; Direct3D 11 only): the same search and disk for
//                 a light x across (radians, the sky round the sun) up to y texels, into the mask's
//                 GREEN -- the lighting pass draws the aureole (SunLight.shader) through it, the sun
//                 through the red as ever. Without it, or elsewhere, green = red.
// _RLCascadeBlend  the cascade transition (x > 0, 2026-12-02): in the outer x of each cascade's split
//                 sphere a receiver takes the next cascade with a chance rising 0 -> 1 across that band,
//                 by pixel and frame (the anti-aliasing averages it). Unity blends no cascades with
//                 split spheres, so each one's texel, and with it the narrowest edge, steps ~2-3x at
//                 its rim (RLCascadeWeights says by how much). 0: Unity's choice, as before.

Shader "RealLight/SunShadows" {
Properties {
	_ShadowMapTexture ("", any) = "" {}
}

CGINCLUDE
#include "UnityCG.cginc"
#include "UnityShadowLibrary.cginc"

// Configuration


// Should receiver plane bias be used? This estimates receiver slope using derivatives,
// and tries to tilt the PCF kernel along it. However, since we're doing it in screenspace
// from the depth texture, the derivatives are wrong on edges or intersections of objects,
// leading to possible shadow artifacts. So it's disabled by default.
#define UNITY_USE_RECEIVER_PLANE_BIAS 0
#define UNITY_RECEIVER_PLANE_MIN_FRACTIONAL_ERROR 0.05f


// Blend between shadow cascades to hide the transition seams?
#define UNITY_USE_CASCADE_BLENDING 0
#define UNITY_CASCADE_BLEND_DISTANCE 0.1


struct appdata {
	float4 vertex : POSITION;
	float2 texcoord : TEXCOORD0;
#ifdef UNITY_STEREO_INSTANCING_ENABLED
	float3 ray[2] : TEXCOORD1;
#else
	float3 ray : TEXCOORD1;
#endif
	UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct v2f {

	float4 pos : SV_POSITION;

	// xy uv / zw screenpos
	float4 uv : TEXCOORD0;
	// View space ray, for perspective case
	float3 ray : TEXCOORD1;
	// Orthographic view space positions (need xy as well for oblique matrices)
	float3 orthoPosNear : TEXCOORD2;
	float3 orthoPosFar  : TEXCOORD3;
	UNITY_VERTEX_INPUT_INSTANCE_ID
	UNITY_VERTEX_OUTPUT_STEREO
};

v2f vert (appdata v)
{
	v2f o;
	UNITY_SETUP_INSTANCE_ID(v);
	UNITY_TRANSFER_INSTANCE_ID(v, o);
	UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
	float4 clipPos = UnityObjectToClipPos(v.vertex);
	o.pos = clipPos;
	o.uv.xy = v.texcoord;

	// unity_CameraInvProjection at the PS level.
	o.uv.zw = ComputeNonStereoScreenPos(clipPos);

	// Perspective case
#ifdef UNITY_STEREO_INSTANCING_ENABLED
	o.ray = v.ray[unity_StereoEyeIndex];
#else
	o.ray = v.ray;
#endif

	// To compute view space position from Z buffer for orthographic case,
	// we need different code than for perspective case. We want to avoid
	// doing matrix multiply in the pixel shader: less operations, and less
	// constant registers used. Particularly with constant registers, having
	// unity_CameraInvProjection in the pixel shader would push the PS over SM2.0
	// limits.
	clipPos.y *= _ProjectionParams.x;
	float3 orthoPosNear = mul(unity_CameraInvProjection, float4(clipPos.x,clipPos.y,-1,1)).xyz;
	float3 orthoPosFar  = mul(unity_CameraInvProjection, float4(clipPos.x,clipPos.y, 1,1)).xyz;
	orthoPosNear.z *= -1;
	orthoPosFar.z *= -1;
	o.orthoPosNear = orthoPosNear;
	o.orthoPosFar = orthoPosFar;

	return o;
}

UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

// sizes of cascade projections, relative to first one
float4 unity_ShadowCascadeScales;

UNITY_DECLARE_SHADOWMAP(_ShadowMapTexture);
float4 _ShadowMapTexture_TexelSize;

// Real Light's switches (see the top) and the normals buffer they read; _RLShadowDebug (the bench
// only): 1 the margin toward the light in metres / 4, 2 the share of the PCF taps lit, 6 the
// contact shadow's lit share alone, 7 the contact ray's own view position against Unity's (0 the
// same; + 0.25 v against y, + 0.125 u against x), 8 the soft shadow's radius in texels / 16, 9 the
// share of the blocker search's taps that found one, 10 the cascade transition's chance of the next
// cascade. _RLFrame: the frame (0-63) turning the contact ray's start, the soft shadow's disk and the
// cascade transition's pick.
float _RLShadowPlane;
float _RLShadowOffset;
float _RLShadowDebug;
float4 _RLContact;
float _RLContactSteps;
float4 _RLPenumbra;
float4 _RLAureoleShadow;
float4 _RLCascadeBlend;
float _RLFrame;
sampler2D _CameraNormalsTexture;

//
// Keywords based defines
//
#if defined (SHADOWS_SPLIT_SPHERES)
	#define GET_CASCADE_WEIGHTS(wpos, z)    getCascadeWeights_splitSpheres(wpos)
#else
	#define GET_CASCADE_WEIGHTS(wpos, z)	getCascadeWeights( wpos, z )
#endif

#if defined (SHADOWS_SINGLE_CASCADE)
	#define GET_SHADOW_COORDINATES(wpos,cascadeWeights)	getShadowCoord_SingleCascade(wpos)
#else
	#define GET_SHADOW_COORDINATES(wpos,cascadeWeights)	getShadowCoord(wpos,cascadeWeights)
#endif

// prototypes
inline float3 computeCameraSpacePosFromDepth(v2f i);
inline fixed4 getCascadeWeights(float3 wpos, float z);		// calculates the cascade weights based on the world position of the fragment and plane positions
inline fixed4 getCascadeWeights_splitSpheres(float3 wpos);	// calculates the cascade weights based on world pos and split spheres positions
inline float4 getShadowCoord_SingleCascade( float4 wpos );	// converts the shadow coordinates for shadow map using the world position of fragment (optimized for single fragment)
inline float4 getShadowCoord( float4 wpos, fixed4 cascadeWeights );// converts the shadow coordinates for shadow map using the world position of fragment
half 		  sampleShadowmap_PCF5x5 (float4 coord);		// samples the shadowmap based on PCF filtering (5x5 kernel)
half 		  unity_sampleShadowmap( float4 coord );		// sample shadowmap SM2.0+

/**
 * Gets the cascade weights based on the world position of the fragment.
 * Returns a float4 with only one component set that corresponds to the appropriate cascade.
 */
inline fixed4 getCascadeWeights(float3 wpos, float z)
{
	fixed4 zNear = float4( z >= _LightSplitsNear );
	fixed4 zFar = float4( z < _LightSplitsFar );
	fixed4 weights = zNear * zFar;
	return weights;
}

/**
 * Gets the cascade weights based on the world position of the fragment and the poisitions of the split spheres for each cascade.
 * Returns a float4 with only one component set that corresponds to the appropriate cascade.
 */
inline fixed4 getCascadeWeights_splitSpheres(float3 wpos)
{
	float3 fromCenter0 = wpos.xyz - unity_ShadowSplitSpheres[0].xyz;
	float3 fromCenter1 = wpos.xyz - unity_ShadowSplitSpheres[1].xyz;
	float3 fromCenter2 = wpos.xyz - unity_ShadowSplitSpheres[2].xyz;
	float3 fromCenter3 = wpos.xyz - unity_ShadowSplitSpheres[3].xyz;
	float4 distances2 = float4(dot(fromCenter0,fromCenter0), dot(fromCenter1,fromCenter1), dot(fromCenter2,fromCenter2), dot(fromCenter3,fromCenter3));
	fixed4 weights = float4(distances2 < unity_ShadowSplitSqRadii);
	weights.yzw = saturate(weights.yzw - weights.xyz);
	return weights;
}

/**
 * Returns the shadowmap coordinates for the given fragment based on the world position and z-depth.
 * These coordinates belong to the shadowmap atlas that contains the maps for all cascades.
 */
inline float4 getShadowCoord( float4 wpos, fixed4 cascadeWeights )
{
	float3 sc0 = mul (unity_WorldToShadow[0], wpos).xyz;
	float3 sc1 = mul (unity_WorldToShadow[1], wpos).xyz;
	float3 sc2 = mul (unity_WorldToShadow[2], wpos).xyz;
	float3 sc3 = mul (unity_WorldToShadow[3], wpos).xyz;
	float4 shadowMapCoordinate = float4(sc0 * cascadeWeights[0] + sc1 * cascadeWeights[1] + sc2 * cascadeWeights[2] + sc3 * cascadeWeights[3], 1);
#if defined(UNITY_REVERSED_Z)
	float  noCascadeWeights = 1 - dot(cascadeWeights, float4(1, 1, 1, 1));
	shadowMapCoordinate.z += noCascadeWeights;
#endif
	return shadowMapCoordinate;
}

/**
 * Same as the getShadowCoord; but optimized for single cascade
 */
inline float4 getShadowCoord_SingleCascade( float4 wpos )
{
	return float4( mul (unity_WorldToShadow[0], wpos).xyz, 0);
}

/**
 * Computes the receiver plane depth bias for the given shadow coord in screen space.
 * Inspirations:
 *		http://mynameismjp.wordpress.com/2013/09/10/shadow-maps/
 *		http://amd-dev.wpengine.netdna-cdn.com/wordpress/media/2012/10/Isidoro-ShadowMapping.pdf
 */
float2 getReceiverPlaneDepthBias (float3 shadowCoord)
{
	float2 biasUV;
	float3 dx = ddx (shadowCoord);
	float3 dy = ddy (shadowCoord);

	biasUV.x = dy.y * dx.z - dx.y * dy.z;
    biasUV.y = dx.x * dy.z - dy.x * dx.z;
    biasUV *= 1.0f / ((dx.x * dy.y) - (dx.y * dy.x));
    return biasUV;
}

/**
 * Combines the different components of a shadow coordinate and returns the final coordinate.
 */
inline float3 combineShadowcoordComponents (float2 baseUV, float2 deltaUV, float depth, float2 receiverPlaneDepthBias)
{
	float3 uv = float3( baseUV + deltaUV, depth );
	uv.z += dot (deltaUV, receiverPlaneDepthBias); // apply the depth bias
	return uv;
}

// ---- Real Light ------------------------------------------------------------------------------

/** The receiver's world normal from the normals buffer, the 8-bit offset off each axis; 0 if none. */
float3 RLReceiverNormal(float2 uv)
{
	float3 n = tex2D(_CameraNormalsTexture, uv).rgb * 2 - 1;
	n = (abs(n) > 1.5 / 255.0) * n;
	float len2 = dot(n, n);
	return len2 > 1e-4 ? n * rsqrt(len2) : float3(0, 0, 0);
}

/** Row r (xyz) of the world-to-shadow matrix of the cascade the weights pick. */
float3 RLShadowRow(int r, fixed4 cascadeWeights)
{
#if defined (SHADOWS_SINGLE_CASCADE)
	return unity_WorldToShadow[0][r].xyz;
#else
	return unity_WorldToShadow[0][r].xyz * cascadeWeights[0] + unity_WorldToShadow[1][r].xyz * cascadeWeights[1] +
	       unity_WorldToShadow[2][r].xyz * cascadeWeights[2] + unity_WorldToShadow[3][r].xyz * cascadeWeights[3];
#endif
}

/** One shadow-map texel of that cascade, in metres (0 outside every cascade). */
float RLTexelMetres(fixed4 cascadeWeights)
{
	float perMetre = length(RLShadowRow(0, cascadeWeights));
	return perMetre > 1e-9 ? _ShadowMapTexture_TexelSize.x / max(perMetre, 1e-9) : 0;
}

/** The normal against the sun's direction (N.L, either sign), from the cascade's matrix. */
float RLFacing(float3 n, fixed4 cascadeWeights)
{
	float3 m0 = RLShadowRow(0, cascadeWeights);
	float3 m1 = RLShadowRow(1, cascadeWeights);
	float across = length(m0) * length(m1);
	return across > 0 ? dot(n, cross(m0, m1)) / max(across, 1e-30) : 1.0;
}

/**
 * Which way a receiver is kept off itself: along its plane where it faces the sun at all (exact,
 * moves no shadow edge; there the plane runs only a few texels across the filter), by the normal
 * offset where the sun grazes it (the plane would run tens of metres along the ground under a big
 * texel, past whatever shades it); smoothly between |N.L| 0.3 and 0.6 (17 to 37 degrees of sun on
 * level ground).
 */
float RLPlaneShare(float nl)
{
	return smoothstep(0.3, 0.6, abs(nl));
}

/**
 * How the receiver's shadow-map depth changes per unit of shadow-map u and v along its own plane:
 * a step (du, dv, 0) in the map is the world step w with m0.w = du, m1.w = dv, n.w = 0, so
 * dz/du = m2.(m1 x n) / det and dz/dv = m2.(n x m0) / det, det = m0.(m1 x n) = n.(m0 x m1) -- the
 * normal against the sun's direction. A surface within 3 degrees of edge-on to the sun is taken
 * at 3 degrees (its N.L lights it next to nothing anyway).
 */
float2 RLReceiverPlane(float3 n, fixed4 cascadeWeights)
{
	float3 m0 = RLShadowRow(0, cascadeWeights);
	float3 m1 = RLShadowRow(1, cascadeWeights);
	float3 m2 = RLShadowRow(2, cascadeWeights);
	float det = dot(m0, cross(m1, n));
	float least = 0.05 * length(m0) * length(m1);
	float safe = max(max(abs(det), least), 1e-30) * (det < 0 ? -1.0 : 1.0);
	return least > 0 ? float2(dot(m2, cross(m1, n)), dot(m2, cross(n, m0))) / safe : float2(0, 0);
}

/**
 * The receiver moved off its surface along its normal: _RLShadowOffset texels of its cascade x the
 * sine of the sun's angle to the normal (none for a surface facing the sun square on, all of it
 * edge-on). Lifted that far, the receiver's own surface lies behind it in the map whatever the
 * sun's height -- a point on the ground under a 1-degree sun, raised by d, finds the ground 57 d
 * further on along the light -- and it stays under any caster taller than d. Always toward the
 * sun's side: a surface facing away (a leaf the sun shines through) is moved through itself to the
 * lit side, not behind itself (the lighting pass gives every other one facing away nothing).
 */
float4 RLOffsetReceiver(float4 wpos, float3 n, fixed4 cascadeWeights)
{
	float nl = RLFacing(n, cascadeWeights);
	float grazing = 1.0 - RLPlaneShare(nl);
	// The depth axis points toward the light with a reversed depth, away from it otherwise.
	float side = dot(n, unity_WorldToShadow[0][2].xyz);
#if !defined(UNITY_REVERSED_Z)
	side = -side;
#endif
	wpos.xyz += n * ((side < 0.0 ? -1.0 : 1.0) * RLTexelMetres(cascadeWeights) * _RLShadowOffset * sqrt(saturate(1.0 - nl * nl)) * grazing);
	return wpos;
}

/** Unity's fractional sampling margin for this slope, toward the light (the depth's direction). */
float RLTowardLight(float2 receiverPlaneDepthBias)
{
	float margin = min(2 * dot(_ShadowMapTexture_TexelSize.xy, abs(receiverPlaneDepthBias)), UNITY_RECEIVER_PLANE_MIN_FRACTIONAL_ERROR);
#if defined(UNITY_REVERSED_Z)
	return margin;
#else
	return -margin;
#endif
}

// ---- Real Light: soft shadows ------------------------------------------------------------------

#define RL_PENUMBRA_TAPS 16
// How far a texel must stand closer to the light than the receiver's plane to count as a blocker (metres).
#define RL_BLOCKER_MARGIN 0.1

/** Interleaved gradient noise (Jimenez 2014) by pixel and frame, 0..1. */
float RLNoise(float2 pixel)
{
	return frac(52.9829189 * frac(dot(pixel + 5.588238 * _RLFrame, float2(0.06711056, 0.00583715))));
}

// ---- Real Light: the cascade transition ----------------------------------------------------------

/** How far into a cascade's split sphere a point lies: its distance from the centre over the radius (2 with no cascade). */
float RLSphereReach(float3 wpos, fixed4 cascadeWeights)
{
	float3 centre = unity_ShadowSplitSpheres[0].xyz * cascadeWeights[0] + unity_ShadowSplitSpheres[1].xyz * cascadeWeights[1] +
	                unity_ShadowSplitSpheres[2].xyz * cascadeWeights[2] + unity_ShadowSplitSpheres[3].xyz * cascadeWeights[3];
	float r2 = dot(unity_ShadowSplitSqRadii, cascadeWeights);
	float3 d = wpos - centre;
	return r2 > 0.0 ? sqrt(dot(d, d) / max(r2, 1e-30)) : 2.0;
}

/**
 * The cascade a receiver reads (2026-12-02). Unity's split spheres give each point one cascade and
 * blend none (UNITY_USE_CASCADE_BLENDING ships off and is left out with split spheres), so at each
 * sphere's rim the texel grows in one step, and with it the narrowest shadow edge -- the soft shadow's
 * disk is a texel at the least: a line across the ground where edges turn ~3x wider (the probe,
 * tools\test-cascade-edges.ps1, the mod's fitted split, 100 m focus: 0.14 -> 0.43 m at the first split,
 * 0.43 -> 0.92 m at the second). With _RLCascadeBlend.x > 0, in that outer share of the sphere's radius
 * a point takes the NEXT cascade with a chance rising 0 -> 1 across the band, against interleaved
 * gradient noise by pixel and frame: the anti-aliasing averages it into a ramp. Only where the next
 * sphere holds the point too, never past the last cascade. The one cascade picked serves everything
 * after it (the offset, the plane, the search, the disk, the texel), so no tap is added. chance: that
 * point's chance of the next cascade (0 outside a band); _RLCascadeBlend.y > 0.5 (the probe only) makes
 * it 1 in every band. 0: Unity's own choice, bit for bit.
 */
fixed4 RLCascadeWeights(float3 wpos, float z, float2 pixel, out float chance)
{
	fixed4 weights = GET_CASCADE_WEIGHTS(wpos, z);
	chance = 0.0;
#if defined(SHADOWS_SPLIT_SPHERES) && !defined(SHADOWS_SINGLE_CASCADE)
	float band = _RLCascadeBlend.x;
	fixed4 next = fixed4(0, weights.xyz);
	float into = saturate((RLSphereReach(wpos, weights) - (1.0 - band)) / max(band, 1e-4));
	into = _RLCascadeBlend.y > 0.5 && into > 0.0 ? 1.0 : into;
	chance = band > 0.0 && RLSphereReach(wpos, next) < 1.0 ? into : 0.0;
	weights = RLNoise(pixel + 37.0) < chance ? next : weights;
#endif
	return weights;
}

/** The k-th of RL_PENUMBRA_TAPS points of Vogel's spiral in the unit disk, turned by angle. */
float2 RLDiskTap(int k, float angle)
{
	float a = k * 2.39996323 + angle;
	return sqrt((k + 0.5) / RL_PENUMBRA_TAPS) * float2(cos(a), sin(a));
}

/**
 * The receiver's cascade's own square in the atlas (uv min xy, max zw), a texel and a half in from
 * its edges: no tap reads another cascade. Split spheres (Unity's stable fit): the sphere's
 * bounding square, which the cascade's projection spans; else the whole map.
 */
float4 RLCascadeTile(float3 wpos, float2 uv, fixed4 cascadeWeights)
{
	float2 margin = 1.5 * _ShadowMapTexture_TexelSize.xy;
#if defined(SHADOWS_SPLIT_SPHERES) && !defined(SHADOWS_SINGLE_CASCADE)
	float3 centre = unity_ShadowSplitSpheres[0].xyz * cascadeWeights[0] + unity_ShadowSplitSpheres[1].xyz * cascadeWeights[1] +
	                unity_ShadowSplitSpheres[2].xyz * cascadeWeights[2] + unity_ShadowSplitSpheres[3].xyz * cascadeWeights[3];
	float radius = sqrt(dot(unity_ShadowSplitSqRadii, cascadeWeights));
	float3 m0 = RLShadowRow(0, cascadeWeights);
	float3 m1 = RLShadowRow(1, cascadeWeights);
	float3 d = centre - wpos;
	float2 c = uv + float2(dot(m0, d), dot(m1, d));
	float2 extent = radius * float2(length(m0), length(m1)) - margin;
	return float4(max(c - extent, margin), min(c + extent, 1.0 - margin));
#else
	return float4(margin, 1.0 - margin);
#endif
}

#if defined(SHADER_API_D3D11)
/**
 * The blocker search: over a disk search texels across (radius), the texels the map holds
 * closer to the light than the receiver's own plane there by RL_BLOCKER_MARGIN or more. Returns
 * (the share of the taps that found one, their mean distance above the plane along the light in
 * metres). z is the receiver's depth at uv, plane its depth's slope per uv, perMetre the depth's
 * units per metre.
 */
float2 RLBlockers(float2 uv, float z, float2 plane, float4 tile, float angle, float perMetre, float search)
{
	float found = 0.0, gap = 0.0;
	[unroll]
	for (int k = 0; k < RL_PENUMBRA_TAPS; k++)
	{
		float2 at = clamp(uv + RLDiskTap(k, angle) * (search * _ShadowMapTexture_TexelSize.xy), tile.xy, tile.zw);
		int2 texel = int2(at * _ShadowMapTexture_TexelSize.zw);
		float2 centre = (texel + 0.5) * _ShadowMapTexture_TexelSize.xy;
		float d = _ShadowMapTexture.Load(int3(texel, 0)).r;
		float own = z + dot(centre - uv, plane);
	#if defined(UNITY_REVERSED_Z)
		float closer = d - own;
	#else
		float closer = own - d;
	#endif
		float blocks = closer > RL_BLOCKER_MARGIN * perMetre ? 1.0 : 0.0;
		found += blocks;
		gap += blocks * closer;
	}
	return float2(found / RL_PENUMBRA_TAPS, found > 0.0 ? gap / max(found * perMetre, 1e-30) : 0.0);
}

/** The map filtered over a disk radius texels across (radius), each tap against the receiver's plane there (the hardware's 2x2 compare in each). */
half RLDiskShadow(float2 uv, float z, float2 plane, float4 tile, float angle, float radius)
{
	half sum = 0.0;
	[unroll]
	for (int k = 0; k < RL_PENUMBRA_TAPS; k++)
	{
		float2 at = clamp(uv + RLDiskTap(k, angle) * (radius * _ShadowMapTexture_TexelSize.xy), tile.xy, tile.zw);
		sum += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, float3(at, z + dot(at - uv, plane)));
	}
	return sum / RL_PENUMBRA_TAPS;
}
#endif

// ---- Real Light: contact shadows ---------------------------------------------------------------

#define RL_CONTACT_MAX_STEPS 48
// The depth buffer's relative precision the tests allow for (24 bits, reversed: ~1e-4 at 2 km).
#define RL_DEPTH_PRECISION 2e-4
// The thickness taken behind a surface, at most (2026-12-12, a player: thin things such as tram wire poles and tree trunks cast "an
// additional thick and fuzzy shadow"): _RLContact.y of the depth alone is 1.5 m at 300 m, so a 0.25 m pole was taken as a wall 1.5 m
// deep away from the camera, and that wall cast a shadow up to the reach long beside the pole's own. Now at most this many metres, or
// this many pixels' footprint where a pixel is wider (the depth buffer tells nothing finer), whichever is more.
#define RL_CONTACT_THIN 0.25
#define RL_CONTACT_PIXELS 2.0

/** The thickness a caster is taken to have behind its surface at eye depth z (see RL_CONTACT_THIN). */
float RLContactThickness(float z)
{
	float pixel = 2.0 * z / (unity_CameraProjection._m11 * _ScreenParams.y);
	return min(_RLContact.y * z, max(RL_CONTACT_THIN, RL_CONTACT_PIXELS * pixel));
}

/** The light's direction (toward it), from the cascades' depth axis: the same for every cascade, the sun's or the moon's. */
float3 RLToLight()
{
	float3 z = normalize(unity_WorldToShadow[0][2].xyz);
#if defined(UNITY_REVERSED_Z)
	return z;
#else
	return -z;
#endif
}

/**
 * Which way the depth texture's u and v run against the camera's x and y (+1 with them, -1
 * against), from how the receiver's own view ray changes across the pixel quad: the same on every
 * platform and render target. Call outside any branch.
 */
float2 RLScreenFlip(float3 vpos, float2 uv)
{
	float2 dir = vpos.xy / vpos.z;
	return float2(ddx(dir.x) * ddx(uv.x) < 0.0 ? -1.0 : 1.0, ddy(dir.y) * ddy(uv.y) < 0.0 ? -1.0 : 1.0);
}

float RLEyeDepth(float2 uv)
{
	return LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv, 0.0, 0.0)));
}

/** The camera's own space (x right, y up, z ahead) at a screen point and depth: the projection's off-centre terms (the anti-aliasing's jitter) in. */
float3 RLViewAt(float2 uv, float z, float2 flip)
{
	float2 ndc = (uv * 2.0 - 1.0) * flip;
	return float3((ndc + float2(unity_CameraProjection._m02, unity_CameraProjection._m12)) /
	              float2(unity_CameraProjection._m00, unity_CameraProjection._m11) * z, z);
}

/** The screen point of a point in the camera's space (RLViewAt's inverse). */
float2 RLUvOf(float3 v, float2 flip)
{
	float2 ndc = float2(unity_CameraProjection._m00, unity_CameraProjection._m11) * v.xy / v.z -
	             float2(unity_CameraProjection._m02, unity_CameraProjection._m12);
	return ndc * flip * 0.5 + 0.5;
}

/**
 * The receiver's surface as the depth buffer has it (the camera's space, facing the camera): from
 * the pixels either side, each axis the side whose depth runs on more smoothly (not across an
 * edge). Not the normals buffer: that one carries the materials' normal maps and 8 bits.
 */
float3 RLSurfaceNormal(float2 uv, float3 p, float2 flip)
{
	float2 t = 1.0 / _ScreenParams.xy;
	float3 r = RLViewAt(uv + float2(t.x, 0.0), RLEyeDepth(uv + float2(t.x, 0.0)), flip) - p;
	float3 l = p - RLViewAt(uv - float2(t.x, 0.0), RLEyeDepth(uv - float2(t.x, 0.0)), flip);
	float3 u = RLViewAt(uv + float2(0.0, t.y), RLEyeDepth(uv + float2(0.0, t.y)), flip) - p;
	float3 d = p - RLViewAt(uv - float2(0.0, t.y), RLEyeDepth(uv - float2(0.0, t.y)), flip);
	float3 n = cross(abs(u.z) < abs(d.z) ? u : d, abs(r.z) < abs(l.z) ? r : l);
	n *= dot(n, p) > 0.0 ? -1.0 : 1.0;
	return n * rsqrt(max(dot(n, n), 1e-30));
}

/**
 * The contact shadow at a receiver: 1 lit, down to 0 for a caster found at the start. A ray from
 * the receiver toward the light, _RLContact.x of the picture's height long at the receiver's
 * distance (short of the camera), walked in _RLContactSteps steps across the screen, dense near
 * the receiver (_RLContact.w; even steps as long reached far worse: a thin caster close by was
 * stepped over), from a start turned by pixel and frame (interleaved gradient noise, Jimenez
 * 2014: the anti-aliasing averages it), its depth exact along the line (1/z runs linearly across
 * the screen). A step finds a caster where the depth buffer's surface stands in front of the ray
 * by less than the thickness (_RLContact.y of its depth up to RL_CONTACT_THIN, plus twice the step's own depth, so a
 * thick caster is not stepped over) and lies above the receiver's own plane -- a flat surface
 * cannot shade itself, which keeps the depth buffer's own steps (a far ground seen low under a
 * low sun) from shading it. The first caster decides; its shadow fades out over the reach's last
 * _RLContact.z.
 */
float RLContactLit(float2 uv, float2 pixel, float2 flip, float3 toLight)
{
	float z0 = RLEyeDepth(uv);
	float3 p = RLViewAt(uv, z0, flip);
	float3 l = mul((float3x3)unity_WorldToCamera, toLight);
	float reach = _RLContact.x * 2.0 * z0 / unity_CameraProjection._m11;
	reach = l.z < 0.0 ? min(reach, 0.5 * z0 / max(-l.z, 1e-30)) : reach;
	float3 e = p + l * reach;
	float2 duv = RLUvOf(e, flip) - uv;
	float inv0 = 1.0 / z0, inv1 = 1.0 / e.z;
	float3 n = RLSurfaceNormal(uv, p, flip);
	float steps = min(_RLContactSteps, RL_CONTACT_MAX_STEPS);
	float start = RLNoise(pixel);
	float2 size = _ScreenParams.xy;
	float shade = 0.0;
	float zLast = z0;

	[loop]
	for (int k = 0; k < RL_CONTACT_MAX_STEPS; k++)
	{
		if (k >= steps)
			break;
		float s = pow((k + start) / steps, _RLContact.w);
		float2 at = uv + duv * s;
		float2 centre = (floor(at * size) + 0.5) / size;
		float zb = RLEyeDepth(centre);
		float zr = 1.0 / lerp(inv0, inv1, s);
		float3 q = RLViewAt(centre, zb, flip);
		float front = zr - zb;
		float above = dot(q - p, n) - 0.01 * length(q - p) - RL_DEPTH_PRECISION * zb;
		if (all(at > 0.0) && all(at < 1.0) && front > RL_DEPTH_PRECISION * zr &&
		    front < RLContactThickness(zr) + 2.0 * abs(zr - zLast) && above > 0.0)
		{
			shade = 1.0 - smoothstep(1.0 - _RLContact.z, 1.0, s * zr * inv1);
			break;
		}
		zLast = zr;
	}
	return 1.0 - shade;
}

// ----------------------------------------------------------------------------------------------

/**
* Get camera space coord from depth and inv projection matrices
*/
inline float3 computeCameraSpacePosFromDepthAndInvProjMat(v2f i)
{
	float zdepth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uv.xy);

	#if defined(UNITY_REVERSED_Z)
		zdepth = 1 - zdepth;
	#endif

	// View position calculation for oblique clipped projection case.
	// this will not be as precise nor as fast as the other method
	// (which computes it from interpolated ray & depth) but will work
	// with funky projections.
	float4 clipPos = float4(i.uv.zw, zdepth, 1.0);
	clipPos.xyz = 2.0f * clipPos.xyz - 1.0f;
	float4 camPos = mul(unity_CameraInvProjection, clipPos);
	camPos.xyz /= camPos.w;
	camPos.z *= -1;
	return camPos.xyz;
}

/**
* Get camera space coord from depth and info from VS
*/
inline float3 computeCameraSpacePosFromDepthAndVSInfo(v2f i)
{
	float zdepth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uv.xy);

	// 0..1 linear depth, 0 at camera, 1 at far plane.
	float depth = lerp(Linear01Depth(zdepth), zdepth, unity_OrthoParams.w);
#if defined(UNITY_REVERSED_Z)
	zdepth = 1 - zdepth;
#endif

	// view position calculation for perspective & ortho cases
	float3 vposPersp = i.ray * depth;
	float3 vposOrtho = lerp(i.orthoPosNear, i.orthoPosFar, zdepth);
	// pick the perspective or ortho position as needed
	float3 camPos = lerp(vposPersp, vposOrtho, unity_OrthoParams.w);
	return camPos.xyz;
}

/**
 * PCF shadowmap filtering based on a 3x3 kernel (optimized with 4 taps)
 *
 * Algorithm: http://the-witness.net/news/2013/09/shadow-mapping-summary-part-1/
 * Implementation example: http://mynameismjp.wordpress.com/2013/09/10/shadow-maps/
 */
half sampleShadowmap_PCF3x3 (float4 coord, float2 receiverPlaneDepthBias)
{
	const float2 offset = float2(0.5,0.5);
	float2 uv = (coord.xy * _ShadowMapTexture_TexelSize.zw) + offset;
	float2 base_uv = (floor(uv) - offset) * _ShadowMapTexture_TexelSize.xy;
	float2 st = frac(uv);

	float2 uw = float2( 3-2*st.x, 1+2*st.x );
	float2 u = float2( (2-st.x) / uw.x - 1, (st.x)/uw.y + 1 );
	u *= _ShadowMapTexture_TexelSize.x;

	float2 vw = float2( 3-2*st.y, 1+2*st.y );
	float2 v = float2( (2-st.y) / vw.x - 1, (st.y)/vw.y + 1);
	v *= _ShadowMapTexture_TexelSize.y;

    half shadow;
	half sum = 0;

    sum += uw[0] * vw[0] * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u[0], v[0]), coord.z, receiverPlaneDepthBias) );
    sum += uw[1] * vw[0] * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u[1], v[0]), coord.z, receiverPlaneDepthBias) );
    sum += uw[0] * vw[1] * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u[0], v[1]), coord.z, receiverPlaneDepthBias) );
    sum += uw[1] * vw[1] * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u[1], v[1]), coord.z, receiverPlaneDepthBias) );

    shadow = sum / 16.0f;
    shadow = lerp (_LightShadowData.r, 1.0f, shadow);

    return shadow;
}

/**
 * PCF shadowmap filtering based on a 5x5 kernel (optimized with 9 taps)
 *
 * Algorithm: http://the-witness.net/news/2013/09/shadow-mapping-summary-part-1/
 * Implementation example: http://mynameismjp.wordpress.com/2013/09/10/shadow-maps/
 */
half sampleShadowmap_PCF5x5 (float4 coord, float2 receiverPlaneDepthBias)
{

#if defined(SHADOWS_NATIVE)

	const float2 offset = float2(0.5,0.5);
	float2 uv = (coord.xy * _ShadowMapTexture_TexelSize.zw) + offset;
	float2 base_uv = (floor(uv) - offset) * _ShadowMapTexture_TexelSize.xy;
	float2 st = frac(uv);

	float3 uw = float3( 4-3*st.x, 7, 1+3*st.x );
	float3 u = float3( (3-2*st.x) / uw.x - 2, (3+st.x)/uw.y, st.x/uw.z + 2 );
	u *= _ShadowMapTexture_TexelSize.x;

	float3 vw = float3( 4-3*st.y, 7, 1+3*st.y );
	float3 v = float3( (3-2*st.y) / vw.x - 2, (3+st.y)/vw.y, st.y/vw.z + 2 );
	v *= _ShadowMapTexture_TexelSize.y;

	// Real Light: the taps are placed from base_uv (the texel corner), but the receiver's depth is
	// coord.z at coord.xy -- its plane carried to base_uv first (Unity's own, off by up to a texel
	// along the slope, never showed: its receiver-plane bias ships off). 0 bias: Unity's depth.
	coord.z += dot(base_uv - coord.xy, receiverPlaneDepthBias);

	half shadow;
	half sum = 0.0f;

	half3 accum = uw * vw.x;
	sum += accum.x * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u.x,v.x), coord.z, receiverPlaneDepthBias) );
    sum += accum.y * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u.y,v.x), coord.z, receiverPlaneDepthBias) );
    sum += accum.z * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u.z,v.x), coord.z, receiverPlaneDepthBias) );

	accum = uw * vw.y;
    sum += accum.x *  UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u.x,v.y), coord.z, receiverPlaneDepthBias) );
    sum += accum.y *  UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u.y,v.y), coord.z, receiverPlaneDepthBias) );
    sum += accum.z *  UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u.z,v.y), coord.z, receiverPlaneDepthBias) );

	accum = uw * vw.z;
    sum += accum.x * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u.x,v.z), coord.z, receiverPlaneDepthBias) );
    sum += accum.y * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u.y,v.z), coord.z, receiverPlaneDepthBias) );
    sum += accum.z * UNITY_SAMPLE_SHADOW( _ShadowMapTexture, combineShadowcoordComponents( base_uv, float2(u.z,v.z), coord.z, receiverPlaneDepthBias) );

    shadow = sum / 144.0f;

#else // #if defined(SHADOWS_NATIVE)

	// when we don't have hardware PCF sampling, then the above 5x5 optimized PCF really does not work.
	// Fallback to a simple 3x3 sampling with averaged results.

	half shadow = 0;
	float2 base_uv = coord.xy;
	float2 ts = _ShadowMapTexture_TexelSize.xy;
	shadow += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, combineShadowcoordComponents(base_uv, float2(-ts.x,-ts.y), coord.z, receiverPlaneDepthBias));
	shadow += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, combineShadowcoordComponents(base_uv, float2(    0,-ts.y), coord.z, receiverPlaneDepthBias));
	shadow += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, combineShadowcoordComponents(base_uv, float2( ts.x,-ts.y), coord.z, receiverPlaneDepthBias));
	shadow += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, combineShadowcoordComponents(base_uv, float2(-ts.x,    0), coord.z, receiverPlaneDepthBias));
	shadow += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, combineShadowcoordComponents(base_uv, float2(    0,    0), coord.z, receiverPlaneDepthBias));
	shadow += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, combineShadowcoordComponents(base_uv, float2( ts.x,    0), coord.z, receiverPlaneDepthBias));
	shadow += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, combineShadowcoordComponents(base_uv, float2(-ts.x, ts.y), coord.z, receiverPlaneDepthBias));
	shadow += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, combineShadowcoordComponents(base_uv, float2(    0, ts.y), coord.z, receiverPlaneDepthBias));
	shadow += UNITY_SAMPLE_SHADOW(_ShadowMapTexture, combineShadowcoordComponents(base_uv, float2( ts.x, ts.y), coord.z, receiverPlaneDepthBias));
	shadow /= 9.0;

#endif // else of #if defined(SHADOWS_NATIVE)

	// Real Light: the share lit, the light's strength applied by the caller (after the contact
	// shadow): lerp (_LightShadowData.r, 1.0f, shadow) as Unity's.
    return shadow;
}

/**
 *	Samples the shadowmap at the given coordinates.
 */
half unity_sampleShadowmap( float4 coord )
{
	half shadow = UNITY_SAMPLE_SHADOW(_ShadowMapTexture,coord);
	shadow = lerp(_LightShadowData.r, 1.0, shadow);
	return shadow;
}

/**
 *	Hard shadow
 */
fixed4 frag_hard (v2f i) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i); // required for sampling the correct slice of the shadow map render texture array

	float3 vpos = computeCameraSpacePosFromDepth(i);

	float4 wpos = mul (unity_CameraToWorld, float4(vpos,1));

	// Real Light: the cascade, across a transition band when it is on.
	float debugChance;
	fixed4 cascadeWeights = RLCascadeWeights(wpos.xyz, vpos.z, i.pos.xy, debugChance);

	// Real Light: off the receiver's own surface, then its fractional margin (a single tap).
	float2 flip = RLScreenFlip(vpos, i.uv.xy);
	float3 normal = RLReceiverNormal(i.uv.xy);
	wpos = RLOffsetReceiver(wpos, normal, cascadeWeights);
	float4 coord = GET_SHADOW_COORDINATES(wpos, cascadeWeights);
	coord.z += RLTowardLight(RLReceiverPlane(normal, cascadeWeights) * (_RLShadowPlane * RLPlaneShare(RLFacing(normal, cascadeWeights))));

	// Real Light: the contact shadow where the map leaves the receiver lit at all (unity_sampleShadowmap's tap, the strength after).
	half share = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, coord);
	half contact = 1.0;
	float3 toLight = RLToLight();
	UNITY_BRANCH
	if (_RLContact.x > 0.0 && share > 0.0 && dot(cascadeWeights, float4(1, 1, 1, 1)) > 0.0 && dot(normal, toLight) > 0.0)
		contact = RLContactLit(i.uv.xy, i.pos.xy, flip, toLight);
	half shadow = lerp(_LightShadowData.r, 1.0, min(share, contact));

	fixed4 res = shadow;
	return res;
}

/**
 *	Soft Shadow (SM 3.0)
 */
fixed4 frag_pcf5x5(v2f i) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i); // required for sampling the correct slice of the shadow map render texture array

	float3 vpos = computeCameraSpacePosFromDepth(i);

	// sample the cascade the pixel belongs to
	float4 wpos = mul(unity_CameraToWorld, float4(vpos,1));
	// Real Light: the cascade, across a transition band when it is on.
	float debugChance;
	fixed4 cascadeWeights = RLCascadeWeights(wpos.xyz, vpos.z, i.pos.xy, debugChance);

	// Real Light: off the receiver's own surface, and its plane for every tap.
	float2 flip = RLScreenFlip(vpos, i.uv.xy);
	float3 normal = RLReceiverNormal(i.uv.xy);
	wpos = RLOffsetReceiver(wpos, normal, cascadeWeights);
	float4 coord = GET_SHADOW_COORDINATES(wpos, cascadeWeights);

	float2 receiverPlaneDepthBiasCascade0 = 0.0;
	float planeShare = RLPlaneShare(RLFacing(normal, cascadeWeights));
	float2 fullPlane = RLReceiverPlane(normal, cascadeWeights) * _RLShadowPlane;
	float2 receiverPlaneDepthBias = fullPlane * planeShare;
	float zOwn = coord.z;
	coord.z += RLTowardLight(receiverPlaneDepthBias);
#if UNITY_USE_RECEIVER_PLANE_BIAS
	// Reveiver plane depth bias: need to calculate it based on shadow coordinate
	// as it would be in first cascade; otherwise derivatives
	// at cascade boundaries will be all wrong. So compute
	// it from cascade 0 UV, and scale based on which cascade we're in.
	//
	float3 coordCascade0 = getShadowCoord_SingleCascade(wpos);
	receiverPlaneDepthBiasCascade0 = getReceiverPlaneDepthBias(coordCascade0.xyz);
	float biasMultiply = dot(cascadeWeights,unity_ShadowCascadeScales);

	receiverPlaneDepthBias = receiverPlaneDepthBiasCascade0 * biasMultiply;

	// Static depth biasing to make up for incorrect fractional
	// sampling on the shadow map grid; from "A Sampling of Shadow Techniques"
	// (http://mynameismjp.wordpress.com/2013/09/10/shadow-maps/)
	float fractionalSamplingError = 2 * dot(_ShadowMapTexture_TexelSize.xy, abs(receiverPlaneDepthBias));
	coord.z -= min(fractionalSamplingError, UNITY_RECEIVER_PLANE_MIN_FRACTIONAL_ERROR);
#endif


	// Real Light: the contact shadow where the map leaves the receiver lit at all (and facing the
	// light: the lighting pass gives the rest nothing), then the light's strength.
	half share = sampleShadowmap_PCF5x5(coord, receiverPlaneDepthBias);

	// Real Light: soft shadows -- the blocker search, then the disk in the 5x5's place near any
	// blocker, as the plane's share (where the sun grazes the receiver the 5x5 stays).
	float debugRadius = 0.0;
	float debugFound = 0.0;
	// Real Light: the aureole's own shadow -- the same search and disk for a light _RLAureoleShadow.x
	// across (the sky round the sun, tens of degrees), up to y texels -- into the mask's green, which
	// the lighting pass reads for it. Without: the sun's.
	half shareAureole = -1.0;
#if defined(SHADER_API_D3D11)
	UNITY_BRANCH
	if (_RLAureoleShadow.x > 0.0 && planeShare > 0.0 && dot(cascadeWeights, float4(1, 1, 1, 1)) > 0.0)
	{
		float perMetre = length(RLShadowRow(2, cascadeWeights));
		float4 tile = RLCascadeTile(wpos.xyz, coord.xy, cascadeWeights);
		float angle = 6.2831853 * RLNoise(i.pos.xy + 17.0);
		float zPlane = zOwn + RLTowardLight(fullPlane);
		float2 blockers = RLBlockers(coord.xy, zPlane, fullPlane, tile, angle, perMetre, _RLAureoleShadow.y);
		float radius = min(0.5 * _RLAureoleShadow.x * blockers.y / max(RLTexelMetres(cascadeWeights), 1e-6), _RLAureoleShadow.y);
		shareAureole = blockers.x > 0.0 ? lerp(share, RLDiskShadow(coord.xy, zPlane, fullPlane, tile, angle + 1.0, max(radius, 1.0)), planeShare) : 1.0;
	}
	UNITY_BRANCH
	if (_RLPenumbra.x > 0.0 && planeShare > 0.0 && dot(cascadeWeights, float4(1, 1, 1, 1)) > 0.0)
	{
		float perMetre = length(RLShadowRow(2, cascadeWeights));
		float4 tile = RLCascadeTile(wpos.xyz, coord.xy, cascadeWeights);
		float angle = 6.2831853 * RLNoise(i.pos.xy);
		float zPlane = zOwn + RLTowardLight(fullPlane);
		float2 blockers = RLBlockers(coord.xy, zPlane, fullPlane, tile, angle, perMetre, _RLPenumbra.y);
		debugFound = blockers.x;
		UNITY_BRANCH
		if (blockers.x > 0.0 && (blockers.x < 1.0 || share > 0.0))
		{
			float radius = min(0.5 * _RLPenumbra.x * blockers.y / max(RLTexelMetres(cascadeWeights), 1e-6), _RLPenumbra.y);
			radius = lerp(_RLPenumbra.z, max(radius, _RLPenumbra.w), planeShare);
			debugRadius = radius;
			share = lerp(share, RLDiskShadow(coord.xy, zPlane, fullPlane, tile, angle + 1.0, radius), planeShare);
		}
	}
#endif

	half contact = 1.0;
	float3 toLight = RLToLight();
	UNITY_BRANCH
	if (_RLContact.x > 0.0 && share > 0.0 && dot(cascadeWeights, float4(1, 1, 1, 1)) > 0.0 && dot(normal, toLight) > 0.0)
		contact = RLContactLit(i.uv.xy, i.pos.xy, flip, toLight);
	half shadow = lerp(_LightShadowData.r, 1.0f, min(share, contact));
	half shadowAureole = shareAureole < 0.0 ? shadow : lerp(_LightShadowData.r, 1.0f, min(shareAureole, contact));
	float debugContact = contact;
	float3 debugView = RLViewAt(i.uv.xy, RLEyeDepth(i.uv.xy), flip);
	float debugRebuilt = saturate(length(debugView - vpos) / (0.001 * vpos.z)) * 0.5 + (flip.y > 0.0 ? 0.0 : 0.25) + (flip.x > 0.0 ? 0.0 : 0.125);
	float debugMargin = abs(RLTowardLight(receiverPlaneDepthBias)) / max(length(RLShadowRow(2, cascadeWeights)), 1e-9) / 4.0;
	float debugLit = (shadow - _LightShadowData.r) / max(1.0 - _LightShadowData.r, 1e-4);
	float debugTexel = RLTexelMetres(cascadeWeights) / 2.0;
	float debugRange = 1.0 / max(length(RLShadowRow(2, cascadeWeights)), 1e-9) / 400.0;
	float debugCascade = dot(cascadeWeights, float4(0.25, 0.5, 0.75, 1.0));
	shadow = _RLShadowDebug > 9.5 ? debugChance : _RLShadowDebug > 8.5 ? debugFound : _RLShadowDebug > 7.5 ? debugRadius / 16.0 : _RLShadowDebug > 6.5 ? debugRebuilt : _RLShadowDebug > 5.5 ? debugContact : _RLShadowDebug > 4.5 ? debugCascade : _RLShadowDebug > 3.5 ? debugRange : _RLShadowDebug > 2.5 ? debugTexel :
	         _RLShadowDebug > 1.5 ? debugLit : _RLShadowDebug > 0.5 ? debugMargin : shadow;
	shadowAureole = _RLShadowDebug > 0.5 ? shadow : shadowAureole;


	// Blend between shadow cascades if enabled
	//
	// Not working yet with split spheres, and no need when 1 cascade
#if UNITY_USE_CASCADE_BLENDING && !defined(SHADOWS_SPLIT_SPHERES) && !defined(SHADOWS_SINGLE_CASCADE)
	half4 z4 = (float4(vpos.z,vpos.z,vpos.z,vpos.z) - _LightSplitsNear) / (_LightSplitsFar - _LightSplitsNear);
	half alpha = dot(z4 * cascadeWeights, half4(1,1,1,1));

	UNITY_BRANCH
		if (alpha > 1 - UNITY_CASCADE_BLEND_DISTANCE)
		{
			// get alpha to 0..1 range over the blend distance
			alpha = (alpha - (1 - UNITY_CASCADE_BLEND_DISTANCE)) / UNITY_CASCADE_BLEND_DISTANCE;

			// sample next cascade
			cascadeWeights = fixed4(0, cascadeWeights.xyz);
			coord = GET_SHADOW_COORDINATES(wpos, cascadeWeights);

#if UNITY_USE_RECEIVER_PLANE_BIAS
			biasMultiply = dot(cascadeWeights,unity_ShadowCascadeScales);
			receiverPlaneDepthBias = receiverPlaneDepthBiasCascade0 * biasMultiply;
			fractionalSamplingError = 2 * dot(_ShadowMapTexture_TexelSize.xy, abs(receiverPlaneDepthBias));
			coord.z -= min(fractionalSamplingError, UNITY_RECEIVER_PLANE_MIN_FRACTIONAL_ERROR);
#endif

			half shadowNextCascade = sampleShadowmap_PCF3x3(coord, receiverPlaneDepthBias);

			shadow = lerp(shadow, shadowNextCascade, alpha);
			shadowAureole = lerp(shadowAureole, shadowNextCascade, alpha);
		}
#endif

	// The sun's in red (what Unity's lighting pass reads), the aureole's in green.
	return fixed4(shadow, shadowAureole, shadow, shadow);
}
ENDCG


// ----------------------------------------------------------------------------------------
// Subshader for hard shadows:
// Just collect shadows into the buffer. Used on pre-SM3 GPUs and when hard shadows are picked.

SubShader {
	Tags{ "ShadowmapFilter" = "HardShadow" }
	Pass {
		ZWrite Off ZTest Always Cull Off

		CGPROGRAM
		#pragma target 3.5
		#pragma vertex vert
		#pragma fragment frag_hard
		#pragma multi_compile_shadowcollector

		inline float3 computeCameraSpacePosFromDepth(v2f i)
		{
			return computeCameraSpacePosFromDepthAndVSInfo(i);
		}
		ENDCG
	}
}

// ----------------------------------------------------------------------------------------
// Subshader for hard shadows:
// Just collect shadows into the buffer. Used on pre-SM3 GPUs and when hard shadows are picked.
// This version does inv projection at the PS level, slower and less precise however more general.

SubShader {
	Tags{ "ShadowmapFilter" = "HardShadow_FORCE_INV_PROJECTION_IN_PS" }
	Pass{
		ZWrite Off ZTest Always Cull Off

		CGPROGRAM
		#pragma target 3.5
		#pragma vertex vert
		#pragma fragment frag_hard
		#pragma multi_compile_shadowcollector

		inline float3 computeCameraSpacePosFromDepth(v2f i)
		{
			return computeCameraSpacePosFromDepthAndInvProjMat(i);
		}
		ENDCG
	}
}

// ----------------------------------------------------------------------------------------
// Subshader that does PCF 5x5 filtering while collecting shadows.
// Requires SM3 GPU.

Subshader {
	Tags {"ShadowmapFilter" = "PCF_5x5"}
	Pass {
		ZWrite Off ZTest Always Cull Off

		CGPROGRAM
		#pragma vertex vert
		#pragma fragment frag_pcf5x5
		#pragma multi_compile_shadowcollector
		#pragma target 3.5

		inline float3 computeCameraSpacePosFromDepth(v2f i)
		{
			return computeCameraSpacePosFromDepthAndVSInfo(i);
		}
		ENDCG
	}
}

// ----------------------------------------------------------------------------------------
// Subshader that does PCF 5x5 filtering while collecting shadows.
// Requires SM3 GPU.
// This version does inv projection at the PS level, slower and less precise however more general.

Subshader{
	Tags{ "ShadowmapFilter" = "PCF_5x5_FORCE_INV_PROJECTION_IN_PS" }
	Pass{
		ZWrite Off ZTest Always Cull Off

		CGPROGRAM
		#pragma vertex vert
		#pragma fragment frag_pcf5x5
		#pragma multi_compile_shadowcollector
		#pragma target 3.5

		inline float3 computeCameraSpacePosFromDepth(v2f i)
		{
			return computeCameraSpacePosFromDepthAndInvProjMat(i);
		}
		ENDCG
	}
}

Fallback Off
}
