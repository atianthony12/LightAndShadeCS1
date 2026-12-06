// The light bench only (not in the mod's bundle): a NaN drawn over a few pixels of the picture
// after the final pass, before the bounce's history takes it -- a bad pixel from any shader, as
// the author's city had one (2026-10-25), to check the history keeps it from spreading.
Shader "Hidden/RealLightBench/Nan"
{
SubShader
{
	ZTest Always ZWrite Off Cull Off

	Pass
	{
		CGPROGRAM
		#pragma target 3.5
		#pragma vertex vert
		#pragma fragment frag

		float4 vert(float4 v : POSITION) : SV_POSITION
		{
			return float4(v.xy, 0.5, 1.0);
		}

		float4 frag() : SV_Target
		{
			return asfloat(uint4(0x7FC00000u, 0x7FC00000u, 0x7FC00000u, 0x3F800000u));
		}
		ENDCG
	}
}
Fallback Off
}
