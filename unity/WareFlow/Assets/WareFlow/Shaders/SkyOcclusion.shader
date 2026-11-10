// The sky's occlusion over the site (WorldSkyOcclusion), in two passes drawn now and then, never per frame:
//
//  "Height"  every opaque part of the world (the roofs left out: the cutaway lifts them) drawn from straight above into a
//            height map: each texel keeps the highest point over it (a Max blend, so no depth buffer is needed), with
//            conservative rasterisation so a thin upright, a rack's beam or a wall seen edge-on still marks its texel.
//  "Sky"     for each texel of a 3D texture over the site (x east, z along the plan, y up in metre slices) how much of the
//            sky a point there loses: eight directions, each marched out over about 11 m of the height map for its
//            highest horizon (from 20 cm out, so a shelf just overhead counts), the share of a cosine-weighted sky each
//            horizon hides (sin² of its angle), kept by quarter round the point (RGBA: towards +x, +z, -x, -z).
//
// VertexLit reads it once a pixel (WfSkyOcclusion): a floor or a roof counts all four quarters, a wall or a pallet's side
// only the one it faces. It darkens the sky's light and its reflections by it, so an aisle between tall racks, the
// floor and the pallets under their shelves, the yard beside a wall or between parked trailers take less of the sky's
// light, as they do in life. Screen-space ambient occlusion still gives the finer contact shading.
Shader "Hidden/WareFlow/SkyOcclusion"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

        // the site's box on the plan: x0, z0 (Unity's z) and 1 / its width and depth (m)
        float4 _WfSkyBox;
        ENDHLSL

        Pass
        {
            Name "Height"
            ZWrite Off ZTest Always Cull Off
            Blend One One
            BlendOp Max
            Conservative True

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float4x4 _WfSkyObject;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float height : TEXCOORD0;
            };

            Varyings vert(float4 positionOS : POSITION)
            {
                Varyings o;
                float3 p = mul(_WfSkyObject, float4(positionOS.xyz, 1)).xyz;
                float2 uv = (p.xz - _WfSkyBox.xy) * _WfSkyBox.zw;
            #if UNITY_UV_STARTS_AT_TOP
                o.positionCS = float4(uv.x * 2 - 1, 1 - uv.y * 2, 0.5, 1);
            #else
                o.positionCS = float4(uv * 2 - 1, 0.5, 1);
            #endif
                o.height = p.y;
                return o;
            }

            float frag(Varyings i) : SV_Target { return i.height; }
            ENDHLSL
        }

        // The lowest point over each texel of what stands tall (WorldSkyOcclusion draws only parts reaching over 1.6 m, so
        // the floors, slabs, yards and roads stay out; a texel nothing tall covers keeps the clear value, 100): where it is
        // well above the ground, as a tree's crown, a canopy or a shelf over an open bay is, the Sky pass knows there is
        // open space under it, which a height map alone cannot tell.
        Pass
        {
            Name "Bottom"
            ZWrite Off ZTest Always Cull Off
            Blend One One
            BlendOp Min
            Conservative True

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float4x4 _WfSkyObject;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float height : TEXCOORD0;
            };

            Varyings vert(float4 positionOS : POSITION)
            {
                Varyings o;
                float3 p = mul(_WfSkyObject, float4(positionOS.xyz, 1)).xyz;
                float2 uv = (p.xz - _WfSkyBox.xy) * _WfSkyBox.zw;
            #if UNITY_UV_STARTS_AT_TOP
                o.positionCS = float4(uv.x * 2 - 1, 1 - uv.y * 2, 0.5, 1);
            #else
                o.positionCS = float4(uv * 2 - 1, 0.5, 1);
            #endif
                o.height = p.y;
                return o;
            }

            float frag(Varyings i) : SV_Target { return i.height; }
            ENDHLSL
        }

        Pass
        {
            Name "Sky"
            ZWrite Off ZTest Always Cull Off Blend Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            TEXTURE2D(_WfSkyHeight);
            SAMPLER(sampler_WfSkyHeight);
            TEXTURE2D(_WfSkyBottom);
            SAMPLER(sampler_PointClamp);
            // this slice's height (m) and the volume's texels a side
            float _WfSkySliceY;
            float2 _WfSkySize;

            float4 vert(uint id : SV_VertexID) : SV_POSITION
            {
                // one triangle over the whole target
                float2 uv = float2((id << 1) & 2, id & 2);
                return float4(uv * 2 - 1, 0.5, 1);
            }

            float H(float2 uv) { return SAMPLE_TEXTURE2D_LOD(_WfSkyHeight, sampler_WfSkyHeight, uv, 0).r; }

            // the lowest point of what stands over a texel (the Bottom pass), read as it is, not blended with its neighbours
            float B(float2 uv) { return SAMPLE_TEXTURE2D_LOD(_WfSkyBottom, sampler_PointClamp, uv, 0).r; }

            float4 frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                float2 uv = positionCS.xy / _WfSkySize;
            #if !UNITY_UV_STARTS_AT_TOP
                uv.y = 1 - uv.y;
            #endif
                float y = _WfSkySliceY;
                // metres to the height map's uv
                float2 m2uv = _WfSkyBox.zw;
                // the steps out along each direction (m): the first ones for a shelf just overhead or a pallet beside,
                // the far ones for a wall or a row of racks
                const float R[8] = { 0.2, 0.45, 0.9, 1.6, 2.6, 4.0, 6.5, 10.5 };
                // the share of a cosine-weighted sky below each direction's highest horizon, at elevation atan(t):
                // sin² = t² / (1 + t²); eight directions 45° apart, starting 22.5° from +x (towards +z)
                // Each step takes the lowest of three points 70 cm apart across the way it looks, so only what is wide
                // hides the sky: a wall, a row of racks, a trailer, a canopy, not a lamp hanging from the roof, a lamp
                // post, a wall light or a rack's upright, which would each leave a dark spot round their foot.
                float hide[8];
                [unroll] for (int d = 0; d < 8; d++)
                {
                    float a = d * (PI / 4) + PI / 8;
                    float2 along = float2(cos(a), sin(a));
                    float2 dir = along * m2uv;
                    float2 across = float2(-along.y, along.x) * m2uv * 0.35;
                    float most = 0;
                    [unroll] for (int s = 0; s < 8; s++)
                    {
                        float2 q = uv + dir * R[s];
                        float h = min(H(q), min(H(q + across), H(q - across)));
                        float t = max(0, (h - y) / R[s]);
                        // A height map takes a tree's crown or a canopy for a column down to the ground. Where there is
                        // open space under it (its lowest point well above this one), the sky still comes in from the
                        // side, so it hides less: a third as much with 1.8 m or more of room under it.
                        // (nothing tall written there: a low thing standing on the ground, or the ground itself)
                        float b = B(q);
                        float room = b < 50 ? b - y : -1;
                        most = max(most, t * t / (1 + t * t) * lerp(1, 0.3, saturate((room - 0.3) / 1.5)));
                    }
                    hide[d] = most;
                }
                // by quarter: towards +x, +z, -x and -z (two directions each), so a wall or a pallet's side counts only the
                // horizons on the side it faces (VertexLit's WfSkyOcclusion)
                return float4(hide[7] + hide[0], hide[1] + hide[2], hide[3] + hide[4], hide[5] + hide[6]) * 0.5;
            }
            ENDHLSL
        }
    }
}
