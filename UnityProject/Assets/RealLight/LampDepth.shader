// What stands in each small block of the picture, for the street lamps' shadows (Lamps.shader LampLitMap, Lighting/LampDepth.cs).
// 2026-12-24, the author: a lamp's own pole and thin props cast grainy shadows. The walk took 16 steps to the lamp whatever the
// way's length; a pole narrower than a step was met in some frames and pixels and stepped over in others (along the pole's
// shadow every frame read all or nothing, 41% of the light through). With these blocks a step asks "can anything here stand
// before the way?" of the whole stretch it covers: nothing thin is stepped over, and an empty stretch costs one read.
//   pass 0  the first blocks (_RLLampBlock pixels a side): x the least depth ahead (metres), y the most of the near things', w where the
//           far things begin (With), z the highest point's height in the world: a way that is over all a block shows is clear
//           of it, whatever the depths
//   pass 1  blocks four times as wide, from the ones before (_RLLampDepthSrc)
//   pass 2  the two sizes side by side in one texture (the first at 0, 0; the second at its right), each block widened by its
//           eight neighbours: read at a stretch's middle it covers a stretch of two blocks
// Texel for texel (Load, SV_POSITION): the same way up on every API.
Shader "RealLight/LampDepth"
{
	SubShader
	{
		Cull Off
		ZWrite Off
		ZTest Always

		CGINCLUDE
		#pragma target 3.5
		#include "UnityCG.cginc"

		Texture2D<float4> _CameraDepthTexture;
		Texture2D<float4> _RLLampDepthSrc, _RLLampDepth1, _RLLampDepth2;
		float4 _RLLampDepthSize;  // xy the source's size
		float4 _RLLampDepthSizes; // the first blocks' size, the second's
		float _RLLampBlock;

		float4 vert(float4 vertex : POSITION) : SV_POSITION
		{
			return float4(vertex.xy, 0.5, 1.0);
		}

		// What stands in a block, put together from its parts' (each x near .. y, and from w on): the near ones up to the middle between
		// the nearest and the farthest, the rest from w on. A pole before the ground: the way between the two is clear of both.
		// Parts across the middle are taken as near ones (more asked than there is, never less).
		float4 With(float4 m, float4 v, float middle)
		{
			m.x = min(m.x, v.x);
			m.z = max(m.z, v.z);
			if (v.x >= middle)
				m.w = min(m.w, v.x);
			else
				m.y = max(m.y, v.y);
			if (v.w >= middle)
				m.w = min(m.w, v.w);
			else
				m.y = 1e29;
			return m;
		}

		// The nearest and the farthest known, for the middle.
		float2 Ends(float2 e, float4 v)
		{
			return float2(min(e.x, v.x), max(e.y, max(v.y, v.w < 1e29 ? v.w : 0.0)));
		}

		#define NOTHING float4(1e30, 0.0, -1e30, 1e30)

		float4 PixelAt(int2 q)
		{
			// A pixel's height: the camera's + its depth x its ray's (even over the pixels; the depth texture's first row is
			// the picture's lowest on every API, as ComputeScreenPos reads it).
			float3 up = float3(UNITY_MATRIX_V[0].y, UNITY_MATRIX_V[1].y, -UNITY_MATRIX_V[2].y);
			float2 lens = 1.0 / float2(unity_CameraProjection._m00, unity_CameraProjection._m11);
			float z = LinearEyeDepth(_CameraDepthTexture.Load(int3(q, 0)).r);
			float2 v = (float2(q) + 0.5) / _RLLampDepthSize.xy * 2.0 - 1.0;
			return float4(z, z, _WorldSpaceCameraPos.y + z * (up.z + dot(up.xy, v * lens)), 1e30);
		}

		float4 fragFirst(float4 pos : SV_POSITION) : SV_Target
		{
			int block = (int)(_RLLampBlock + 0.5);
			int2 at = int2(pos.xy) * block;
			int2 last = int2(_RLLampDepthSize.xy) - 1;
			float2 e = float2(1e30, 0.0);
			float4 m = NOTHING;
			int k;
			[loop]
			for (k = 0; k < block * block; k++)
				e = Ends(e, PixelAt(min(at + int2((uint)k % (uint)block, (uint)k / (uint)block), last)));
			[loop]
			for (k = 0; k < block * block; k++)
				m = With(m, PixelAt(min(at + int2((uint)k % (uint)block, (uint)k / (uint)block), last)), 0.5 * (e.x + e.y));
			return m;
		}

		float4 fragNext(float4 pos : SV_POSITION) : SV_Target
		{
			int2 at = int2(pos.xy) * 4;
			int2 last = int2(_RLLampDepthSize.xy) - 1;
			float2 e = float2(1e30, 0.0);
			float4 m = NOTHING;
			int k;
			[loop]
			for (k = 0; k < 16; k++)
				e = Ends(e, _RLLampDepthSrc.Load(int3(min(at + int2(k & 3, k >> 2), last), 0)));
			[loop]
			for (k = 0; k < 16; k++)
				m = With(m, _RLLampDepthSrc.Load(int3(min(at + int2(k & 3, k >> 2), last), 0)), 0.5 * (e.x + e.y));
			return m;
		}

		float4 Wider(Texture2D<float4> map, int2 at, int2 size)
		{
			float2 e = float2(1e30, 0.0);
			float4 m = NOTHING;
			int k;
			[loop]
			for (k = 0; k < 9; k++)
				e = Ends(e, map.Load(int3(clamp(at + int2((uint)k % 3u, (uint)k / 3u) - 1, 0, size - 1), 0)));
			[loop]
			for (k = 0; k < 9; k++)
				m = With(m, map.Load(int3(clamp(at + int2((uint)k % 3u, (uint)k / 3u) - 1, 0, size - 1), 0)), 0.5 * (e.x + e.y));
			return m;
		}

		float4 fragWider(float4 pos : SV_POSITION) : SV_Target
		{
			int2 at = int2(pos.xy);
			int2 one = int2(_RLLampDepthSizes.xy), two = int2(_RLLampDepthSizes.zw);
			float4 m = NOTHING;
			[branch]
			if (at.x < one.x)
				m = Wider(_RLLampDepth1, at, one);
			else
				m = Wider(_RLLampDepth2, at - int2(one.x, 0), two);
			return m;
		}
		ENDCG

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragFirst
			ENDCG
		}
		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragNext
			ENDCG
		}
		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment fragWider
			ENDCG
		}
	}
	Fallback Off
}
