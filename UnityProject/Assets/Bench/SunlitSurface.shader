// The sunlit detail's test surfaces (Editor/SunlitTest.cs): the bench's building shader with a colour and a relief of its own,
// drawn from the world's place, the roughness and kind in the normals' alpha as the ports write them, and a reflection the light
// does not change. No pass here is in the mod's bundle.
Shader "Hidden/RealLightBench/SunlitSurface"
{
    Properties
    {
        _Color ("Colour", Color) = (0.5, 0.5, 0.5, 1)
        _Pattern ("Pattern: 0 flat, 1 brick, 2 plaster, 3 asphalt, 4 slabs, 5 grass, 6 a highlight rising along x, 7 bumps without paint", Float) = 0
        _Relief ("Relief", Float) = 0
        _NormalAlpha ("Normals alpha", Float) = 1
        _Reflect ("Reflection", Float) = 0
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    float4 _Color;
    float _Pattern, _Relief, _NormalAlpha, _Reflect;

    float Hash(float2 p)
    {
        float3 q = frac(float3(p.xyx) * 0.1031);
        q += dot(q, q.yzx + 33.33);
        return frac((q.x + q.y) * q.z);
    }

    float Noise(float2 p)
    {
        float2 i = floor(p), f = frac(p);
        f = f * f * (3.0 - 2.0 * f);
        return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
    }

    // x: the colour's factor, y: the height (metres)
    float2 Look(float2 p)
    {
        float2 o = float2(1.0, 0.0);
        if (_Pattern > 4.5 && _Pattern < 5.5)
            o = float2(0.55 + 0.9 * Noise(p * 6.0) * Noise(p * 1.3 + 7.0), 0.05 * Noise(p * 9.0));
        else if (_Pattern > 3.5 && _Pattern < 4.5)
        {
            float2 s = p / 1.2;
            float2 e = min(frac(s), 1.0 - frac(s)) * 1.2;
            float joint = smoothstep(0.02, 0.05, min(e.x, e.y));
            o = float2(lerp(0.55, 0.88 + 0.24 * Hash(floor(s)), joint) * (0.93 + 0.14 * Noise(p * 14.0)), 0.02 * joint);
        }
        else if (_Pattern > 2.5 && _Pattern < 3.5)
            o = float2((0.75 + 0.5 * Noise(p * 22.0)) * (0.8 + 0.4 * Noise(p * 0.7)), 0.008 * Noise(p * 22.0));
        else if (_Pattern > 1.5 && _Pattern < 2.5)
            o = float2((0.93 + 0.14 * Noise(p * 9.0)) * (0.82 + 0.3 * Noise(float2(p.x * 1.1, p.y * 0.25))), 0.01 * Noise(p * 7.0));
        else if (_Pattern > 0.5 && _Pattern < 1.5)
        {
            float2 s = p / float2(0.6, 0.2);
            s.x += frac(floor(s.y) * 0.5);
            float2 e = min(frac(s), 1.0 - frac(s)) * float2(0.6, 0.2);
            float brick = smoothstep(0.008, 0.02, min(e.x, e.y));
            o = float2(lerp(1.5, 0.7 + 0.6 * Hash(floor(s)), brick), 0.02 * brick);
        }
        if (_Pattern > 6.5)
            o = float2(1.0, 0.03 * Noise(p * 3.0));
        return o;
    }

    void Axes(float3 n, out float3 t, out float3 b)
    {
        t = abs(n.y) > 0.7 ? float3(1.0, 0.0, 0.0) : normalize(cross(float3(0.0, 1.0, 0.001), n));
        b = abs(n.y) > 0.7 ? float3(0.0, 0.0, 1.0) : float3(0.0, 1.0, 0.0);
    }

    float3 Bent(float3 world, float3 n)
    {
        float3 t, b;
        Axes(n, t, b);
        float2 p = float2(dot(world, t), dot(world, b));
        float h = Look(p).y, hx = Look(p + float2(0.02, 0.0)).y, hy = Look(p + float2(0.0, 0.02)).y;
        return normalize(n - _Relief * ((hx - h) * t + (hy - h) * b) / 0.02);
    }

    struct v2f
    {
        float4 pos : SV_POSITION;
        float4 screen : TEXCOORD0;
        float3 normal : TEXCOORD1;
        float3 world : TEXCOORD2;
    };

    v2f vert(appdata_base v)
    {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.screen = ComputeScreenPos(o.pos);
        o.normal = UnityObjectToWorldNormal(v.normal);
        o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
        return o;
    }
    ENDCG

    SubShader
    {
        Tags { "RenderType" = "Opaque" }

        Pass
        {
            Name "PREPASS"
            Tags { "LightMode" = "PrePassBase" }

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            float4 frag(v2f i) : SV_Target
            {
                return float4(Bent(i.world, normalize(i.normal)) * 0.5 + 0.5, _NormalAlpha);
            }
            ENDCG
        }

        Pass
        {
            Name "PREPASS"
            Tags { "LightMode" = "PrePassFinal" }
            ZWrite Off

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile ___ UNITY_HDR_ON

            sampler2D _LightBuffer;
            float4 _RLAmb[9];
            #define SH_LIGHT(c, n) (c[0].rgb + c[1].rgb * n.y + c[2].rgb * n.z + c[3].rgb * n.x + c[4].rgb * (n.x * n.y) + c[5].rgb * (n.y * n.z) + c[6].rgb * (3.0 * n.z * n.z - 1.0) + c[7].rgb * (n.x * n.z) + c[8].rgb * (n.x * n.x - n.y * n.y))

            float4 frag(v2f i) : SV_Target
            {
                float4 light = tex2Dproj(_LightBuffer, UNITY_PROJ_COORD(i.screen));
                #ifndef UNITY_HDR_ON
                light = -log2(light);
                #endif
                float3 n = normalize(i.normal), t, b;
                Axes(n, t, b);
                float3 bent = Bent(i.world, n);
                float3 colour = _Color.rgb * Look(float2(dot(i.world, t), dot(i.world, b))).x;
                return float4((light.rgb + max(SH_LIGHT(_RLAmb, bent), 0.0)) * colour + _Reflect * (_Pattern > 5.5 && _Pattern < 6.5 ? (exp2((i.world.x - 200.0) * 0.15) - 1.0) * float3(1.0, 0.8, 0.5) : float3(0.8, 1.0, 1.25)), 1.0);
            }
            ENDCG
        }

        UsePass "Hidden/RealLightBench/GameBuilding/SHADOWCASTER"
    }
}
