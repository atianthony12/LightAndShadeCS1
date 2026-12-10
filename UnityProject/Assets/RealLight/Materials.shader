// Real Light's materials: the specular layer every real surface has and the game's never draws --
// a dielectric's reflection of the sky and of the sun (about 4% at normal view, more toward
// grazing), with the diffuse giving up what it reflects (RealLight/Lighting/Materials.cs does the
// same per pixel on the CPU; MaterialLayer.cs draws it; pass 1 below adds the sun's glint on roads and
// bare ground). Pass 0 on the main camera after the final
// pass of the game's legacy deferred lighting: colour x (1 - layer's albedo) + the layer, by the
// blend (One SrcAlpha), the alpha left alone. Every surface the game's shaders light takes it
// (buildings, roads, terrain, trees, props, vehicles); what is drawn later (water, glass, the sky)
// covers it. Nothing of the game's is changed: detached, the game's own picture.
//
// GGX (Walter, Marschner, Li, Torrance 2007), the height-correlated Smith visibility (Heitz 2014),
// Schlick's Fresnel (1994) from F0 = 0.04; the sky by the split sum (Karis 2013), its DFG term this
// very lobe's (integrated on the CPU), from Real Light's reflection cube at Unity's mip for the roughness; specular
// occlusion from the shade by pixel's open share (Lagarde and de Rousiers 2014), the hidden part
// reflecting the city; the sun's highlight in the sun's own shadow, copied from the screen's shadow
// mask (LightEvent.AfterScreenspaceMask) without the share a shadow strength under 1 lets through.
//
// Units are the light buffer's: the sun's colour as the lighting pass gets it (E / pi), the sky as
// radiance -- what a white Lambert surface shows (Unity leaves out the 1/pi).
//
// Screen-space reflections (2026-12-02, the row MaterialScreenReflections, off by default; Trace below): a pixel of
// the materials by pixel smooth enough follows its mirror ray through this frame's depth, and where it meets what the
// screen shows, reflects that surface as the last frame's picture had it (the shade by pixel's bounce history) in
// place of the cube and the one city colour.
//
// The back-scatter lobe (2026-12-03, the row GlintBack, off by default; BackLobe below): added to the sun's highlight in
// pass 0 (the metal's mirror too) and to the ground glint in pass 1, so a surface shines with the sun behind the camera.

