// The city as a height field (step 11d; RealLight/Lighting/HeightMap.cs + CityHeight.cs): the top of
// the terrain and the buildings on two maps -- round the camera's focus at 2 m, over the whole map at
// 8.4 m -- and, for one sun, each map's sun's shadow height (the height below which a point there is
// in the shadow of what stands toward the sun; swept on the CPU). Globals, set by CityHeight:
//   _RLCity      x 1 once built; y the sky hidden beyond the screen (Indirect.shader); z the light
//                shafts' share of the air's light (Air.shader; 0 off); w the shadows past the shadow
//                distance (SunShadows.shader, SunLight.shader)
//   _RLCitySun   xyz toward the sun the shadow heights are for; w 1 while it is up
//   _RLCity*Map  (origin x, origin z, 1 / width, texel) in metres
#ifndef REALLIGHT_HEIGHTFIELD_INCLUDED
#define REALLIGHT_HEIGHTFIELD_INCLUDED

sampler2D_float _RLCityNear;
sampler2D_float _RLCityNearSun;
sampler2D_float _RLCityWhole;
sampler2D_float _RLCityWholeSun;
float4 _RLCityNearMap;
float4 _RLCityWholeMap;
float4 _RLCitySun;
float4 _RLCity;

// Nothing stands outside both maps (HeightMap.Nothing).
#define CITY_NOTHING -10000.0

// The near map's outer share (each side, of its width) over which it fades into the whole one: 256 m
// of its 2 km. Until 2026-10-26 the near map simply ended, and the shade, the shadows past the shadow
// distance and the light shafts changed at a line round the camera's focus (the author: "the large
// square around the area i'm looking down on") -- the two maps' texels, and so the march's first
// step, 2 m against 8.4 m.
#define CITY_NEAR_FADE 0.125

float2 RLCityUv(float2 xz, float4 map)
{
	return (xz - map.xy) * map.z;
}

bool RLCityInside(float2 uv)
{
	return all(uv > 0.0) && all(uv < 1.0);
}

// How much of the near map a point takes: 1 well inside it, fading to 0 at its edge (0 outside).
float RLCityNearWeight(float2 un)
{
	float2 e = min(un, 1.0 - un);
	return saturate(min(e.x, e.y) / CITY_NEAR_FADE);
}

// The near map's value and the whole one's at a point, mixed by the near map's weight there; either
// alone where the other has nothing.
float RLCityMix(float nearValue, float wholeValue, float wn)
{
	return wholeValue <= CITY_NOTHING + 1.0 ? nearValue : nearValue <= CITY_NOTHING + 1.0 ? wholeValue : lerp(wholeValue, nearValue, wn);
}

// The texel of the map that holds this point (the near one's, the whole one's, between them where
// the near one fades out), metres.
float RLCityTexel(float2 xz)
{
	return lerp(_RLCityWholeMap.w, _RLCityNearMap.w, RLCityNearWeight(RLCityUv(xz, _RLCityNearMap)));
}

// The top of the city at a world point (m), filtered as HeightMap.HeightAt; CITY_NOTHING outside.
float RLCityHeight(float2 xz)
{
	float2 un = RLCityUv(xz, _RLCityNearMap);
	float2 uw = RLCityUv(xz, _RLCityWholeMap);
	float wn = RLCityNearWeight(un);
	float near = CITY_NOTHING;
	float whole = CITY_NOTHING;
	[branch]
	if (wn > 0.0)
		near = tex2Dlod(_RLCityNear, float4(un, 0.0, 0.0)).r;
	[branch]
	if (wn < 1.0 && RLCityInside(uw))
		whole = tex2Dlod(_RLCityWhole, float4(uw, 0.0, 0.0)).r;
	return RLCityMix(near, whole, wn);
}

// The top of the city at a world point, its texel's own (no filtering between texels: a wall's edge
// a step, where the filtered read ramps a texel out from it -- the sky a point beside a wall sees
// along it). CITY_NOTHING outside.
float RLCityHeightTexel(float2 xz)
{
	float2 un = RLCityUv(xz, _RLCityNearMap);
	float2 uw = RLCityUv(xz, _RLCityWholeMap);
	float wn = RLCityNearWeight(un);
	float near = CITY_NOTHING;
	float whole = CITY_NOTHING;
	[branch]
	if (wn > 0.0)
	{
		float n = 1.0 / (_RLCityNearMap.z * _RLCityNearMap.w);
		near = tex2Dlod(_RLCityNear, float4((floor(un * n) + 0.5) / n, 0.0, 0.0)).r;
	}
	[branch]
	if (wn < 1.0 && RLCityInside(uw))
	{
		float n = 1.0 / (_RLCityWholeMap.z * _RLCityWholeMap.w);
		whole = tex2Dlod(_RLCityWhole, float4((floor(uw * n) + 0.5) / n, 0.0, 0.0)).r;
	}
	return RLCityMix(near, whole, wn);
}

// The sun's shadow height at a world point (HeightMap.SunAt); CITY_NOTHING outside.
float RLCitySunHeight(float2 xz)
{
	float2 un = RLCityUv(xz, _RLCityNearMap);
	float2 uw = RLCityUv(xz, _RLCityWholeMap);
	float wn = RLCityNearWeight(un);
	float near = CITY_NOTHING;
	float whole = CITY_NOTHING;
	[branch]
	if (wn > 0.0)
		near = tex2Dlod(_RLCityNearSun, float4(un, 0.0, 0.0)).r;
	[branch]
	if (wn < 1.0 && RLCityInside(uw))
		whole = tex2Dlod(_RLCityWholeSun, float4(uw, 0.0, 0.0)).r;
	return RLCityMix(near, whole, wn);
}

// How much of the sun a world point gets by the city (1 lit, 0 in the shadow of what stands toward
// the sun), over a soft metre or two of the shadow height's edge; 1 with no shadow heights or
// another light (toLight: the light's way).
float RLCityLit(float3 p, float3 toLight, float soft)
{
	float lit = 1.0;
	if (_RLCity.x > 0.5 && _RLCitySun.w > 0.5 && dot(toLight, _RLCitySun.xyz) > 0.9995)
		lit = saturate((p.y - RLCitySunHeight(p.xz)) / soft + 0.5);
	return lit;
}

#endif
