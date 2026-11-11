// The world's puffs of vapour and spray (WorldEffects): the lorries' exhaust, the mist thrown up by tyres on a wet road,
// the dust a lorry raises off a parched yard. Each puff is a quad facing the camera (WorldEffects lays them out in world
// space, one mesh for all of them), drawn as a soft, ragged ball: a round falloff broken up by the game's noise lattice
// drifting through it as it ages, so no two look alike and none is a disc. Lit as the world is (VertexLit): the hour's
// ambient light from the sky and the ground, the sun's or moon's, more when it shines through the puff towards the camera
// (vapour and spray scatter forwards); then the same tone map and grade, the far fog and the ground haze. Faded where it
// meets the ground, and as it nears the camera.
// Premultiplied alpha, no depth write, both faces.
Shader "WareFlow/Puff"
{
    Properties
    {
        // over how much height (m) a puff fades into the ground
        _Soft ("Soft edge into the ground (m)", Float) = 0.7
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Puffs"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Soft;
            CBUFFER_END

            // the game's noise lattice (SurfaceTextures), the hour's ambient light (Daylight) and grade, as VertexLit has them
            TEXTURE2D(_WfNoiseTex);
            SAMPLER(sampler_WfNoiseTex);
            float _WfAmbientOn;
            float4 _WfSHAr, _WfSHAg, _WfSHAb, _WfSHBr, _WfSHBg, _WfSHBb, _WfSHC;
            float4 _WfGrade, _WfGradeTint;
            float4 _WfHaze;
            // the world's glow after dark (WorldNight): lamps light the puffs a little at night
            float _WfGlow;

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                // xy the corner (0..1), z the puff's age (0..1 of its life), w its seed
                float4 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half4 color : COLOR;
                float4 uv : TEXCOORD1;
                half fog : TEXCOORD2;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.color = v.color;
                o.uv = v.uv;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half2 Noise(float2 x)
            {
                float2 i = floor(x), f = frac(x);
                float2 u = f * f * (3 - 2 * f);
                return (half2)SAMPLE_TEXTURE2D_LOD(_WfNoiseTex, sampler_WfNoiseTex, (i + u + 0.5) * (1.0 / 256.0), 0).rg;
            }

            // VertexLit's tone map (Khronos PBR Neutral) and the hour's grade, so a puff sits in the picture as the world does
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

            half3 Grade(half3 c)
            {
                half l = dot(c, half3(0.2126h, 0.7152h, 0.0722h));
                c = saturate(l + (c - l) * (half)_WfGrade.x);
                half3 s = sqrt(c);
                s += (half)_WfGrade.y * s * (1.0h - s) * (2.0h * s - 1.0h);
                return saturate(s * s * (half3)_WfGradeTint.rgb);
            }

            half3 Ambient(half3 n)
            {
                if (_WfAmbientOn > 0.5)
                    return max(half3(0, 0, 0), SHEvalLinearL0L1(n, _WfSHAr, _WfSHAg, _WfSHAb) + SHEvalLinearL2(n, _WfSHBr, _WfSHBg, _WfSHBb, _WfSHC));
                return SampleSH(n);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 c = i.uv.xy * 2 - 1;
                float age = i.uv.z, seed = i.uv.w;
                // a ragged ball: the round falloff, eaten into by two scales of noise that drift through it as it ages
                half r2 = (half)dot(c, c);
                half ball = saturate(1.0h - r2);
                ball *= ball;
                half2 n1 = Noise(i.uv.xy * 3.1 + seed * 41.3 + age * 1.7);
                half2 n2 = Noise(i.uv.xy * 7.3 - seed * 17.9 - age * 2.9);
                // (ragged most as it thins out: a young puff is denser and rounder)
                half rag = 0.5h + 0.5h * (half)age;
                half breakUp = saturate(0.8h + ((n1.r - 0.5h) * 1.2h + (n2.g - 0.5h) * 0.6h) * rag - r2 * 0.25h);
                half a = ball * breakUp * i.color.a;
                // softly into the ground (a quad facing the camera dips into it: faded by its height over the ground, which
                // needs no depth texture, so every preset draws it the same), and away as it nears the camera
                a *= (half)saturate(i.positionWS.y / max(_Soft, 0.05));
                float self = distance(i.positionWS, _WorldSpaceCameraPos);
                a *= (half)saturate((self - 1.5) * 0.4);
                clip(a - 0.002h);

                // the light: the sky's and the ground's from all round (a puff is lit from everywhere), the sun's on its
                // lit side and much more looking towards the sun through it (forward scattering)
                half3 albedo = i.color.rgb;
                half3 amb = Ambient(half3(0, 1, 0)) * 0.65h + Ambient(half3(0, -1, 0)) * 0.15h + Ambient(normalize(half3(c.x, 0.3h, c.y))) * 0.2h;
                Light sun = GetMainLight();
                half3 toCam = (half3)normalize(_WorldSpaceCameraPos - i.positionWS);
                half forward = saturate(dot(-toCam, (half3)sun.direction));
                half phase = 0.45h + 1.4h * forward * forward * forward;
                half thin = 1.0h - a * 0.6h;
                half3 light = amb + sun.color * (phase * thin * saturate(sun.direction.y * 3.0h + 0.2h));
                // the site's lamps catch it a little after dark
                light += half3(1.0h, 0.9h, 0.75h) * (0.08h * saturate((half)_WfGlow * 0.4h));
                half3 col = albedo * light;
                col = (half3)PbrNeutral(col);
                if (_WfGrade.w > 0) col = Grade(col);
                // the far fog and the ground's haze, as the world takes them
                col = MixFog(col, i.fog);
                if (_WfHaze.x > 0)
                {
                    float dist = distance(i.positionWS, _WorldSpaceCameraPos);
                    half haze = (half)(_WfHaze.x * exp2(-max(i.positionWS.y, 0) * _WfHaze.y) * saturate((dist - _WfHaze.z) * _WfHaze.w));
                    col = lerp(col, unity_FogColor.rgb, haze);
                }
                return half4(col * a, a);
            }
            ENDHLSL
        }
    }
}
