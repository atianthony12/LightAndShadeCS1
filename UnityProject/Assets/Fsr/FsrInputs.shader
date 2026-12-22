// What FSR's passes read beside the picture (RealLight/Lighting/Fsr.cs), drawn into textures of Light and Shade's own:
// the motion (uv now less uv before; Unity's vectors, or the camera's own motion worked out from the depth while another mod
// renders the camera by hand, as RealLight/Taa's OwnMotion does) and the depth as it is. A compute shader cannot be sure of
// what the camera's own globals are bound to after the see-through queue, and Unity's vectors are stale in that second case.
Shader "RealLight/FsrInputs"
{
    Properties
    {
        _MainTex ("", 2D) = "black" {}
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma target 4.5
            #pragma only_renderers d3d11 glcore metal
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            sampler2D _CameraMotionVectorsTexture;
            sampler2D_float _CameraDepthTexture;
            float4 _RLTaaOwn;       // x 1: the camera's own motion; yz this render's projection _m00, _m11
            float4 _RLTaaOwnPrev;   // xy: the last render's
            float4x4 _RLTaaReproject;

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Output
            {
                float2 motion : SV_Target0;
                float depth : SV_Target1;
            };

            Varyings Vert(appdata_img v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                return o;
            }

            Output Frag(Varyings i)
            {
                Output o;
                o.depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uv);
                o.motion = tex2D(_CameraMotionVectorsTexture, i.uv).xy;
                if (_RLTaaOwn.x > 0.5)
                {
                    float depth = LinearEyeDepth(o.depth);
                    float3 v = float3((i.uv * 2.0 - 1.0) / _RLTaaOwn.yz * depth, depth);
                    float3 pv = mul(_RLTaaReproject, float4(v, 1.0)).xyz;
                    o.motion = i.uv - (_RLTaaOwnPrev.xy * pv.xy / max(pv.z, 1e-4) * 0.5 + 0.5);
                }

                #if !defined(UNITY_REVERSED_Z)
                o.depth = 1.0 - o.depth; // OpenGL: FSR is given the reversed depth everywhere
                #endif

                return o;
            }
            ENDCG
        }

        // Pass 1: the moving vehicles' own motion (RealLight/Lighting/VehicleMotion.cs), a box each, over what pass 0 wrote. The box
        // only says which pixels to look at: the one whose depth puts it inside was the vehicle's, and goes back to where it was.
        Pass
        {
            CGPROGRAM
            #pragma target 4.5
            #pragma only_renderers d3d11 glcore metal
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            struct Car
            {
                float3 centre, extent;
                float3 at, before;          // from the camera of their own frame
                float4 turn, turnBefore;
            };

            StructuredBuffer<Car> _RLCars;
            Texture2D<float> _RLCarDepth;
            float4x4 _RLCarView, _RLCarViewBefore;  // z ahead; their turn alone is used
            float4 _RLCarProj;                      // xy this render's _m00, _m11; zw the last one's
            float4 _RLCarSize;

            struct Varyings
            {
                float4 pos : SV_POSITION;
                nointerpolation uint car : TEXCOORD0;
            };

            float3 Turn(float4 q, float3 v)
            {
                float3 t = 2.0 * cross(q.xyz, v);
                return v + q.w * t + cross(q.xyz, t);
            }

            Varyings Vert(uint id : SV_VertexID, uint car : SV_InstanceID)
            {
                // Two triangles a side: an axis, its sign, the corner.
                uint side = id / 6u, corner = id % 6u;
                float2 c = float2(corner == 1u || corner == 2u || corner == 4u ? 1.0 : -1.0, corner == 2u || corner == 4u || corner == 5u ? 1.0 : -1.0);
                float s = side < 3u ? 1.0 : -1.0;
                uint axis = side % 3u;
                float3 at = axis == 0u ? float3(s, c) : axis == 1u ? float3(c.x, s, c.y) : float3(c, s);

                Car k = _RLCars[car];
                float3 world = Turn(k.turn, k.centre + at * k.extent * 1.05) + k.at;
                float3 v = mul((float3x3)_RLCarView, world);
                Varyings o;
                // A row of the target counts up as uv.y does here, and D3D's clip y down: turned over (OpenGL's counts up too). Always
                // between the planes.
                #if UNITY_UV_STARTS_AT_TOP
                o.pos = float4(v.x * _RLCarProj.x, -v.y * _RLCarProj.y, 0.5 * v.z, v.z);
                #else
                o.pos = float4(v.x * _RLCarProj.x, v.y * _RLCarProj.y, 0.5 * v.z, v.z);
                #endif
                o.car = car;
                return o;
            }

            float2 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.pos.xy * _RLCarSize.zw;
                float depth = _RLCarDepth.Load(int3(i.pos.xy, 0));
                #if !defined(UNITY_REVERSED_Z)
                depth = 1.0 - depth; // back as pass 0 found it
                #endif
                depth = LinearEyeDepth(depth);
                float3 v = float3((uv * 2.0 - 1.0) / _RLCarProj.xy * depth, depth);
                Car k = _RLCars[i.car];
                // The view's turn has no scale: its transpose turns back.
                float3 own = Turn(float4(-k.turn.xyz, k.turn.w), mul(v, (float3x3)_RLCarView) - k.at);
                clip(k.extent - abs(own - k.centre));
                float3 before = mul((float3x3)_RLCarViewBefore, Turn(k.turnBefore, own) + k.before);
                return uv - (_RLCarProj.zw * before.xy / max(before.z, 1e-4) * 0.5 + 0.5);
            }
            ENDCG
        }
    }
}