Shader "RealLight/Materials"
{
SubShader
{
ZTest Always ZWrite Off Cull Off
ColorMask RGB

CGINCLUDE
	#include "UnityCG.cginc"

	sampler2D_float _CameraDepthTexture;
	sampler2D _CameraNormalsTexture;
	sampler2D _RLSunMask;      // the sun's screen-space shadow mask (white: none drawn)
	// The sun's cookie (2026-12-09, the author: "the sun glints should be blocked by the Volumetric clouds"): Volumetric
	// Weather's cloud shadows are the sun's cookie, which Unity applies only in the lighting pass; this layer's glints are
	// added after it, so they read it here (MaterialLayer.SetCookie): world -> its uv, its alpha as Unity reads a directional
	// cookie; _RLMatCookieOn 0 (no cookie): white, today's values.
	sampler2D _RLMatCookie;
	float4x4 _RLMatCookieMatrix;
	float _RLMatCookieOn;

	float SunCookie(float3 wpos)
	{
		float c = tex2Dlod(_RLMatCookie, float4(mul(_RLMatCookieMatrix, float4(wpos, 1.0)).xy, 0.0, 0.0)).a;
		return lerp(1.0, saturate(c), saturate(_RLMatCookieOn));
	}
	sampler2D _RLIndirectRaw;  // the shade by pixel's result, a: the open share (white: none drawn)
	sampler2D _RLBentRaw;      // the shade by pixel's bent normal (world; zero where none is drawn)
	float4 _RLBent;            // x: the bent normal's share (0: the specular occlusion is Lagarde's)
	samplerCUBE _RLMatCube;    // Real Light's reflection cube (radiance x its gain)

	float4 _RLMat;        // x: roughness (perceptual), y: strength, z: the cube's mip, w: alpha (roughness^2)
	float4 _RLMatSun;     // rgb: the sun's light colour (the lighting pass's), w: 1 - its shadow strength
	float4 _RLMatSunDir;  // xyz: toward the sun
	float4 _RLMatUngain;  // rgb: 1 / the cube's gain, per channel
	float4 _RLMatCity;    // rgb: what the hidden part of the sky reflects (the city's walls, lit)
	float _RLMatDebug;    // 1: the mask, open share, n.v; 2: the world position / 1000; 3: the sky read; 4: the normal
	float _RLMatAlbedo[32]; // the layer's directional albedo over sqrt(n.v) (Materials.AlbedoTable)
	// The material by pixel (x 0 = none, the row off). The normals' alpha: under 0.5 a thin surface, 1 no
	// material known (the layer's one roughness and strength), between them this surface's own
	// roughness, Materials.ChannelRoughness (BuildingSurface.shader writes it); y: its strength.
	float4 _RLMatChannel;
	float _RLMatGrid[256];  // 8 x 32: AlbedoTable at each of Materials.GridRoughness' roughnesses

	float4 _RLMatSunWhole;  // rgb: the sun's light colour (the lighting pass's), whole: the material by pixel's sun (no glints share)
	sampler2D _RLLightCopy; // the light buffer as the lighting pass left it (IndirectLight keeps it to the camera's end)
	float _RLLightKept;     // 1 while _RLLightCopy is this frame's (the shade by pixel drew)
	float _RLLightLdr;      // 1: the light buffer holds exp2(-light)
	float4 _RLAmb[9];       // the ambient probe the surfaces get (ShadeSH9's polynomial, rgb)
	#define SH_LIGHT(c, n) (c[0].rgb + c[1].rgb * n.y + c[2].rgb * n.z + c[3].rgb * n.x + c[4].rgb * (n.x * n.y) + c[5].rgb * (n.y * n.z) + c[6].rgb * (3.0 * n.z * n.z - 1.0) + c[7].rgb * (n.x * n.z) + c[8].rgb * (n.x * n.x - n.y * n.y))

	static const float F0 = 0.04;
	// Materials.GrassFrom / GrassFull: green over its brightest other channel, as a share of green.
	#define GRASS_FROM 0.03
	#define GRASS_FULL 0.12

	float4 _RLMatGround;        // x: strength (1 = a real dielectric's), y: GGX's alpha (roughness^2), z: the share grass keeps,
	                            // w: the share of the sun's glints a tree keeps (Materials.TreeKeep), both passes

	// A tree's pixel (Materials.IsTree): its normals' alpha under 0.5. In the normal view only trees write that
	// (2026-12-02, the game's INFOMODE_OFF programs read): the game's and Volumetric Weather's 0, Real Light's
	// Materials.TreeMark 0.25; terrain 1, roads, props, vehicles and buildings max(.., 1) = 1, grass none, the
	// material by pixel 0.5..1. A wire's thin edge (its coverage) passes too, which does no harm.
	bool IsTree(float2 uv)
	{
		return tex2Dlod(_CameraNormalsTexture, float4(uv, 0.0, 0.0)).a < 0.5;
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

	// The world normal, without the normals buffer's 8-bit offset (as RealLight/SunLight and Indirect).
	float3 WorldNormal(float2 uv)
	{
		float3 n = tex2Dlod(_CameraNormalsTexture, float4(uv, 0.0, 0.0)).rgb * 2.0 - 1.0;
		n = (abs(n) > 1.5 / 255.0) * n;
		return normalize(n + float3(0.0, 1e-6, 0.0));
	}

	// The camera's own space at this screen point and depth (as RealLight/Indirect).
	float3 ViewPos(float2 uv, float depth)
	{
		return float3((uv * 2.0 - 1.0) / float2(unity_CameraProjection._m00, unity_CameraProjection._m11) * depth, depth);
	}

	// What the layer reflects of a uniform sky at this n.v: its own lobe integrated on the CPU
	// (Materials.AlbedoTable), 32 entries over sqrt(n.v), linear between them.
	float LayerAlbedo(float nv)
	{
		float t = sqrt(saturate(nv)) * 31.0;
		float i = min(floor(t), 30.0);
		return lerp(_RLMatAlbedo[(int)i], _RLMatAlbedo[(int)i + 1], t - i);
	}

	// pi D Vis F n.l: the sun's highlight per unit of its light colour (Materials.Sun).
	// _RLMatGrid at this roughness and n.v (Materials.AlbedoGrid), bilinear.
	float GridAlbedo(float nv, float roughness)
	{
		float t = sqrt(saturate(nv)) * 31.0;
		float i = min(floor(t), 30.0);
		float g = saturate((roughness - 0.1) / 0.9) * 7.0;
		float j = min(floor(g), 6.0);
		int low = (int)j * 32 + (int)i, high = low + 32;
		float near = lerp(_RLMatGrid[low], _RLMatGrid[low + 1], t - i);
		float far = lerp(_RLMatGrid[high], _RLMatGrid[high + 1], t - i);
		return lerp(near, far, g - j);
	}

	float SunLobe(float3 n, float3 v, float3 l, float nv, float alpha, float f0)
	{
		float nl = dot(n, l);
		float3 hv = l + v;
		float3 h = hv * rsqrt(max(dot(hv, hv), 1e-8));
		float nh = max(dot(n, h), 0.0);
		float m = 1.0 - saturate(dot(l, h));
		float a2 = alpha * alpha;
		float d = nh * nh * (a2 - 1.0) + 1.0;
		float distribution = a2 / (UNITY_PI * d * d);
		float nlp = max(nl, 0.0);
		float gv = nlp * sqrt(nv * nv * (1.0 - a2) + a2);
		float gl = nv * sqrt(nlp * nlp * (1.0 - a2) + a2);
		float visibility = 0.5 / max(gv + gl, 1e-9);
		float fresnel = f0 + (1.0 - f0) * (m * m * m * m * m);
		return nl > 0.0 ? UNITY_PI * distribution * visibility * fresnel * nl : 0.0;
	}

	float SunHighlight(float3 n, float3 v, float3 l, float nv, float alpha)
	{
		return SunLobe(n, v, l, nv, alpha, F0);
	}

	// The back-scatter lobe (2026-12-03, the row GlintBack; Shine.Back, the same in SunLight.shader): pi D Vis rho n.l with
	// the back vector in place of the half vector -- the sun mirrored about the normal, plus the view, made unit (Belcour,
	// Pacanowski, Delahaie, Laville-Geay, Eupherte 2014): D whole where the eye looks along the sun's own direction, shine
	// with the sun behind the camera. rho constant (no Fresnel rise: bounded at grazing and on metals). x: rho (0: none,
	// skipped whole, today's values), y: its alpha (Shine.BackRoughness). Added to each sun glint below, under its own strength.
	float4 _RLGlintBack;
	float BackLobe(float3 n, float3 v, float3 l, float nv, float alpha, float rho)
	{
		float nl = dot(n, l);
		float3 bv = (2.0 * nl) * n - l + v;
		float3 hb = bv * rsqrt(max(dot(bv, bv), 1e-8));
		float nh = max(dot(n, hb), 0.0);
		float a2 = alpha * alpha;
		float d = nh * nh * (a2 - 1.0) + 1.0;
		float distribution = a2 / (UNITY_PI * d * d);
		float nlp = max(nl, 0.0);
		float gv = nlp * sqrt(nv * nv * (1.0 - a2) + a2);
		float gl = nv * sqrt(nlp * nlp * (1.0 - a2) + a2);
		float visibility = 0.5 / max(gv + gl, 1e-9);
		return nl > 0.0 ? UNITY_PI * distribution * visibility * rho * nl : 0.0;
	}

	// The solid angle (sr) two caps of angular radii a and b, their centres d apart, share on the sphere:
	// the lens = 2 A (1 - cos a) + 2 B (1 - cos b) - 2 (A + B + C - pi), A, B, C the triangle's angles at
	// the two centres and at the rim (spherical law of cosines), or a whole cap inside the other.
	float CapOverlap(float a, float b, float d)
	{
		float ca = cos(a), cb = cos(b), cd = cos(d);
		float sa = max(sin(a), 1e-4), sb = max(sin(b), 1e-4), sd = max(sin(d), 1e-4);
		float angleA = acos(clamp((cb - ca * cd) / (sa * sd), -1.0, 1.0));
		float angleB = acos(clamp((ca - cb * cd) / (sb * sd), -1.0, 1.0));
		float angleC = acos(clamp((cd - ca * cb) / (sa * sb), -1.0, 1.0));
		float lens = 2.0 * angleA * (1.0 - ca) + 2.0 * angleB * (1.0 - cb) - 2.0 * (angleA + angleB + angleC - UNITY_PI);
		float inside = 2.0 * UNITY_PI * (1.0 - cos(min(a, b)));
		return d >= a + b ? 0.0 : (d <= abs(a - b) ? inside : lens);
	}

	// The specular occlusion (Jimenez et al. 2016, GTSO): the share of the specular lobe round the
	// reflection r that the open cone round the bent normal covers. The open cone's half angle is that of a
	// uniform cap of the open share (share = 1 - cos), the lobe's is atan(alpha). Off, or with no bent
	// normal: Lagarde and de Rousiers' occlusion from the open share, as before.
	float SpecularOcclusion(float nv, float open, float alpha, float3 r, float4 bentRaw)
	{
		float lagarde = saturate(pow(nv + open, exp2(-16.0 * alpha - 1.0)) - 1.0 + open);
		float bentLength = length(bentRaw.xyz);
		float3 bent = bentRaw.xyz / max(bentLength, 1e-6);
		float visible = acos(clamp(1.0 - open, -1.0, 1.0));
		float lobe = max(atan(alpha), 0.01);
		float d = acos(clamp(dot(bent, r), -1.0, 1.0));
		float gtso = saturate(CapOverlap(visible, lobe, d) / (2.0 * UNITY_PI * (1.0 - cos(lobe))));
		return _RLBent.x > 0.0 && bentLength > 1e-3 ? gtso : lagarde;
	}

	// ---- Screen-space reflections (2026-12-02, the row MaterialScreenReflections, off by default) ------------------------
	// The picture reflected is the one the shade by pixel already keeps for its bounce (IndirectLight's history, Indirect.shader
	// pass 3): the last frame's picture at half size as it stood after the final pass -- THIS LAYER INCLUDED (it is first
	// after the final pass, MaterialLayer.KeepFirst; the history's buffer comes after it), the ground glint too; not the sky
	// (drawn later: black there, and the history marks every texel touching it unmatched), water, glass, particles or the
	// game's fog (drawn after). Linear colour in the camera target's units, which are this layer's (a white Lambert surface
	// shows its light): _RLLightLdr speaks of the light buffer only, the picture is never exp2-encoded. Each texel's a is its
	// depth ahead; non-finite texels are dropped and the colour held within 0..HISTORY_MOST when it is written.
	sampler2D _RLBounceHistory;
	float4x4 _RLPrevWorldToView; // the last render's camera: world to its own space (z ahead)
	float4 _RLPrevProj;          // its projection's _m00, _m11
	float4 _RLBounce;            // x: 1 while the history is this camera's last frame (IndirectLight.PreCull), y: the depth tolerance (a share)
	float4 _RLHistorySize;       // xy: the history's size in pixels, zw: 1 / that
	// x: the row's share (0: no trace, the program path today's), y: the frame turning the rays' start (0 unless Real
	// Light's TAA averages it), z: the most steps (Materials.TraceSteps), w: the reach (m, Materials.TraceReach).
	float4 _RLMatTrace;

	// Materials.Trace* (tools\test-material-shader.ps1 checks the two agree).
	#define TRACE_MOST_STEPS 32
	#define TRACE_STEP_PIXELS 8.0
	#define TRACE_LINES 1080.0
	#define TRACE_LEAST_STEPS 6.0
	#define TRACE_SHARP 0.30
	#define TRACE_NONE 0.45
	#define TRACE_EDGE 0.06
	#define TRACE_TOWARD_FROM -0.05
	#define TRACE_TOWARD_FULL 0.25
	#define TRACE_FACE 0.2
	#define TRACE_END 0.8
	#define TRACE_MOST_TAP 12.0
	// A walk gives up after this many crossings that were not ON a surface (behind a tree, past a pole): its reads stay
	// bounded -- at most TRACE_MOST_STEPS + 5 x (this + 1: the crossings missed and the one met) depth reads, then one normal
	// and five history taps (58 reads in all).
	#define TRACE_MOST_TRIES 3.0
	// The steps' spacing along the way (dense near the surface, where a close wall or a car's own neighbour stands).
	#define TRACE_SPREAD 1.5
	#define HISTORY_MOST 1000.0

	// A number in every channel, not an infinity or a NaN -- told by its bits (as Indirect.shader's).
	bool Finite(float4 c)
	{
		return all((asuint(c) & 0x7F800000u) != 0x7F800000u);
	}

	// Every channel that is no number made 0, by integer arithmetic on its bits (as Indirect.shader's: a select's both
	// sides must be numbers on OpenGL, and a mask made from a comparison is folded back into a select).
	float4 ZeroNonFinite(float4 c)
	{
		uint4 m = min(0x7F800000u - (asuint(c) & 0x7F800000u), 1u) * 0xFFFFFFFFu;
		return asfloat(asuint(c) & m);
	}

	// For the debug view 7 (the tests): the footprint in the history's pixels, where along the way the hit lies, the steps.
	static float3 traceInfo = float3(0.0, -1.0, 0.0);

	// The screen point of a point of the camera's own space (ViewPos's inverse).
	float2 UvOf(float3 q)
	{
		return q.xy * float2(unity_CameraProjection._m00, unity_CameraProjection._m11) / max(q.z, 1e-4) * 0.5 + 0.5;
	}

	float EyeDepthAt(float2 uv)
	{
		return LinearEyeDepth(tex2Dlod(_CameraDepthTexture, float4(uv, 0.0, 0.0)).r);
	}

	// One tap of the last frame's picture: its colour and weight 1 where it shows a surface at `ahead` metres along that
	// frame's view (within `tolerance` of it, a number, on the history), else nothing (as Indirect.shader's Theirs).
	float4 HistoryTap(float2 uvp, float ahead, float tolerance)
	{
		float4 h = tex2Dlod(_RLBounceHistory, float4(uvp, 0.0, 0.0));
		bool seen = ahead > 0.0 && all(uvp > 0.0) && all(uvp < 1.0) && Finite(h) && abs(h.a - ahead) < tolerance * ahead;
		// Each side of the select a number: Unity 5.6's OpenGL translation writes it as mix(0, x, b), and a NaN times 0 is
		// a NaN (2026-12-05).
		return seen ? float4(clamp(ZeroNonFinite(h).rgb, 0.0, HISTORY_MOST), 1.0) : float4(0.0, 0.0, 0.0, 0.0);
	}

	// The city the mirror ray meets: rgb its colour in the last frame's picture, a how sure (0: nothing met), from the
	// pixel at p (camera space) with normal n and mirror ray r (world), GGX alpha `alpha`.
	// - The walk (as the contact shadows' RLContactLit and the lamps' LampLitWide): from just off the surface to the reach,
	//   cut where it leaves the screen and short of the near plane, in steps across the screen counted on a TRACE_LINES-line
	//   screen (one per TRACE_STEP_PIXELS, TRACE_LEAST_STEPS..the most), denser near the surface, from a start turned by
	//   pixel and frame (interleaved gradient noise, Jimenez 2014; the frame only while the TAA averages it). Its depth exact
	//   along the line (1/z runs linearly across the screen).
	// - A step meets something where the screen's surface stands in front of the ray by less than the thickness (half a
	//   metre or 2% of the depth, plus twice the step's own depth, so a thick wall is not stepped over); halved down four
	//   times to the crossing; taken only where the crossing lies ON what the screen shows there and above the pixel's own
	//   plane (Volumetric Weather's wet streets, 2026-11-27: a ray passing behind a tree refined onto its outline, far behind
	//   it, and the puddles trailed dark skirts) -- else the walk goes on. Never the sky.
	// - How sure: the hit's surface facing the ray, away from the screen's edge, short of the reach's end; then the history
	//   there through the last frame's camera, the surface seen again at its depth (the bounce's tolerance). A rough surface
	//   reads it blurred over its lobe's cone at the hit (Uludag 2014: the cone's footprint; the lobe's half angle atan(alpha),
	//   as SpecularOcclusion's), a centre and four taps that far apart in the history's pixels (at most TRACE_MOST_TAP: no mip
	//   chain), each taken only where it shows the same surface; the share of the footprint seen goes into how sure.
	// No early return (it blocks the bundle): the result is carried out of the walk.
	float4 Trace(float3 p, float3 n, float3 r, float alpha, float2 pixel)
	{
		float3 d = mul((float3x3)unity_WorldToCamera, r);
		float3 nc = mul((float3x3)unity_WorldToCamera, n);
		float3 a = p + nc * (0.01 + 0.002 * p.z);
		float reach = _RLMatTrace.w;
		reach = d.z < 0.0 ? min(reach, max(a.z - 2.0 * _ProjectionParams.y, 0.0) / max(-d.z, 1e-30)) : reach;
		float3 b = a + d * reach;
		float2 ua = UvOf(a);
		float2 du = UvOf(b) - ua;
		// Where the way leaves the screen (its share of the whole way).
		float2 room = du > 0.0 ? (1.0 - ua) / max(du, 1e-8) : (du < 0.0 ? -ua / min(du, -1e-8) : float2(1e8, 1e8));
		float most = saturate(min(room.x, room.y));
		float lines = max(_ScreenParams.y / TRACE_LINES, 1.0);
		float pixels = length(du * most * _ScreenParams.xy) / lines;
		float steps = clamp(ceil(pixels / TRACE_STEP_PIXELS), TRACE_LEAST_STEPS, min(_RLMatTrace.z, TRACE_MOST_STEPS));
		float start = frac(52.9829189 * frac(dot(pixel + 5.588238 * _RLMatTrace.y, float2(0.06711056, 0.00583715))));
		float inva = 1.0 / a.z, invb = 1.0 / b.z;
		float sLast = 0.0, zLast = a.z, fLast = -1.0;
		float hitS = -1.0;
		float2 hitUv = float2(0.0, 0.0);
		float hitZ = 0.0;
		// A float, never a bool negated: Unity 5.6's OpenGL translation writes `!b` as `~int(b) * int(0xffffffffu)`, never 0
		// (GLSL's int(true) is 1), so on OpenGL Core the walk stopped before its first step (2026-12-05).
		float walk = (most > 0.0 && reach > 0.0 && a.z > _ProjectionParams.y) ? 1.0 : 0.0;
		float tries = 0.0;

		[loop]
		for (int k = 0; k < TRACE_MOST_STEPS; k++)
		{
			if (walk < 0.5 || k >= steps || tries >= TRACE_MOST_TRIES)
				break;
			float s = most * pow((k + start) / steps, TRACE_SPREAD);
			float zr = 1.0 / lerp(inva, invb, s);
			float front = zr - EyeDepthAt(ua + du * s);
			[branch]
			if (front > 2e-4 * zr && front < max(0.5, 0.02 * zr) + 2.0 * abs(zr - zLast))
			{
				// Halved four times, then the crossing put where the ray's depth meets the surface's between the two (a
				// secant step: a plane's crossing exact, so the hit does not move with the walk's start from frame to frame).
				float lo = sLast, hi = s, fLo = fLast, fHi = front;
				[unroll]
				for (int m = 0; m < 4; m++)
				{
					float mid = 0.5 * (lo + hi);
					float fMid = 1.0 / lerp(inva, invb, mid) - EyeDepthAt(ua + du * mid);
					bool behind = fMid > 0.0;
					lo = behind ? lo : mid;
					fLo = behind ? fLo : fMid;
					hi = behind ? mid : hi;
					fHi = behind ? fMid : fHi;
				}
				float sAt = fLo < 0.0 ? lerp(lo, hi, saturate(-fLo / max(fHi - fLo, 1e-6))) : hi;
				float2 uh = ua + du * sAt;
				float rawHit = tex2Dlod(_CameraDepthTexture, float4(uh, 0.0, 0.0)).r;
				float zh = 1.0 / lerp(inva, invb, sAt);
				float zs = LinearEyeDepth(rawHit);
				float3 q = ViewPos(uh, zs);
				float above = dot(q - p, nc) - 0.03 * length(q - p) - 0.02;
				bool onIt = zh - zs < max(0.25, 0.02 * zs) + 2.0 * abs(zh - 1.0 / lerp(inva, invb, lo)) && above > 0.0 && Linear01Depth(rawHit) < 0.9999;
				if (onIt)
				{
					hitS = sAt;
					hitUv = uh;
					hitZ = zs;
					break;
				}
				tries += 1.0;
			}
			sLast = s;
			zLast = zr;
			fLast = front;
		}

		float4 found = float4(0.0, 0.0, 0.0, 0.0);
		[branch]
		if (hitS >= 0.0)
		{
			float3 q = ViewPos(hitUv, hitZ);
			float3 world = mul(unity_CameraToWorld, float4(q, 1.0)).xyz;
			float2 edge = min(hitUv, 1.0 - hitUv);
			float sure = saturate(-dot(WorldNormal(hitUv), r) / TRACE_FACE) * smoothstep(0.0, TRACE_EDGE, min(edge.x, edge.y)) *
			             (1.0 - smoothstep(TRACE_END, 1.0, hitS));
			float3 pv = mul(_RLPrevWorldToView, float4(world, 1.0)).xyz;
			float2 uvp = _RLPrevProj.xy * pv.xy / max(pv.z, 1e-4) * 0.5 + 0.5;
			float4 sum = HistoryTap(uvp, pv.z, _RLBounce.y);
			float across = min(length(q - p) * alpha * 0.5 * _RLHistorySize.y * _RLPrevProj.y / max(pv.z, 1e-4), TRACE_MOST_TAP);
			[branch]
			if (sum.a > 0.0 && across > 0.5)
			{
				// The footprint's taps on a surface aslant lie off the centre's depth: twice the tolerance.
				float2 px = across * _RLHistorySize.zw;
				float t = 2.0 * _RLBounce.y;
				sum = 0.4 * sum + 0.15 * (HistoryTap(uvp + px * float2(0.7, 0.2), pv.z, t) + HistoryTap(uvp + px * float2(-0.2, 0.7), pv.z, t) +
				                          HistoryTap(uvp + px * float2(-0.7, -0.2), pv.z, t) + HistoryTap(uvp + px * float2(0.2, -0.7), pv.z, t));
			}
			// Both sides numbers (sum.a 0: 0/0 was a NaN that OpenGL's select, a mix, kept: NaN x 0 is NaN, 2026-12-05).
			found = sum.a > 0.0 ? float4(sum.rgb / max(sum.a, 1e-30), sure * sum.a) : float4(0.0, 0.0, 0.0, 0.0);
			traceInfo.x = across;
		}
		traceInfo.yz = float2(hitS, steps);
		found.a *= smoothstep(TRACE_TOWARD_FROM, TRACE_TOWARD_FULL, d.z);
		return found;
	}

	float4 frag(v2f i) : SV_Target
	{
		float2 uv = i.pos.xy / _ScreenParams.xy;
		float raw = tex2Dlod(_CameraDepthTexture, float4(uv, 0.0, 0.0)).r;
		float3 wpos = mul(unity_CameraToWorld, float4(ViewPos(uv, LinearEyeDepth(raw)), 1.0)).xyz;
		float3 n = WorldNormal(uv);
		float3 v = normalize(_WorldSpaceCameraPos - wpos);
		float nv = max(dot(n, v), 1e-4);
		float roughness = saturate(_RLMat.x);
		float alpha = _RLMat.w;
		float mip = _RLMat.z;
		float strength = max(_RLMat.y, 0.0);
		float albedo = LayerAlbedo(nv);
		float3 sunLight = _RLMatSun.rgb;

		// A surface that says what it is, in place of the layer's one material (and its whole sun,
		// not the one material's glints row: held against Unreal's path tracer that way).
		float channel = _RLMatChannel.x > 0.5 ? tex2Dlod(_CameraNormalsTexture, float4(uv, 0.0, 0.0)).a : 1.0;
		float x = 1.0 - channel;
		float kind = floor(min(x, 0.4999) * 6.0);
		float own = channel >= 0.5 && channel < 0.998 ? 1.0 - 0.9 * saturate((x - kind / 6.0) / 0.16) : -1.0;

		// Geometric specular anti-aliasing (Kaplanyan et al. 2016, Tokuyoshi and Kaplanyan 2019): what the
		// normal does inside a pixel goes into the roughness, so relief and normal maps don't sparkle in motion.
		float3 dnx = ddx(n), dny = ddy(n);

		UNITY_BRANCH
		if (own >= 0.0)
		{
			roughness = own;
			alpha = sqrt(own * own * own * own + min(0.5 * (dot(dnx, dnx) + dot(dny, dny)), 0.18));
			roughness = sqrt(alpha);
			mip = roughness * (1.7 - 0.7 * roughness) * 6.0;
			strength = max(_RLMatChannel.y, 0.0);
			albedo = GridAlbedo(nv, roughness);
			sunLight = _RLMatSunWhole.rgb;
		}

		float3 env = texCUBElod(_RLMatCube, float4(reflect(-v, n), mip)).rgb * _RLMatUngain.rgb;
		float open = saturate(tex2Dlod(_RLIndirectRaw, float4(uv, 0.0, 0.0)).a);
		float occlusion = SpecularOcclusion(nv, open, alpha, reflect(-v, n), tex2Dlod(_RLBentRaw, float4(uv, 0.0, 0.0)));
		float3 reflected = lerp(_RLMatCity.rgb, env, occlusion);

		// Screen-space reflections: the smooth pixels of the materials by pixel, while the row is on and the history is this
		// camera's last frame; the hit's colour in place of the cube and the city, by how sure it is, before the same albedo,
		// metal and lacquer maths. Everything else (and the row at 0) skips it: today's values.
		float4 traceSeen = float4(0.0, 0.0, 0.0, 0.0);
		UNITY_BRANCH
		if (own >= 0.0 && _RLMatTrace.x > 0.0 && _RLBounce.x > 0.5 && roughness < TRACE_NONE)
		{
			float4 traced = Trace(ViewPos(uv, LinearEyeDepth(raw)), n, reflect(-v, n), alpha, i.pos.xy);
			float weight = saturate(_RLMatTrace.x) * (1.0 - smoothstep(TRACE_SHARP, TRACE_NONE, roughness)) * saturate(traced.a);
			reflected = lerp(reflected, traced.rgb, weight);
			traceSeen = float4(weight, traced.a, roughness, 0.0);
		}
		float3 sky = reflected * albedo;

		float mask = tex2Dlod(_RLSunMask, float4(uv, 0.0, 0.0)).r;
		float leak = saturate(_RLMatSun.w);
		float lit = leak < 0.999 ? saturate((mask - leak) / max(1.0 - leak, 0.001)) : saturate(mask);
		lit *= SunCookie(wpos);
		// Leaves keep a small share of it (Materials.GlintKeep): the whole one washed the trees' green out.
		float treeKeep = IsTree(uv) ? saturate(_RLMatGround.w) : 1.0;
		// The back-scatter lobe at its own reflectance and roughness, the metal's too (not x its F0 of 1).
		float back = 0.0;
		UNITY_BRANCH
		if (_RLGlintBack.x > 0.0)
			back = BackLobe(n, v, normalize(_RLMatSunDir.xyz), nv, _RLGlintBack.y, _RLGlintBack.x);
		float3 highlight = sunLight * ((SunHighlight(n, v, normalize(_RLMatSunDir.xyz), nv, alpha) + back) * lit * treeKeep);

		float4 result = float4((sky + highlight) * strength, 1.0 - albedo * strength);

		// Metal and lacquer colour what they reflect with the surface's own colour, which only the picture under
		// this layer knows: the layer multiplies it by what is reflected over the light that made it, so
		// colour x light becomes colour x reflection (Blend One SrcAlpha). Needs the light copy of the shade by pixel.
		UNITY_BRANCH
		if (own >= 0.0 && kind > 0.5 && _RLLightKept > 0.5)
		{
			float3 buffer = tex2Dlod(_RLLightCopy, float4(uv, 0.0, 0.0)).rgb;
			buffer = _RLLightLdr > 0.5 ? -log2(max(buffer, 1e-30)) : buffer;
			float received = max(dot(buffer + max(SH_LIGHT(_RLAmb, n), 0.0), float3(0.2126, 0.7152, 0.0722)), 1e-3);
			float3 toSun = normalize(_RLMatSunDir.xyz);
			float3 lum = float3(0.2126, 0.7152, 0.0722);
			if (kind < 1.5)
			{
				// Metal: no diffuse; all it does is reflect, F0 the surface's colour.
				float3 mirror = reflected + sunLight * ((SunLobe(n, v, toSun, nv, alpha, 1.0) + back) * lit);
				float metal = dot(mirror, lum) / received;
				result = float4(0.0, 0.0, 0.0, lerp(1.0, min(metal, 8.0), saturate(strength)));
			}
			else
			{
				// Lacquer: the coat above is the sharp lobe; the paint under it adds a broad one in its colour
				// (roughness 0.45, metal flake's share 0.3).
				float flake = 0.3 * dot(sunLight * (SunLobe(n, v, toSun, nv, 0.2, 1.0) * lit), lum) / received;
				result.a += strength * min(flake, 4.0);
			}
		}

		// Debug views (written whole: the blend keeps none of what was there with alpha 0).
		result = _RLMatDebug > 0.5 ? float4(mask, open, nv, 0.0) : result;
		result = _RLMatDebug > 1.5 ? float4(wpos * 0.001, 0.0) : result;
		result = _RLMatDebug > 2.5 ? float4(env, 0.0) : result;
		result = _RLMatDebug > 3.5 ? float4(n, 0.0) : result;
		// 5: what is reflected (the traced or today's); 6: the trace's weight, how sure the hit is, the roughness it used.
		result = _RLMatDebug > 4.5 ? float4(reflected, 0.0) : result;
		result = _RLMatDebug > 5.5 ? traceSeen : result;
		// 7: the footprint (history pixels), where along the way the hit lies (-1: none), the steps.
		result = _RLMatDebug > 6.5 ? float4(traceInfo, 0.0) : result;
		return Linear01Depth(raw) < 0.9999 ? result : float4(0.0, 0.0, 0.0, 1.0);
	}

	// Pass 1, the sun's glint on roads and bare ground (Materials.GroundGlint): drawn only where the game's
	// terrain and network shaders set stencil bit 1 (Ref 1, WriteMask 1, Replace in their base and final
	// passes; its decals test the same bit), so buildings, props, trees and vehicles get none. Dry roads and
	// terrain have no specular map (the game's final pass multiplies any highlight in the light buffer's
	// alpha by 0 there): this is their glint. The lobe of a dielectric at its own roughness out of the sun's
	// own shadow, x its strength, x the share green ground keeps (from the picture's half-size copy, as it
	// was before this layer drew), added (Blend One One). The diffuse keeps the few percent it reflects.
	// A tree leaves the ground's bit as it was (the game's tree shader has no stencil block): one drawn after
	// the terrain under it carries the bit, so trees keep their own share here (_RLMatGround.w).
	sampler2D _RLMatPicture;    // the picture after the final pass, half size

	float4 fragGround(v2f i) : SV_Target
	{
		float2 uv = i.pos.xy / _ScreenParams.xy;
		float raw = tex2Dlod(_CameraDepthTexture, float4(uv, 0.0, 0.0)).r;
		float3 wpos = mul(unity_CameraToWorld, float4(ViewPos(uv, LinearEyeDepth(raw)), 1.0)).xyz;
		float3 n = WorldNormal(uv);
		float3 v = normalize(_WorldSpaceCameraPos - wpos);
		float nv = max(dot(n, v), 1e-4);

		float mask = tex2Dlod(_RLSunMask, float4(uv, 0.0, 0.0)).r;
		float leak = saturate(_RLMatSun.w);
		float lit = leak < 0.999 ? saturate((mask - leak) / max(1.0 - leak, 0.001)) : saturate(mask);
		lit *= SunCookie(wpos);

		float3 c = tex2Dlod(_RLMatPicture, float4(uv, 0.0, 0.0)).rgb;
		float t = saturate(((c.g - max(c.r, c.b)) / max(c.g, 1e-5) - GRASS_FROM) / (GRASS_FULL - GRASS_FROM));
		// saturate also takes a non-finite picture to 0: that pixel keeps its whole glint.
		float keep = 1.0 - (1.0 - _RLMatGround.z) * t * t * (3.0 - 2.0 * t);
		keep = IsTree(uv) ? saturate(_RLMatGround.w) : keep;

		// The back-scatter lobe (2026-12-03), skipped whole at 0.
		float back = 0.0;
		UNITY_BRANCH
		if (_RLGlintBack.x > 0.0)
			back = BackLobe(n, v, normalize(_RLMatSunDir.xyz), nv, _RLGlintBack.y, _RLGlintBack.x);
		float glint = (SunLobe(n, v, normalize(_RLMatSunDir.xyz), nv, _RLMatGround.y, F0) + back) * lit * max(_RLMatGround.x, 0.0) * keep;
		float3 add = _RLMatSunWhole.rgb * glint;
		return Linear01Depth(raw) < 0.9999 ? float4(add, 0.0) : float4(0.0, 0.0, 0.0, 0.0);
	}
ENDCG

// Pass 0: the layer, over every surface.
Pass
{
	Blend One SrcAlpha
	CGPROGRAM
	#pragma target 3.5
	#pragma vertex vert
	#pragma fragment frag
	ENDCG
}

// Pass 1: the sun's glint on roads and bare ground, on the game's ground stencil bit.
Pass
{
	Stencil { Ref 1 ReadMask 1 Comp Equal }
	Blend One One
	CGPROGRAM
	#pragma target 3.5
	#pragma vertex vert
	#pragma fragment fragGround
	ENDCG
}
}
Fallback Off
}
