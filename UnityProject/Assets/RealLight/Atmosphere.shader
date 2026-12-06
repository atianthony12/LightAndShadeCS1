// One atmosphere's precomputation (step 11c; RealLight/Lighting/Atmosphere.cs plans it,
// AtmosphereTables.cs runs it on the GPU over a few frames): Bruneton's passes (model.cc's
// Precompute) for three wavelengths at a time, five times over fifteen wavelengths, the results
// summed into the finished tables through the CIE observer (luminance_from_radiance: here to XYZ).
// Bruneton writes a delta and adds it to a sum in one draw, a blend per target; Unity 5.6 gives one
// blend to every target of a pass, so each sum has a pass of its own that adds the delta it reads
// back (3, 6, 8). A volume is drawn one slice (_RLAtmoLayer) at a time; pass 9 copies a slice into
// a 2D target for the CPU's copy of the tables (ReadPixels on a slice reads nothing: the editor,
// 2026-10-25).
//
//   0 transmittance (2D)          1 direct irradiance -> delta irradiance (2D)
//   2 single scattering -> delta Rayleigh + delta Mie (two targets, a slice)
//   3 + them into the scattering and single-Mie sums (two targets, added)
//   4 scattering density of order _RLAtmoOrder (a slice)
//   5 indirect irradiance of order _RLAtmoOrder - 1 -> delta irradiance (2D)
//   6 + it into the irradiance sum (added)
//   7 multiple scattering -> delta multiple (a slice)
//   8 + it / the Rayleigh phase into the scattering sum (added)
//   9 a slice of _RLAtmoCopy, unfiltered, into a 2D target
Shader "RealLight/Atmosphere"
{
    CGINCLUDE
    #include "UnityCG.cginc"
    #include "Atmosphere.cginc"

    sampler2D _RLAtmoT;     // transmittance
    sampler2D _RLAtmoDI;    // delta irradiance
    sampler3D _RLAtmoDR;    // delta Rayleigh (single)
    sampler3D _RLAtmoDM;    // delta Mie (single)
    sampler3D _RLAtmoDMS;   // delta multiple
    sampler3D _RLAtmoDD;    // scattering density
    sampler3D _RLAtmoCopy;  // the volume pass 9 copies from
    float _RLAtmoLayer;
    float _RLAtmoOrder;

    // luminance_from_radiance, row by row: the three wavelengths' radiance -> XYZ (x the wavelengths' width).
    float4 _RLAtmoLum0;
    float4 _RLAtmoLum1;
    float4 _RLAtmoLum2;

    struct v2f { float4 pos : SV_POSITION; };
    v2f vert(float4 v : POSITION) { v2f o; o.pos = UnityObjectToClipPos(v); return o; }

    float3 Lum(float3 radiance)
    {
        return float3(dot(_RLAtmoLum0.xyz, radiance), dot(_RLAtmoLum1.xyz, radiance), dot(_RLAtmoLum2.xyz, radiance));
    }

    float3 ScatteringFragCoord(float4 pos)
    {
        return float3(pos.xy, _RLAtmoLayer + 0.5);
    }

    // The volume's own texel at this pixel and slice.
    float4 Texel3D(sampler3D volume, float4 pos)
    {
        return tex3Dlod(volume, float4(pos.xy / float2(SCATTERING_TEXTURE_WIDTH, SCATTERING_TEXTURE_HEIGHT),
                                       (_RLAtmoLayer + 0.5) / SCATTERING_TEXTURE_DEPTH, 0.0));
    }

    float4 fragTransmittance(v2f i) : SV_Target
    {
        return float4(ComputeTransmittanceToTopAtmosphereBoundaryTexture(i.pos.xy), 1.0);
    }

    float4 fragDirectIrradiance(v2f i) : SV_Target
    {
        return float4(ComputeDirectIrradianceTexture(_RLAtmoT, i.pos.xy), 1.0);
    }

    struct TwoTargets
    {
        float4 a : SV_Target0;
        float4 b : SV_Target1;
    };

    TwoTargets fragSingleScattering(v2f i)
    {
        float3 rayleigh, mie;
        ComputeSingleScatteringTexture(_RLAtmoT, ScatteringFragCoord(i.pos), rayleigh, mie);
        TwoTargets o;
        o.a = float4(rayleigh, 1.0);
        o.b = float4(mie, 1.0);
        return o;
    }

    TwoTargets fragAccumulateSingle(v2f i)
    {
        TwoTargets o;
        o.a = float4(Lum(Texel3D(_RLAtmoDR, i.pos).rgb), 0.0);
        o.b = float4(Lum(Texel3D(_RLAtmoDM, i.pos).rgb), 0.0);
        return o;
    }

    float4 fragScatteringDensity(v2f i) : SV_Target
    {
        return float4(ComputeScatteringDensityTexture(_RLAtmoT, _RLAtmoDR, _RLAtmoDM, _RLAtmoDMS, _RLAtmoDI,
                                                      ScatteringFragCoord(i.pos), (int)(_RLAtmoOrder + 0.5)), 1.0);
    }

    float4 fragIndirectIrradiance(v2f i) : SV_Target
    {
        return float4(ComputeIndirectIrradianceTexture(_RLAtmoDR, _RLAtmoDM, _RLAtmoDMS, i.pos.xy, (int)(_RLAtmoOrder + 0.5) - 1), 1.0);
    }

    float4 fragAccumulateIrradiance(v2f i) : SV_Target
    {
        float3 delta = tex2Dlod(_RLAtmoDI, float4(i.pos.xy / float2(IRRADIANCE_TEXTURE_WIDTH, IRRADIANCE_TEXTURE_HEIGHT), 0.0, 0.0)).rgb;
        return float4(Lum(delta), 0.0);
    }

    float4 fragMultipleScattering(v2f i) : SV_Target
    {
        float nu;
        return float4(ComputeMultipleScatteringTexture(_RLAtmoT, _RLAtmoDD, ScatteringFragCoord(i.pos), nu), 1.0);
    }

    float4 fragAccumulateMultiple(v2f i) : SV_Target
    {
        float r, mu, mu_s, nu;
        bool ground;
        GetRMuMuSNuFromScatteringTextureFragCoord(ScatteringFragCoord(i.pos), r, mu, mu_s, nu, ground);
        return float4(Lum(Texel3D(_RLAtmoDMS, i.pos).rgb) / RayleighPhaseFunction(nu), 0.0);
    }

    float4 fragCopySlice(v2f i) : SV_Target
    {
        return Texel3D(_RLAtmoCopy, i.pos);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragTransmittance
            ENDCG }

        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragDirectIrradiance
            ENDCG }

        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragSingleScattering
            ENDCG }

        Pass { Blend One One
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragAccumulateSingle
            ENDCG }

        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragScatteringDensity
            ENDCG }

        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragIndirectIrradiance
            ENDCG }

        Pass { Blend One One
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragAccumulateIrradiance
            ENDCG }

        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragMultipleScattering
            ENDCG }

        Pass { Blend One One
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragAccumulateMultiple
            ENDCG }

        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment fragCopySlice
            ENDCG }
    }
}
