// A flat colour that IS in the camera's depth texture (Unlit/Color is not): the test's cars and wires, as the game's are.
Shader "Hidden/FsrTestUnlit"
{
    Properties { _MainTex ("", 2D) = "black" {} _Color ("Color", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Color;
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            float4 frag() : SV_Target { return _Color; }
            ENDCG
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            float4 frag() : SV_Target { return 0; }
            ENDCG
        }
        // 2: the thing's motion (uv now less uv before); never drawn by a camera: no such LightMode.
        Pass
        {
            Tags { "LightMode"="FsrTestMotion" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Motion;
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            float4 frag() : SV_Target { return _Motion; }
            ENDCG
        }
        // 3: the frame as it came, where the thing is (what a car mask does in the mod's own solver).
        Pass
        {
            Tags { "LightMode"="FsrTestMask" }
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _FsrtFrame;
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            float4 _FsrtFrame_TexelSize;
            float4 frag(float4 p : SV_POSITION) : SV_Target { return tex2Dlod(_FsrtFrame, float4(p.xy * abs(_FsrtFrame_TexelSize.xy), 0, 0)); }
            ENDCG
        }
        // 4: the depth turned over.
        Pass
        {
            Tags { "LightMode"="FsrTestDepth" }
            ZTest Always ZWrite Off Cull Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D_float _MainTex;
            float4 frag(v2f_img i) : SV_Target { return 1.0 - tex2D(_MainTex, i.uv).r; }
            ENDCG
        }
    }
}
