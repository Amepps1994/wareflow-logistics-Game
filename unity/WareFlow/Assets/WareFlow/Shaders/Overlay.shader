// Markers over the world (the original's MeshBasicMaterial on the selection brackets, routes, rings and pins): flat
// colour from the vertices times a tint (and a texture's coverage, for text), unlit, blended over what is behind, never writing depth. _ZTest set to
// Always draws a marker through whatever stands in front of it (the cause of a wait, deep among the racks).
Shader "WareFlow/Overlay"
{
    Properties
    {
        _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        _MainTex ("Coverage (alpha)", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Depth test", Float) = 4
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Overlay"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _MainTex_ST;
                float _ZTest;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // the texture only covers (a font's glyphs); markers have none and sample white
                half cover = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a;
                return i.color * _BaseColor * half4(1, 1, 1, cover);
            }
            ENDHLSL
        }
    }
}
