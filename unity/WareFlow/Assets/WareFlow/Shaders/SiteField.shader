// The site's light and shade field (WorldSiteField): a map over the site seen from straight above, which VertexLit reads
// once a pixel. Its R channel holds how much of the light from above (the sky, the hall's lamps, the yard's lamps)
// whatever stands over the ground there takes away: the foot of a wall or a rack, the floor under a rack, a parked
// container, and every frame the vehicles, people and pallets standing on the floor or the yard. Its other channels are
// worked out on the CPU (the yard lamps' light and the hall's lamp light and daylight) and copied in as they are.
//
//  "Mesh"   a contact shadow mesh (ContactShadows: a darkening that fades out over a metre or two, its strength in the
//           vertex alpha) drawn from above into R, keeping the strongest (a Max blend, so overlaps never add up).
//  "Blobs"  every thing that moves at once, one instance a thing (WorldSiteField's list: a turned box on the plan, its
//           half length and width, how far its shade fades out beyond it and how strong it is), into R the same way.
Shader "Hidden/WareFlow/SiteField"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

        // the field's box on the plan: x0, z0 (Unity's z) and 1 / its width and depth (m)
        float4 _WfFieldBox;

        // where a point of the plan lands in the field (clip space)
        float4 WfFieldClip(float2 xz)
        {
            float2 uv = (xz - _WfFieldBox.xy) * _WfFieldBox.zw;
        #if UNITY_UV_STARTS_AT_TOP
            return float4(uv.x * 2 - 1, 1 - uv.y * 2, 0.5, 1);
        #else
            return float4(uv * 2 - 1, 0.5, 1);
        #endif
        }
        ENDHLSL

        Pass
        {
            Name "Mesh"
            ZWrite Off ZTest Always Cull Off
            Blend One One
            BlendOp Max
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float4x4 _WfFieldObject;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float shade : TEXCOORD0;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 p = mul(_WfFieldObject, float4(v.positionOS.xyz, 1)).xyz;
                o.positionCS = WfFieldClip(p.xz);
                o.shade = v.color.a;
                return o;
            }

            float4 frag(Varyings i) : SV_Target { return float4(saturate(i.shade), 0, 0, 0); }
            ENDHLSL
        }

        Pass
        {
            Name "Blobs"
            ZWrite Off ZTest Always Cull Off
            Blend One One
            BlendOp Max
            ColorMask R

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            // two a thing: (x, z of its middle in Unity's frame, the cosine and sine of its turn), (half its length along
            // its own x, half its width, how far its shade fades out beyond that (m), its strength)
            StructuredBuffer<float4> _WfBlobs;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                // the point in the thing's own frame (m), its half size and its fade and strength
                float2 local : TEXCOORD0;
                nointerpolation float4 size : TEXCOORD1;
            };

            Varyings vert(uint id : SV_VertexID, uint inst : SV_InstanceID)
            {
                float4 a = _WfBlobs[inst * 2], b = _WfBlobs[inst * 2 + 1];
                // two triangles over the box and its fade
                const float2 CORNERS[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
                float2 local = CORNERS[min(id, 5u)] * (b.xy + b.z);
                float2 xz = a.xy + float2(local.x * a.z - local.y * a.w, local.x * a.w + local.y * a.z);
                Varyings o;
                o.positionCS = WfFieldClip(xz);
                o.local = local;
                o.size = b;
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                // full under the box itself, fading out smoothly beyond its edges (as the light from a wide sky or a row of
                // lamps overhead is hidden less and less)
                float d = length(max(abs(i.local) - i.size.xy, 0));
                float t = 1 - saturate(d / max(i.size.z, 1e-3));
                return float4(i.size.w * t * t * (3 - 2 * t), 0, 0, 0);
            }
            ENDHLSL
        }
    }
}
