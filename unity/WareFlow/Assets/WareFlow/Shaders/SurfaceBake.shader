// The surface detail's textures, drawn once on the GPU when the game starts (SurfaceTextures): one layer of a texture
// array for each kind of surface (Surface.cs), each a seamless tile of a few metres made from noise. A texel holds
//   R  the albedo's shade: 0.5 leaves the part's own colour, below darkens it (pores, the binder between stones, grime,
//      knots), above lightens it (a stone's face, a scratch); VertexLit divides by the layer's mean, so on average a
//      part keeps its palette colour exactly;
//   G  the gloss: 0.5 leaves the surface's own smoothness, below rougher, above glossier (worn stones, polished patches);
//   BA the surface's tilt as a normal map's x and y (0.5 flat), from the height of the detail in metres over the
//      layer's tile, so the bumps are as deep as they would be in life (a 1.5 mm crack, a 4 mm stone).
// On a wall the layer's v runs up (rain streaks run down it, the cladding's stiffeners stand upright); on the ground
// and on roofs u runs east and v along the plan's z (the roof's ribs run along z).
//
// A second pass ("Copy") puts a photo-scanned layer in place of a drawn one where the game has it (Resources/Surfaces,
// packed by SurfacePhotos in the same encoding), at the mip that matches the array's size.
Shader "Hidden/WareFlow/SurfaceBake"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

        // the layer drawn now (a Surface value), the texture's size in texels, and the layer's tile in metres
        float _WfBakeKind;
        float _WfBakeSize;
        float _WfBakeTile;

        float4 vert(uint id : SV_VertexID) : SV_POSITION
        {
            // one triangle over the whole target
            float2 uv = float2((id << 1) & 2, id & 2);
            return float4(uv * 2 - 1, 0.5, 1);
        }
        ENDHLSL

        Pass
        {
            Name "Bake"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            // ---------------------------------------------------------------- seamless noise (everything wraps at the tile)

            float Hash12(float2 p)
            {
                float3 p3 = frac(p.xyx * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float2 Hash22(float2 p)
            {
                float3 p3 = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            float2 Wrap(float2 c, float2 per) { return c - per * floor(c / per); }

            // gradient noise in about [0, 1] at `freq` cells a tile (whole numbers, either axis), seamless at the tile
            float Noise(float2 uv, float2 freq, float seed)
            {
                float2 x = uv * freq;
                float2 i = floor(x), f = frac(x);
                float2 u = f * f * f * (f * (f * 6 - 15) + 10);
                float2 s = seed * float2(17.13, 31.71);
                float2 ga = Hash22(Wrap(i, freq) + s) * 2 - 1;
                float2 gb = Hash22(Wrap(i + float2(1, 0), freq) + s) * 2 - 1;
                float2 gc = Hash22(Wrap(i + float2(0, 1), freq) + s) * 2 - 1;
                float2 gd = Hash22(Wrap(i + float2(1, 1), freq) + s) * 2 - 1;
                float va = dot(ga, f), vb = dot(gb, f - float2(1, 0)), vc = dot(gc, f - float2(0, 1)), vd = dot(gd, f - float2(1, 1));
                return saturate(0.5 + 0.75 * lerp(lerp(va, vb, u.x), lerp(vc, vd, u.x), u.y));
            }

            // fractal noise: `oct` octaves from `freq` cells a tile, each twice as fine and `gain` as strong
            float Fbm(float2 uv, float2 freq, int oct, float seed, float gain = 0.5)
            {
                float sum = 0, amp = 1, norm = 0;
                for (int o = 0; o < oct; o++)
                {
                    sum += amp * Noise(uv, freq, seed + o * 7.7);
                    norm += amp;
                    amp *= gain;
                    freq *= 2;
                }
                return sum / norm;
            }

            // cells (Worley): the distance to the nearest point and the next, and the nearest cell's own random number
            float3 Cells(float2 uv, float2 freq, float seed, float jitter = 1)
            {
                float2 x = uv * freq;
                float2 i = floor(x), f = frac(x);
                float d1 = 8, d2 = 8, id = 0;
                [unroll] for (int y = -1; y <= 1; y++)
                [unroll] for (int xx = -1; xx <= 1; xx++)
                {
                    float2 g = float2(xx, y);
                    float2 c = Wrap(i + g, freq) + seed * float2(5.31, 9.17);
                    float2 o = 0.5 + (Hash22(c) - 0.5) * jitter;
                    float2 r = g + o - f;
                    float d = dot(r, r);
                    if (d < d1) { d2 = d1; d1 = d; id = Hash12(c * 1.37 + 0.5); }
                    else if (d < d2) d2 = d;
                }
                return float3(sqrt(d1), sqrt(d2), id);
            }

            // a noise value pushed apart about its middle (fractal sums bunch up round 0.5)
            float Con(float n, float k) { return saturate((n - 0.5) * k + 0.5); }

            // hairline cracks: the edges between cells, wavered by noise and kept only in stretches (where the noise
            // mask is high), so they run a metre or two and stop, as shrinkage cracks do; w is their width in cells
            float Crack(float2 uv, float freq, float seed, float w)
            {
                float2 warp = float2(Fbm(uv, 6, 3, seed + 1), Fbm(uv, 6, 3, seed + 2)) - 0.5;
                float3 c = Cells(frac(uv + warp * 0.05), freq, seed, 0.85);
                float mask = smoothstep(0.6, 0.72, Fbm(uv, 3, 3, seed + 3));
                return (1 - smoothstep(0, w, c.y - c.x)) * mask;
            }

            // ---------------------------------------------------------------- the kinds (Surface.cs)

            // a: the albedo's shade (1 = as it is); g: the gloss's change (0 = none); h: the height in metres
            struct Detail { float a, g, h; };

            Detail Make(float a, float g, float h) { Detail d; d.a = a; d.g = g; d.h = h; return d; }

            // a ridge across u every 1/n of the tile, `w` of a pitch wide, rounded (0 between, 1 on top)
            float Ridge(float u, float n, float w)
            {
                float x = abs(frac(u * n) - 0.5) * 2;
                return smoothstep(w, 0, 1 - x);
            }

            Detail Concrete(float2 uv)
            {
                // cloudy tone from the pour and the float, the sand and aggregate as a speckle, pores, the odd stain
                // (tyres, oil, water marks) and a few meandering hairline cracks
                float mottle = Con(Fbm(uv, 3, 5, 1), 2.4);
                float fine = Con(Fbm(uv, 32, 3, 2), 2.2);
                float speck = Noise(uv, 256, 6);
                float3 pores = Cells(uv, 160, 3);
                float pore = (1 - smoothstep(0.05, 0.16, pores.x)) * step(pores.z, 0.18);
                float stain = smoothstep(0.6, 0.82, Fbm(uv, 4, 4, 9));
                float crack = Crack(uv, 5, 7, 0.02);
                float a = 1 + (mottle - 0.5) * 0.2 + (fine - 0.5) * 0.12 + (speck - 0.5) * 0.10 - 0.3 * pore - 0.38 * crack - 0.12 * stain;
                float g = (mottle - 0.5) * 0.34 - (fine - 0.5) * 0.12 - 0.15 * pore + 0.14 * stain;
                float h = (mottle - 0.5) * 0.002 + (fine - 0.5) * 0.0006 + (speck - 0.5) * 0.0003 - 0.0006 * pore - 0.0014 * crack;
                return Make(a, g, h);
            }

            Detail Asphalt(float2 uv)
            {
                float3 st = Cells(uv, 96, 11);
                float stone = smoothstep(0.04, 0.32, st.y - st.x);
                float sand = Fbm(uv, 256, 2, 12);
                float patch = Fbm(uv, 3, 4, 13);
                float bleed = smoothstep(0.55, 0.75, patch);
                float worn = Con(Fbm(uv, 2, 4, 14), 2.2);
                float a = lerp(0.68, 0.92 + 0.45 * st.z, stone) * (1 + (sand - 0.5) * 0.14) * (1 - 0.2 * bleed) * (1 + (worn - 0.5) * 0.24);
                float g = stone * 0.10 * st.z - 0.06 + bleed * 0.16;
                float h = stone * 0.004 * (0.55 + 0.45 * st.z) + (sand - 0.5) * 0.0006;
                return Make(a, g, h);
            }

            Detail Cladding(float2 uv)
            {
                // the stiffeners pressed between the profile's ribs, upright; rain streaks down it; the paint's orange peel
                float stiff = Ridge(uv.x, 16, 0.18);
                float streak = smoothstep(0.5, 0.78, Fbm(uv, float2(28, 2), 4, 21));
                float mottle = Con(Fbm(uv, 2, 3, 22), 2.2);
                float peel = Noise(uv, 160, 23);
                float a = 1 - 0.2 * streak + (mottle - 0.5) * 0.12 + stiff * 0.04;
                float g = -0.12 * streak + (mottle - 0.5) * 0.1;
                float h = stiff * 0.0018 + (peel - 0.5) * 0.00012;
                return Make(a, g, h);
            }

            Detail Roof(float2 uv)
            {
                // a coil's chalky finish, the pans' small ribs along v, streaks down the slope, the odd spot of lichen
                float stiff = Ridge(uv.x, 24, 0.2);
                float chalk = Con(Fbm(uv, 3, 5, 31), 2.2);
                float streak = smoothstep(0.48, 0.78, Fbm(uv, float2(30, 2), 4, 32));
                float3 sp = Cells(uv, 22, 33);
                float lichen = (1 - smoothstep(0.08, 0.3, sp.x)) * step(sp.z, 0.12);
                float fine = Fbm(uv, 128, 2, 34);
                float a = 1 + (chalk - 0.5) * 0.3 - 0.18 * streak - 0.25 * lichen + (fine - 0.5) * 0.06 + stiff * 0.04;
                float g = -(chalk - 0.5) * 0.3 - 0.12 * streak - 0.2 * lichen;
                float h = stiff * 0.0022 + (fine - 0.5) * 0.0002;
                return Make(a, g, h);
            }

            Detail Paint(float2 uv)
            {
                float peel = Noise(uv, 140, 41);
                float mottle = Con(Fbm(uv, 4, 4, 42), 2.0);
                // scratches: thin streaks of two directions, sparse
                float s1 = smoothstep(0.93, 0.99, Noise(uv, float2(3, 90), 43));
                float s2 = smoothstep(0.94, 0.99, Noise(uv.yx, float2(4, 70), 44));
                float scratch = saturate(s1 + s2) * step(0.45, mottle);
                float3 ch = Cells(uv, 18, 45);
                float chip = (1 - smoothstep(0.03, 0.09, ch.x)) * step(ch.z, 0.07);
                float a = 1 + (mottle - 0.5) * 0.1 + 0.08 * scratch - 0.3 * chip;
                float g = (mottle - 0.5) * 0.16 - 0.18 * scratch - 0.25 * chip;
                float h = (peel - 0.5) * 0.00015 - 0.0002 * chip;
                return Make(a, g, h);
            }

            Detail Rubber(float2 uv)
            {
                float grain = Fbm(uv, 64, 3, 51);
                float scuff = smoothstep(0.7, 0.9, Fbm(uv, float2(4, 24), 3, 52));
                float a = 1 + (grain - 0.5) * 0.1 + 0.18 * scuff;
                float g = (grain - 0.5) * 0.06 - 0.06 * scuff;
                float h = (grain - 0.5) * 0.0004;
                return Make(a, g, h);
            }

            Detail Wood(float2 uv)
            {
                // the grain along u, its rings wavering; a knot here and there
                float warp = Fbm(uv, float2(2, 6), 3, 61);
                float grain = Fbm(uv, float2(2, 48), 3, 62);
                float rings = 0.5 + 0.5 * sin((uv.y * 40 + warp * 5) * 6.2831853);
                float3 kn = Cells(uv, 5, 63);
                float knot = (1 - smoothstep(0.02, 0.12, kn.x)) * step(kn.z, 0.3);
                float a = 1 + (grain - 0.5) * 0.30 + (rings - 0.5) * 0.10 - 0.38 * knot;
                float g = (grain - 0.5) * 0.08 - 0.05 * knot;
                float h = (grain - 0.5) * 0.0007 + rings * 0.0002 - 0.0004 * knot;
                return Make(a, g, h);
            }

            Detail Cardboard(float2 uv)
            {
                float fibre = Fbm(uv, 128, 3, 71);
                float flute = 0.5 + 0.5 * sin(uv.y * 100 * 6.2831853);
                float stain = Fbm(uv, 3, 4, 72);
                float a = 1 + (fibre - 0.5) * 0.10 - smoothstep(0.62, 0.8, stain) * 0.16;
                float g = (fibre - 0.5) * 0.05;
                float h = (fibre - 0.5) * 0.0002 + flute * 0.00012;
                return Make(a, g, h);
            }

            Detail Plastic(float2 uv)
            {
                float stipple = Noise(uv, 220, 81);
                float3 wr = Cells(uv, 7, 82);
                float wrinkle = smoothstep(0.0, 0.25, wr.y - wr.x);
                float scuff = Fbm(uv, 5, 3, 83);
                float a = 1 + (stipple - 0.5) * 0.03 + (scuff - 0.5) * 0.05;
                float g = (scuff - 0.5) * 0.2;
                float h = (stipple - 0.5) * 0.0001 + wrinkle * 0.0008;
                return Make(a, g, h);
            }

            Detail Glass(float2 uv)
            {
                float smudge = Fbm(uv, 4, 4, 91);
                float dust = Fbm(uv, 32, 2, 92);
                float a = 1 + (dust - 0.5) * 0.06;
                float g = -smoothstep(0.55, 0.8, smudge) * 0.22;
                return Make(a, g, 0);
            }

            Detail Metal(float2 uv)
            {
                // galvanised spangle, brushed along u
                float3 sp = Cells(uv, 14, 101);
                float brush = Fbm(uv, float2(2, 160), 2, 102);
                float a = 0.9 + 0.2 * sp.z + (brush - 0.5) * 0.08;
                float g = (sp.z - 0.5) * 0.24 + (brush - 0.5) * 0.12;
                float h = (brush - 0.5) * 0.0001;
                return Make(a, g, h);
            }

            Detail Grass(float2 uv)
            {
                float blades = Fbm(uv, 128, 3, 111);
                float clumps = Fbm(uv, 6, 3, 112);
                float a = 1 + (blades - 0.5) * 0.5 + (clumps - 0.5) * 0.22;
                float g = -(blades - 0.5) * 0.1;
                float h = (blades - 0.5) * 0.006 + (clumps - 0.5) * 0.01;
                return Make(a, g, h);
            }

            Detail Fabric(float2 uv)
            {
                float weave = sin(uv.x * 60 * 6.2831853) * sin(uv.y * 60 * 6.2831853);
                float wear = Fbm(uv, 4, 3, 121);
                float a = 1 + weave * 0.04 + (wear - 0.5) * 0.08;
                float g = 0;
                float h = weave * 0.0002;
                return Make(a, g, h);
            }

            Detail Masonry(float2 uv)
            {
                // concrete blocks 450 by 225 mm laid in stretcher bond: 4 a course, 8 courses a tile
                float row = floor(uv.y * 8);
                float bx = uv.x * 4 + fmod(row, 2) * 0.5;
                float2 cell = float2(floor(bx), row);
                float id = Hash12(Wrap(cell, float2(4, 8)) + 3.3);
                float fx = frac(bx), fy = frac(uv.y * 8);
                float jx = min(fx, 1 - fx) * 0.45, jy = min(fy, 1 - fy) * 0.225;
                float joint = 1 - smoothstep(0.004, 0.009, min(jx, jy));
                float face = Fbm(uv, 24, 3, 131);
                float a = (1 + (id - 0.5) * 0.12 + (face - 0.5) * 0.1) * (1 - 0.18 * joint);
                float g = -0.05 * joint + (face - 0.5) * 0.06;
                float h = -0.005 * joint + (face - 0.5) * 0.0008;
                return Make(a, g, h);
            }

            Detail Gravel(float2 uv)
            {
                float3 st = Cells(uv, 40, 141);
                float stone = smoothstep(0.02, 0.3, st.y - st.x);
                float a = lerp(0.62, 0.9 + 0.35 * st.z, stone);
                float g = stone * 0.06 - 0.04;
                float h = stone * 0.012 * (0.5 + 0.5 * st.z);
                return Make(a, g, h);
            }

            Detail Marking(float2 uv)
            {
                // paint worn through in patches where wheels turn on it, scuffed dull, tyre smudges along u, dust speckle
                float wear = smoothstep(0.58, 0.82, Fbm(uv, 4, 5, 151));
                float scuff = smoothstep(0.55, 0.85, Fbm(uv, float2(2, 18), 3, 152));
                float dust = Noise(uv, 200, 153);
                float a = 1 - 0.32 * wear - 0.12 * scuff + (dust - 0.5) * 0.08;
                float g = -0.2 * wear - 0.1 * scuff;
                float h = 0.0003 * (1 - wear) + (dust - 0.5) * 0.0002;
                return Make(a, g, h);
            }

            Detail Of(int kind, float2 uv)
            {
                switch (kind)
                {
                    case 1: return Concrete(uv);
                    case 2: return Asphalt(uv);
                    case 3: return Cladding(uv);
                    case 4: return Roof(uv);
                    case 5: return Paint(uv);
                    case 6: return Rubber(uv);
                    case 7: return Wood(uv);
                    case 8: return Cardboard(uv);
                    case 9: return Plastic(uv);
                    case 10: return Glass(uv);
                    case 11: return Metal(uv);
                    case 12: return Grass(uv);
                    case 13: return Fabric(uv);
                    case 14: return Masonry(uv);
                    case 15: return Gravel(uv);
                    case 16: return Marking(uv);
                    default: return Make(1, 0, 0);
                }
            }

            float4 frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                // the texel's own place in the tile, as the shaders will sample it (the same rows on every graphics API)
                float2 uv = positionCS.xy / _WfBakeSize;
                int kind = (int)round(_WfBakeKind);
                Detail d = Of(kind, uv);
                // the slope from the heights a texel either side (wrapping), in metres per metre
                float e = 1 / _WfBakeSize;
                float hx = Of(kind, frac(uv + float2(e, 0))).h - Of(kind, frac(uv - float2(e, 0))).h;
                float hy = Of(kind, frac(uv + float2(0, e))).h - Of(kind, frac(uv - float2(0, e))).h;
                float run = 2 * e * _WfBakeTile;
                float3 n = normalize(float3(-hx / run, -hy / run, 1));
                return float4(saturate(d.a * 0.5), saturate(0.5 + d.g), n.xy * 0.5 + 0.5);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Copy"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            // a packed photo layer, and the mip of it that has the array's size (log2 of its size over the array's)
            TEXTURE2D(_WfBakeSource);
            SAMPLER(sampler_WfBakeSource);
            float _WfBakeLod;

            float4 frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                return SAMPLE_TEXTURE2D_LOD(_WfBakeSource, sampler_WfBakeSource, positionCS.xy / _WfBakeSize, _WfBakeLod);
            }
            ENDHLSL
        }
    }
}
