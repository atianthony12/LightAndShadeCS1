// Real Light's instancing test: Graphics.DrawMesh (instancing off) and Graphics.DrawMeshInstanced
// (instancing on) with the same code (InstanceTest.cginc). The bundle carries a material that
// uses this shader with instancing on (PerformanceBundleBuilder.cs), which is what keeps the INSTANCING_ON
// variants in the build: Unity 5.6 strips them from a shader no instanced material uses.
Shader "RealLight/Performance/InstanceTest"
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
