// Markers over the world (the original's MeshBasicMaterial on the selection brackets, routes, rings and pins): flat
// colour from the vertices times a tint (and a texture's coverage, for text, or its colour too, for the floor's and
// the yard's decals), unlit, blended over what is behind, never writing depth. _ZTest set to
// Always draws a marker through whatever stands in front of it (the cause of a wait, deep among the racks); a
// destination blend of One adds light instead (lamplight pools and headlight beams after dark), in a screen blend when
// _Screen is on (the colour premultiplied, blended OneMinusDstColor One, so it never takes a surface past white).
// Lamp heads and status lamps can be made brighter at night (_HdrBoost, faded in with the night, so the bloom catches
// them and daytime colours stay as they are); standing water can take the hour's sky (_SkyTint). Markers sit in the
// same fog and ground haze as the world.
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
        // how many times brighter at full night (lamp heads, status lamps: about 2 to 3); 1 leaves it as it is
        _HdrBoost ("Brighter at night", Float) = 1
        // 1: the colour premultiplied by its opacity, for a screen blend (OneMinusDstColor, One)
        _Screen ("Screen blend", Float) = 0
        // how much of the hour's sky it reflects (standing water: about 1)
        _SkyTint ("Sky reflected", Float) = 0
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
                float _HdrBoost;
                float _Screen;
                float _SkyTint;
            CBUFFER_END

            // the hour's sky (SkyReflection) and whether it is there yet; the night (WorldNight); the ground haze (Daylight)
            TEXTURECUBE(_WfSkyCube);
            SAMPLER(sampler_WfSkyCube);
            float _WfSkyOn;
            float _WfNight;
            float4 _WfHaze;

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
                float3 positionWS : TEXCOORD2;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // The ground haze, as VertexLit has it: thickest low over the ground and away from the camera.
            half WfHaze(float3 p)
            {
                float dist = distance(p, _WorldSpaceCameraPos);
                return (half)(_WfHaze.x * exp2(-max(p.y, 0) * _WfHaze.y) * saturate((dist - _WfHaze.z) * _WfHaze.w));
            }

            half4 frag(Varyings i) : SV_Target
            {
                // the texture only covers (a font's glyphs); markers have none and sample white
                // (a decal takes the texture's colour as well)
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half4 c = i.color * _BaseColor * half4(lerp(half3(1, 1, 1), t.rgb, (half)_TexColor), t.a);
                // standing water takes the sky it faces (lying flat, it mirrors the sky above), more of it the flatter the
                // view; held under white, so only lamps bloom
                if (_SkyTint > 0 && _WfSkyOn > 0.5)
                {
                    float3 v = normalize(_WorldSpaceCameraPos - i.positionWS);
                    half3 sky = min(SAMPLE_TEXTURECUBE_LOD(_WfSkyCube, sampler_WfSkyCube, float3(-v.x, v.y, -v.z), 1).rgb, 1);
                    half f = 1.0h - (half)saturate(v.y);
                    c.rgb = lerp(c.rgb, sky, saturate((half)_SkyTint * (0.3h + 0.7h * f * f * f)));
                }
                // a lamp as much brighter at night as asked, fading in with the night so its daytime colour stays
                c.rgb *= lerp(1.0h, (half)_HdrBoost, (half)_WfNight);
                // into the fog as the rest of the world goes: towards its colour, or (light added) fading out
                half3 fogged = MixFog(c.rgb, i.fog);
                half visible = ComputeFogIntensity(i.fog);
                c.rgb = lerp(fogged, c.rgb, _Additive);
                c.a *= lerp(1, visible, _Additive);
                // and the ground haze the same way
                if (_WfHaze.x > 0)
                {
                    half h = WfHaze(i.positionWS);
                    c.rgb = lerp(c.rgb, unity_FogColor.rgb, h * (1.0h - (half)_Additive));
                    c.a *= 1.0h - h * (half)_Additive;
                }
                // a screen blend takes its colour premultiplied
                if (_Screen > 0.5) c.rgb *= c.a;
                return c;
            }
            ENDHLSL
        }
    }
}
