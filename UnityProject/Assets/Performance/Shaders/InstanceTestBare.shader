// Real Light's instancing test: the CONTROL. The very same code and pragmas as
// InstanceTest.shader (InstanceTest.cginc), but no material in the bundle uses it -- the way
// ForestPainter's grass shader shipped on 2026-10-08, when Graphics.DrawMeshInstanced drew nothing
// in the game but everything in the editor. If its instanced draws fail in the game (or in
// tools\test-instancing.ps1, which loads the bundle that ships) while InstanceTest's work, that was
// the cause: Unity 5.6 strips the INSTANCING_ON variants of a shader no instanced material uses.
Shader "RealLight/Performance/InstanceTestBare"
{
    Properties
    {
        _Color ("Colour", Color) = (1, 0, 1, 1)
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode" = "ForwardBase" }
            ZTest [_ZTest]
            Cull [_Cull]

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #include "InstanceTest.cginc"
            ENDCG
        }

        Pass
        {
            Name "SHADOWCASTER"
            Tags { "LightMode" = "ShadowCaster" }

            CGPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma multi_compile_shadowcaster
            #include "InstanceTest.cginc"
            ENDCG
        }
    }

    Fallback Off
}
