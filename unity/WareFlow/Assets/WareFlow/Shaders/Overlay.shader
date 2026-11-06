// Markers over the world (the original's MeshBasicMaterial on the selection brackets, routes, rings and pins): flat
// colour from the vertices times a tint (and a texture's coverage, for text, or its colour too, for the floor's and
// the yard's decals), unlit, blended over what is behind, never writing depth. _ZTest set to
// Always draws a marker through whatever stands in front of it (the cause of a wait, deep among the racks); a
// destination blend of One adds light instead (lamplight pools and headlight beams after dark).
Shader "WareFlow/Overlay"
{
    Properties
    {
        _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        _MainTex ("Coverage (alpha)", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Depth test", Float) = 4
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination blend", Float) = 10
        _Additive ("Adds light (fades in fog)", Float) = 0
        _TexColor ("Texture's colour too (decals)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Overlay"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            ZTest [_ZTest]
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _MainTex_ST;
                float _ZTest;
                float _SrcBlend;
                float _DstBlend;
                float _Additive;
                float _TexColor;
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
                float fog : TEXCOORD1;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // the texture only covers (a font's glyphs); markers have none and sample white
                // (a decal takes the texture's colour as well)
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half4 c = i.color * _BaseColor * half4(lerp(half3(1, 1, 1), t.rgb, (half)_TexColor), t.a);
                // into the fog as the rest of the world goes: towards its colour, or (light added) fading out
                half3 fogged = MixFog(c.rgb, i.fog);
                half visible = ComputeFogIntensity(i.fog);
                c.rgb = lerp(fogged, c.rgb, _Additive);
                c.a *= lerp(1, visible, _Additive);
                return c;
            }
            ENDHLSL
        }
    }
}
