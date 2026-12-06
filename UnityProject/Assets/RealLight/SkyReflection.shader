// What the game's surfaces reflect under Real Light (RealLight/Lighting/Reflection.cs does the same
// on the CPU): drawn as a hidden camera's skybox into a cube (ReflectionCube.cs, Camera.RenderToCubemap)
// that stands in for the map theme's _EnvironmentCubemap while the main camera draws. Along a
// direction d: above the horizon the real sky as drawn (the model; the Cinematic look's styled sky) under the cloud, faded
// into the sky the shade's light comes from as the real sky fades (night, twilight); below it the
// city, fading into the horizon's sky; x the gain (1 / (1 + the shade on a wall), per channel).
Shader "RealLight/SkyReflection"
{
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }

        Pass
        {
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "SkyLight.cginc"

            // rgb: the light an up-facing surface gets (the shade's sky); w: how much of the real sky shows.
            float4 _RLReflSky;
            // rgb: the city below the horizon (a wall across the street, lit).
            float4 _RLReflCity;
            // rgb: the gain per channel.
            float4 _RLReflGain;

            // Reflection.HorizonHaze: the city fades into the horizon's sky over this sine of depression.
            static const float HorizonHaze = 0.05;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert(float4 vertex : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.dir = vertex.xyz;
                return o;
            }

            // The sky at this height (the sine of the elevation, 0 or more): Reflection.ShadeSky into
            // the real sky by its weight.
            float3 Sky(float3 d, float height)
            {
                float3 shadeSky = _RLReflSky.rgb * (3.0 * (1.0 + 2.0 * saturate(height)) / 7.0);
                // The sky as drawn (RLSkyColourAt: the Cinematic look's RLSkyStyled when on): a reflection is an image of it.
                float3 realSky = RLUnderCloud(RLSkyColourAt(d, height), height);
                return lerp(shadeSky, realSky, saturate(_RLReflSky.w));
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 sky = Sky(d, max(d.y, 0.0));
                float3 below = lerp(_RLReflCity.rgb, Sky(d, 0.0), exp(min(d.y, 0.0) / HorizonHaze));
                float3 c = d.y >= 0.0 ? sky : below;
                return float4(c * _RLReflGain.rgb, 1.0);
            }
            ENDCG
        }
    }
}
