// Real Light's lighting pass: how the sun (and every other light the engine draws) lands on the
// city. Put in place of Unity's own with GraphicsSettings.SetCustomShader(LegacyDeferredLighting)
// (Lighting/LightPasses.cs). The game draws with Unity 5.6's legacy deferred lighting: its shaders
// write the world normal into _CameraNormalsTexture (8 bits a channel), this pass adds each light
// into the light buffer, and their final pass multiplies it by the surface's colour.
//
// Based on Unity's built-in Hidden/Internal-PrePassLighting (5.6.7f1, the game's; the same in the
// 5.6.6f2 editor). Unity built-in shader source, Copyright (c) 2016 Unity Technologies, MIT license
// (THIRD-PARTY-NOTICES.md). Changed, each under its own global switch -- 0 gives Unity's own result:
//
// _RLNormalSnap  the normal read back without its 8-bit offset. 0.5 has no 8-bit code: an axis that
//                is exactly 0 comes back as +-1/255, which tilts a flat roof or the ground 0.2 deg
//                -- nothing at noon, but at a sun 1 deg up it takes 23% of their sunlight away (or
//                adds it, by the sun's side: the morning and the evening differ). A component within
//                that step of 0 is 0.
// _RLCity.w      past the shadow distance -- where Unity fades the map out to lit (its collector does
//                not even write those pixels: what the mask holds there is stale) -- the city's own
//                shadow from its height field (step 11d, HeightField.cginc: the sun's shadow height
//                swept over the terrain and every building), handed over along Unity's own fade, at
//                the light's shadow strength; the cookie (Volumetric Weather's cloud shadows) kept.
//                The light the shadow heights are for only (the sun, not the moon). The bench only:
//                _RLShadowDebug 12 puts Unity's fade, 13 the city's lit share, in the shadow's place.
// _RLLeaf        light through leaves (x > 0): where the normals' alpha is under 0.5 (trees write 0
//                there; the shade by pixel's thin surfaces), a directional light behind the surface
//                comes through it -- y of it diffusely (by how far the leaf faces away, wrapped
//                0.3 past edge-on), plus z more seen looking toward the light through it (the view
//                against the light's direction to the power w: forward scattering) -- all x x and
//                the shadow, after "fast translucency" (Barre-Brisebois and Bouchard, GDC 2011). The
//                final pass multiplies it by the leaf's colour as the light it reflects.
// _RLWideSun     x: the share of the sun that cloud has spread into a wide light: it goes through the
//                aureole's soft shadow (the collector's green) in place of the sun's; by the same N.L
// _RLAureole     the sky round the sun as its own light (rgb: on a surface square to the sun; w: the
//                wrap k of its falloff ((N.L + k) / (1 + k))^2), from the light along _RLAureoleDir
//                only (the sun, not the moon), through the same shadow: what hides a surface from the
//                sun hides the halo round it too (LightFrame.Aureole; the shade gives it up).
// _RLShine       the highlight by material (w > 0.5; Lighting/Shine.cs): the alpha -- which the
//                game's final passes multiply by each asset's own specular map and by light + SH
//                again -- becomes a GGX lobe (Materials.Sun; y: its alpha, roughness^2) x x, out of
//                the light's own shadow whole (the leak a strength under 1 lets through taken out),
//                over what this pass adds plus the probe the surfaces get (_RLAmb, as Indirect.shader
//                reads it) at the normal. Directional lights only; Unity's Blinn elsewhere.
// _RLGlintBack   the back-scatter lobe (x > 0, 2026-12-03; Shine.Back): added to the highlight by material's lobe,
//                the same microfacet form with the back vector (the light mirrored about the normal, plus the view;
//                Belcour et al. 2014) in place of the half vector, x its reflectance (no Fresnel), y its alpha: shine
//                with the light behind the camera. Under _RLShine's strength and shadow; 0 skips it (today's alpha).

