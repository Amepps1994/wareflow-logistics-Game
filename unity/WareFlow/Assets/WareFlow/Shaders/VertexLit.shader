// The models' one material (the original's litMaterial with vertexColors): URP physically based lighting on the
// colour baked into each vertex (GeoBuilder), times a tint, with its own smoothness and metalness. Casts and receives
// shadows; draws in the depth and depth-normals passes so screen-space effects see it. The ground's materials also
// take a tiling texture laid flat over the plan (the original's planarUV): its grain or concrete slabs shade the colour.
Shader "WareFlow/VertexLit"
{
    Properties
    {
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.3
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Emission ("Glow", Float) = 0
        _GlowColor ("Glow colour", Color) = (1, 0.84, 0.6, 1)
        _GroundTex ("Ground texture (laid flat)", 2D) = "white" {}
        _GroundTile ("Metres a tile (0: none)", Float) = 0
        // opaque unless a material says otherwise: the roof while it lifts and fades, the fence's mesh (the tint's alpha
        // is the opacity then, blended SrcAlpha / OneMinusSrcAlpha in the Transparent queue)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination blend", Float) = 0
        [Enum(Off, 0, On, 1)] _ZWrite ("Depth write", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half _Smoothness;
            half _Metallic;
            half _Emission;
            half4 _GlowColor;
            float4 _GroundTex_ST;
            float _GroundTile;
        CBUFFER_END
        TEXTURE2D(_GroundTex);
        SAMPLER(sampler_GroundTex);
        // the light inside the warehouse after dark (WorldNight): its colour, the building's box (x0, z0, x1, z1 in
        // world space) and the height it reaches
        float4 _WfIndoor;
        float4 _WfIndoorBox;
        float _WfIndoorTop;
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : COLOR;
                half fog : TEXCOORD2;
            };

            // The original's tone mapping (three's NeutralToneMapping, Khronos PBR Neutral): colours pass through all but
            // unchanged up to a bright grey and only the brightest are rolled off, so the palette shows as chosen and the
            // sunlit whites keep their shape. Done here because the camera runs without post-processing.
            float3 PbrNeutral(float3 color)
            {
                const float startCompression = 0.8 - 0.04;
                const float desaturation = 0.15;
                float x = min(color.r, min(color.g, color.b));
                float offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
                color -= offset;
                float peak = max(color.r, max(color.g, color.b));
                if (peak < startCompression) return color;
                const float d = 1 - startCompression;
                float newPeak = 1 - d * d / (peak + d - startCompression);
                color *= newPeak / peak;
                float g = 1 - 1 / (desaturation * (peak - newPeak) + 1);
                return lerp(color, newPeak.xxx, g);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                InputData input = (InputData)0;
                input.positionWS = i.positionWS;
                input.positionCS = i.positionCS;
                input.normalWS = normalize(i.normalWS);
                input.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                input.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                input.fogCoord = i.fog;
                input.bakedGI = SampleSH(input.normalWS);
                input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                input.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = i.color.rgb * _BaseColor.rgb;
                // the ground's grain or slabs, tiled over the plan (x east; Unity's z is the plan's north)
                if (_GroundTile > 0) surface.albedo *= SAMPLE_TEXTURE2D(_GroundTex, sampler_GroundTex, i.positionWS.xz / _GroundTile).rgb;
                // (the opacity of a see-through material; opaque ones blend One Zero and leave it unused)
                surface.alpha = _BaseColor.a;
                surface.metallic = _Metallic;
                surface.smoothness = _Smoothness;
                surface.occlusion = 1;
                surface.specular = half3(0, 0, 0);
                surface.normalTS = half3(0, 0, 1);

                half4 c = UniversalFragmentPBR(input, surface);
                // what glows after dark (lit windows, screens, lamp heads): a warm light, as strong as the night is
                c.rgb += _GlowColor.rgb * _Emission;
                // inside the building after dark, everything gets the high-bay lamps' light
                float3 p = i.positionWS;
                float wfIn = step(_WfIndoorBox.x, p.x) * step(p.x, _WfIndoorBox.z) * step(_WfIndoorBox.y, p.z) * step(p.z, _WfIndoorBox.w) * step(p.y, _WfIndoorTop);
                c.rgb += surface.albedo * _WfIndoor.rgb * wfIn;
                c.rgb = PbrNeutral(c.rgb);
                c.rgb = MixFog(c.rgb, input.fogCoord);
                return c;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            float4 vert(Attributes v) : SV_POSITION
            {
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDir = normalize(_LightPosition - positionWS);
            #else
                float3 lightDir = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDir));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return positionCS;
            }

            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float4 vert(float4 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS.xyz); }
            half frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target { return half4(NormalizeNormalPerPixel(i.normalWS), 0); }
            ENDHLSL
        }
    }
}