Shader "RealLight/SunLight" {
Properties {
	_LightTexture0 ("", any) = "" {}
	_LightTextureB0 ("", 2D) = "" {}
	_ShadowMapTexture ("", any) = "" {}
}
SubShader {

CGINCLUDE
#include "UnityCG.cginc"
#include "UnityDeferredLibrary.cginc"
#include "HeightField.cginc"

sampler2D _CameraNormalsTexture;
float4 _CameraNormalsTexture_ST;
float _RLNormalSnap;
float _RLShadowDebug;

// What the city's shadow lets through (1 - the sun's shadow strength, as Unity's _LightShadowData.r;
// a global: with no shadow map drawn Unity sets none).
float _RLCityShade;

float4 _RLLeaf;
float4 _RLAureole;
float4 _RLAureoleDir;
float4 _RLWideSun;
float4 _RLShine;
float4 _RLAmb[9];

#define SH_LIGHT(c, n) (c[0].rgb + c[1].rgb * n.y + c[2].rgb * n.z + c[3].rgb * n.x + c[4].rgb * (n.x * n.y) + c[5].rgb * (n.y * n.z) + c[6].rgb * (3.0 * n.z * n.z - 1.0) + c[7].rgb * (n.x * n.z) + c[8].rgb * (n.x * n.x - n.y * n.y))
#define REC709 float3(0.2126, 0.7152, 0.0722)

// pi D Vis F n.l: the highlight per unit of the light's colour (Materials.Sun: GGX, the
// height-correlated Smith visibility, Schlick's Fresnel from 0.04).
// The spread (_RLShine.z, Shine.SpreadAlpha 0.5): that share of the distribution is Berry's long tail,
// Burley's GTR with gamma 1 (Physically-Based Shading at Disney, 2012), normalised as GGX is, so a glint
// shows away from the mirror angle (a vertical window under a high sun, seen from above) and the energy
// stays; the visibility stays GGX's at the glints' own roughness.
#define SHINE_SPREAD_ALPHA 0.5
float ShineLobe(float3 n, float3 v, float3 l, float alpha, float spread)
{
	float nl = dot(n, l);
	float nv = max(dot(n, v), 1e-4);
	float3 hv = l + v;
	float3 h = hv * rsqrt(max(dot(hv, hv), 1e-8));
	float nh = max(dot(n, h), 0.0);
	float m = 1.0 - saturate(dot(l, h));
	float a2 = alpha * alpha;
	float d = nh * nh * (a2 - 1.0) + 1.0;
	float distribution = a2 / (UNITY_PI * d * d);
	float t2 = SHINE_SPREAD_ALPHA * SHINE_SPREAD_ALPHA;
	float tail = (t2 - 1.0) / (UNITY_PI * log(t2) * (1.0 + (t2 - 1.0) * nh * nh));
	distribution = lerp(distribution, tail, saturate(spread));
	float nlp = max(nl, 0.0);
	float gv = nlp * sqrt(nv * nv * (1.0 - a2) + a2);
	float gl = nv * sqrt(nlp * nlp * (1.0 - a2) + a2);
	float visibility = 0.5 / max(gv + gl, 1e-9);
	float fresnel = 0.04 + 0.96 * (m * m * m * m * m);
	return nl > 0.0 ? UNITY_PI * distribution * visibility * fresnel * nl : 0.0;
}

// pi D Vis rho n.l with the back vector (Shine.Back, the same in Materials.shader): the light mirrored about the
// normal, plus the view, made unit -- D whole where the view runs along the light's own direction. rho constant (a
// retro-reflector's own albedo, no Fresnel rise). Called only under _RLGlintBack.x > 0.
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

half4 CalculateLight (unity_v2f_deferred i)
{
	float3 wpos;
	float2 uv;
	half3 lightDir;
	float atten, fadeDist;
	UnityDeferredCalculateLightParams (i, wpos, uv, lightDir, atten, fadeDist);

	half4 nspec = tex2D (_CameraNormalsTexture, TRANSFORM_TEX(uv, _CameraNormalsTexture));
	half3 normal = nspec.rgb * 2 - 1;
	normal = lerp(normal, (abs(normal) > 1.5 / 255.0) * normal, _RLNormalSnap);
	normal = normalize(normal);

	float city = 1.0;
#if defined(DIRECTIONAL) || defined(DIRECTIONAL_COOKIE)
	// The receiver off its own building first (a texel and a half of the map along its level normal),
	// raised by the soft edge's width so open ground beside nothing reads fully lit (shadows' tips a
	// soft edge and a half short of the map's), or a wall would sit under its own roof in the filtered
	// heights. With no shadow map drawn at all (Unity draws none when nothing it would shade lies
	// within the shadow distance: a camera high over the far city), everything is past it.
	UNITY_BRANCH
	if (_RLCity.x > 0.5 && _RLCity.w > 0.5)
	{
	#if defined(SHADOWS_SCREEN)
		float fade = UnityComputeShadowFade(fadeDist);
	#else
		float fade = 1.0;
	#endif
		float texel = RLCityTexel(wpos.xz);
		float soft = 1.0 + 0.25 * texel;
		float3 off = wpos + float3(normal.x, 0.0, normal.z) * (1.5 * texel) + float3(0.0, soft, 0.0);
		float lit = fade > 0.0 ? RLCityLit(off, lightDir, soft) : 1.0;
		city = lerp(1.0, lerp(_RLCityShade, 1.0, lit), fade);
		atten *= city;
		atten = _RLShadowDebug > 12.5 ? lit : _RLShadowDebug > 11.5 ? fade : atten;
	}
#endif

	half diff = max (0, dot (lightDir, normal));
	half3 h = normalize (lightDir - normalize(wpos-_WorldSpaceCameraPos));

	// Real Light: light through leaves.
	float through = 0.0;
#if defined(DIRECTIONAL) || defined(DIRECTIONAL_COOKIE)
	float toward = pow(saturate(dot(normalize(wpos - _WorldSpaceCameraPos), lightDir)), max(_RLLeaf.w, 1.0));
	through = (nspec.a < 0.5 ? _RLLeaf.x : 0.0) * saturate((0.3 - dot(lightDir, normal)) / 1.3) * (_RLLeaf.y + _RLLeaf.z * toward);
	// Real Light: the aureole.
	float wrapped = saturate((dot(lightDir, normal) + _RLAureole.w) / (1.0 + _RLAureole.w));
	float3 aureole = dot(lightDir, _RLAureoleDir.xyz) > 0.999 ? _RLAureole.rgb * (wrapped * wrapped) : 0.0;
	// Through its own, softer shadow: the collector's green (SunShadows.shader, _RLAureoleShadow), as
	// Unity's own fade, cookie and the city's shadow take the red.
	float aureoleAtten = 1.0;
	#if defined(SHADOWS_SCREEN)
	aureoleAtten = saturate(tex2D(_ShadowMapTexture, uv).g + UnityComputeShadowFade(fadeDist));
	#endif
	#if defined(DIRECTIONAL_COOKIE)
	aureoleAtten *= tex2Dbias(_LightTexture0, float4(mul(unity_WorldToLight, half4(wpos, 1)).xy, 0, -8)).w;
	#endif
	aureoleAtten = _RLShadowDebug > 11.5 ? atten : aureoleAtten * city;
	// Real Light: the sun spread by cloud.
	float sunAtten = dot(lightDir, _RLAureoleDir.xyz) > 0.999 ? lerp(atten, aureoleAtten, _RLWideSun.x) : atten;
#else
	float3 aureole = 0.0;
	float aureoleAtten = 0.0;
	float sunAtten = atten;
#endif

	float spec = pow (max (0, dot(h,normal)), nspec.a*128.0);
	spec *= saturate(atten);

	half4 res;
	res.xyz = _LightColor.rgb * (diff * sunAtten + through * atten) + aureole * aureoleAtten;
	res.w = spec * Luminance (_LightColor.rgb);

#if defined(DIRECTIONAL) || defined(DIRECTIONAL_COOKIE)
	// Real Light: the highlight by material.
	UNITY_BRANCH
	if (_RLShine.w > 0.5)
	{
		float lit = saturate(atten);
	#if defined(SHADOWS_SCREEN)
		float leak = _LightShadowData.x;
		lit = leak < 0.999 ? saturate((atten - leak) / max(1.0 - leak, 0.001)) : lit;
	#endif
		float3 toEye = normalize(_WorldSpaceCameraPos - wpos);
		float own = dot(res.xyz + SH_LIGHT(_RLAmb, normal), REC709);
		// The back-scatter lobe (2026-12-03): skipped whole at 0, so the alpha (which feeds the shade by pixel's history) is
		// today's there and nothing of the lobe can reach it.
		float back = 0.0;
		UNITY_BRANCH
		if (_RLGlintBack.x > 0.0)
			back = BackLobe(normal, toEye, lightDir, max(dot(normal, toEye), 1e-4), _RLGlintBack.y, _RLGlintBack.x);
		res.w = _RLShine.x * (ShineLobe(normal, toEye, lightDir, _RLShine.y, _RLShine.z) + back) * lit * dot(_LightColor.rgb, REC709) / max(own, 1e-4);
	}
#endif

	float fade = fadeDist * unity_LightmapFade.z + unity_LightmapFade.w;
	res *= saturate(1.0-fade);

	return res;
}
ENDCG

/*Pass 1: LDR Pass - Lighting encoded into a subtractive ARGB8 buffer*/
Pass {
	ZWrite Off
	Blend DstColor Zero

CGPROGRAM
#pragma target 3.5
#pragma vertex vert_deferred
#pragma fragment frag
#pragma multi_compile_lightpass

fixed4 frag (unity_v2f_deferred i) : SV_Target
{
	return exp2(-CalculateLight(i));
}

ENDCG
}

/*Pass 2: HDR Pass - Lighting additively blended into floating point buffer*/
Pass {
	ZWrite Off
	Blend One One

CGPROGRAM
#pragma target 3.5
#pragma vertex vert_deferred
#pragma fragment frag
#pragma multi_compile_lightpass

fixed4 frag (unity_v2f_deferred i) : SV_Target
{
	return CalculateLight(i);
}

ENDCG
}

}
Fallback Off
}
