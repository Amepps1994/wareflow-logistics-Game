// The models' one material (the original's litMaterial with vertexColors): URP physically based lighting on the
// colour baked into each vertex (GeoBuilder), times a tint, with its own smoothness and metalness. Casts and receives
// shadows; draws in the depth and depth-normals passes so screen-space effects see it. The ground's materials also
// take a tiling texture laid flat over the plan (the original's planarUV): its grain or concrete slabs shade the colour.
//
// The vertex colour's alpha carries a part's own gloss or night glow (GeoBuilder.AlphaOf: 1 neither; 0.5..0.99 gloss;
// 0..0.45 glow). The light is the game's own: the hour's directional ambient (Daylight's spherical harmonics) and the
// hour's sky in the reflections (SkyReflection), each falling back to URP's when the game has not set them. Weather lies
// on outdoor surfaces (wet, snow, rain ripples), the hour's grade follows the tone map, and what glows after dark goes on
// after the tone map, so only it passes 1.0 for the bloom. Every switch is a uniform branch on a material value or a
// global (materials are made at runtime, so shader_feature keywords would be stripped from players).
//
// Surface detail (SurfaceTextures, Surface.cs): each part carries what it is made of in its first UV channel (kind,
// seed). The kind's layer of a generated texture array, mapped three ways over the part in its own space (so it rides
// with a moving vehicle), shades the albedo, tips the normal and varies the gloss: concrete's pores and hairline cracks,
// asphalt's stones, the cladding's stiffeners and rain streaks, a coil roof's chalking, paint's orange peel and
// scratches, wood grain, cardboard fibre, galvanised spangle, grass. Larger tone variation breaks the tiling, walls
// gather grime at their foot, and rain pools on the ground in shallow puddles that turn mirror-smooth. The depth-normals
// pass writes the same normal and smoothness, so screen-space reflections (URP's, on Ultra and High) see wet ground,
// glossy floors and paint as the lit pass draws them.
Shader "WareFlow/VertexLit"
{
    Properties
    {
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.3
        _Metallic ("Metallic", Range(0, 1)) = 0
        // added after the tone map (lit windows, screens: WorldNight), so it can pass 1.0 and bloom
        _Emission ("Glow", Float) = 0
        _GlowColor ("Glow colour", Color) = (1, 0.84, 0.6, 1)
        // an even light added before the tone map (snow's own brightness on the ground: WorldWeather)
        _Lift ("Even light", Float) = 0
        // 1: snow, wet and rain ripples outdoors; 0.5: wet but only a dusting of snow and no ripples (stock whose colour
        // means something: the pallets' loads); 0: none (indoors, people); -1: ripples only (the ground and paving, which
        // shade their own wet and snow)
        _Weather ("Weather on this surface", Float) = 1
        // 1: the rain's rings ride with the object (vehicles), so they stay where the drops land on a moving roof
        _RippleFollow ("Ripples ride with the object", Float) = 0
        _GroundTex ("Ground texture (laid flat)", 2D) = "white" {}
        _GroundTile ("Metres a tile (0: none)", Float) = 0
        // 1: a part without a gloss of its own takes its surface kind's smoothness; 0: the material keeps its own (the
        // ground and the paving, whose smoothness follows the rain: WorldWeather)
        _KindGloss ("Surface kinds set the gloss", Float) = 1
        // 1: open water (the river, the harbour: WorldScenery.WaterMaterial): waves, its own colour and gloss
        _Water ("Open water", Float) = 0
        // opaque unless a material says otherwise: the roof while it lifts and fades, the fence's mesh (the tint's alpha
        // is the opacity then, blended SrcAlpha / OneMinusSrcAlpha in the Transparent queue)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination blend", Float) = 0
        [Enum(Off, 0, On, 1)] _ZWrite ("Depth write", Float) = 1
        // which faces are drawn: the back ones culled but for the leaf cards (graphics round 8: WorldLeaves, both faces)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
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
            half _Lift;
            half _Weather;
            half _RippleFollow;
            half _KindGloss;
            half _Water;
        CBUFFER_END
        TEXTURE2D(_GroundTex);
        SAMPLER(sampler_GroundTex);
        // the surface detail (SurfaceTextures): its layers, whether it is on and how strongly, and each kind's settings
        TEXTURE2D_ARRAY(_WfSurfTex);
        SAMPLER(sampler_WfSurfTex);
        float _WfSurfOn, _WfSurfAmount;
        float4 _WfSurfA[17], _WfSurfB[17], _WfSurfC[17];
        // the light inside the warehouse after dark (WorldNight): its colour, the building's box (x0, z0, x1, z1 in
        // world space) and the height it reaches
        float4 _WfIndoor;
        float4 _WfIndoorBox;
        float _WfIndoorTop;
        // where the weather never reaches (WorldNight): the building's box up to just over its walls (_WfWeatherTop; the
        // roof stays out), and the office block's inside (_WfDryBox up to _WfDryTop; none while _WfDryTop is 0), which
        // the cutaway opens to view
        float _WfWeatherTop;
        float4 _WfDryBox;
        float _WfDryTop;
        // the weather (WorldWeather): how wet and how snowy the outdoors is, the rain falling now, the ripples' clock
        float _WfWet, _WfSnow, _WfRain, _WfTime;
        // the Graphics setting's world detail (GraphicsQuality): 2 Ultra and High, 1 Balanced, 0 Low
        float _WfDetail;
        // the site's box (x0, z0, x1, z1 in world space: its lawns are mown in stripes) and how dry the grass is
        // (a heatwave yellows it: WorldWeather), both from WorldHallLight and WorldWeather
        float4 _WfSiteBox;
        float _WfGrassDry;
        // the tracks on the ground (graphics round 8: WorldTracks): the map over the site (R how pressed the ground is), its
        // box (x0, z0, 1 / its size); x on, y how much snow lies (the ruts' slush), z how wet the yard is (the dried lanes)
        TEXTURE2D(_WfTrackTex);
        SAMPLER(sampler_WfTrackTex);
        float4 _WfTrackBox, _WfTrack;

        // A fixed hash of a point of the plan to [0, 1) (Dave Hoskins' hash12).
        float WfHash(float2 q)
        {
            float3 p3 = frac(q.xyx * 0.1031);
            p3 += dot(p3, p3.yzx + 33.33);
            return frac((p3.x + p3.y) * p3.z);
        }

        // The wind (WorldWind): x and z the way it blows over the plan (Unity's x east, z north; unit length), y how hard
        // it moves the foliage (0 still: a calm, Reduced motion), w its clock (real seconds the game has run; held while
        // the game is paused, so a paused world stands still)
        float4 _WfWind;

        // How far the wind moves a point of foliage, in world space: the trees' crowns, the hedges and the shrubs (the
        // grass surface kind standing clear of the ground; the lawns lie flat and stay). A tree bends more the higher the
        // point (with the square of its height, as a cantilever does), leaning downwind as a gust goes through and swaying
        // back about its own period, each tree in a phase of its own that varies smoothly over the plan (so a crown never
        // tears); gusts run downwind across the site in bands some 25-40 m apart, so the trees along a fence lean one
        // after another; and the leaves stir in a quicker motion of a centimetre or two, so a hedge rustles too. Every pass
        // that draws the geometry moves it the same way: with depth priming the lit pass draws only where its depth is the
        // depth pass's to the bit, so the sums are `precise`. Zero (and nothing worked out) for anything else.
        float3 WfWind(float3 p, float kind)
        {
            precise float3 o = 0;
            [branch] if (_WfWind.y > 0.001 && abs(kind - 12.0) < 0.25 && p.y > 0.25)
            {
                precise float2 dir = _WfWind.xz;
                precise float t = _WfWind.w;
                precise float along = dot(p.xz, dir);
                precise float gust = saturate(0.55 + 0.3 * sin(along * 0.16 - t * 1.05) + 0.2 * sin(along * 0.37 + p.x * 0.05 - t * 2.1));
                precise float phase = 2.1 * sin(p.x * 0.13) + 1.7 * sin(p.z * 0.11 + 1.3);
                precise float h = saturate(p.y * (1.0 / 8.5));
                // an 8.5 m tree's top moves up to some 60 cm in a gale
                precise float a = 0.6 * _WfWind.y * h * h;
                precise float sway = sin(t * 2.3 + phase) * (0.35 + 0.65 * gust);
                precise float across = sin(t * 1.6 + phase * 1.3) * (0.15 + 0.25 * gust);
                precise float2 xz = dir * (a * (0.65 * gust + 0.35 * sway)) + float2(-dir.y, dir.x) * (a * across);
                precise float leaf = _WfWind.y * (0.01 + 0.018 * gust) * saturate(p.y * 0.8);
                precise float3 stir = float3(sin(t * 6.3 + p.x * 3.1 + p.y * 1.7), sin(t * 7.1 + p.z * 2.9 + p.x * 1.3), sin(t * 5.7 + p.z * 3.3 - p.y * 2.3));
                o = float3(xz.x, 0, xz.y) + stir * leaf;
            }
            return o;
        }

        // The vertex's place for every pass that draws it (the lit pass, the depth and the depth-normals passes): the
        // object's own transform, the wind's sway added in world space (WfWind; nothing for what is not foliage).
        VertexPositionInputs WfPositionInputs(float3 positionOS, float kind)
        {
            VertexPositionInputs v;
            precise float3 ws = TransformObjectToWorld(positionOS);
            ws += WfWind(ws, kind);
            v.positionWS = ws;
            v.positionVS = TransformWorldToView(ws);
            v.positionCS = TransformWorldToHClip(ws);
            float4 ndc = v.positionCS * 0.5f;
            v.positionNDC.xy = float2(ndc.x, ndc.y * _ProjectionParams.x) + ndc.w;
            v.positionNDC.zw = v.positionCS.zw;
            return v;
        }

        // ---- leaf cards (graphics round 8: WorldLeaves; the material's _WF_LEAVES). Each card is a spray of leaves cut out
        // of the drawn atlas (LeafTextures: A the leaves' coverage, cut at a half; R each leaf's own shade; G and B how it is
        // tipped across the card). In the wind each card flutters about itself on top of the crown's sway: its corners move
        // a few centimetres, each to a beat of its own (the card's seed), more in a gust, so the card flicks and turns and
        // a crown in a breeze shimmers; nothing moves in a calm, under Reduced motion or while the game is paused. Every
        // pass puts a corner in the same place (`precise`, as WfWind).
        TEXTURE2D(_WfLeafTex);
        SAMPLER(sampler_WfLeafTex);

        float3 WfFlutter(float3 p, float2 kindSeed, float2 leafUV)
        {
            precise float3 o = 0;
            [branch] if (_WfWind.y > 0.001)
            {
                precise float t = _WfWind.w;
                precise float ph = kindSeed.y * 6.2831853;
                // the corner (-1 or 1 each way: the atlas's quarters are half its side)
                precise float2 c = frac(leafUV * 2.0) * 2.0 - 1.0;
                precise float gust = saturate(0.5 + 0.5 * sin(dot(p.xz, _WfWind.xz) * 0.16 - t * 1.05));
                precise float amp = (0.03 + 0.07 * gust) * _WfWind.y;
                precise float a = sin(t * (5.3 + 2.1 * kindSeed.y) + ph);
                precise float b = sin(t * (7.7 - 1.9 * kindSeed.y) + ph * 1.7);
                o = float3(c.x * a, c.x * c.y * b + c.y * a * 0.6, c.y * b) * amp;
            }
            return o;
        }

        // A leaf card's corner as every pass places it: the crown's sway (WfWind) and the card's own flutter.
        VertexPositionInputs WfLeafPositionInputs(float3 positionOS, float2 kindSeed, float2 leafUV)
        {
            VertexPositionInputs v;
            precise float3 ws = TransformObjectToWorld(positionOS);
            ws += WfWind(ws, kindSeed.x);
            ws += WfFlutter(ws, kindSeed, leafUV);
            v.positionWS = ws;
            v.positionVS = TransformWorldToView(ws);
            v.positionCS = TransformWorldToHClip(ws);
            float4 ndc = v.positionCS * 0.5f;
            v.positionNDC.xy = float2(ndc.x, ndc.y * _ProjectionParams.x) + ndc.w;
            v.positionNDC.zw = v.positionCS.zw;
            return v;
        }

        // The card's leaves here: clipped where there is none (every pass cuts the same outline).
        half4 WfLeafCut(float2 leafUV)
        {
            half4 leaf = SAMPLE_TEXTURE2D(_WfLeafTex, sampler_WfLeafTex, leafUV);
            clip(leaf.a - 0.5h);
            return leaf;
        }

        // Smooth value noise over the plan in [0, 1] (one cell a unit), two of it (R, G): the large tone variation and the
        // puddles. One bilinear read of the lattice (SurfaceTextures.Noise, 256 cells, repeating) between the four
        // corners round x, the smoothstep folded into where it reads, gives what interpolating four hashes would.
        TEXTURE2D(_WfNoiseTex);
        SAMPLER(sampler_WfNoiseTex);

        half2 WfNoise(float2 x)
        {
            float2 i = floor(x), f = frac(x);
            float2 u = f * f * (3 - 2 * f);
            return (half2)SAMPLE_TEXTURE2D_LOD(_WfNoiseTex, sampler_WfNoiseTex, (i + u + 0.5) * (1.0 / 256.0), 0).rg;
        }

        // Rain landing on standing water (and, faintly, on wet ground and roofs): in each cell of two offset grids (about
        // 50 and 35 cm) a ring starts at a random place and time, grows to some 10-14 cm across as real drops' rings do,
        // and fades; the rings' slopes tip the normal so the sky's reflection and the light's glint ripple, and `rings`
        // says how much ring crest is here (an even grey rain sky reflects much the same whichever way the normal tips, so
        // the crests also catch a little light of their own). The rings are 3-4 cm wide, so they show only close in (see
        // WfSurface), and fade out beyond 100-160 m.
        half3 WfRipples(float3 p, half3 n, half k, out half rings)
        {
            float2 slope = 0;
            float crest = 0;
            // on a vehicle the grid is laid from its own origin, so the rings move with it (the static world's from 0)
            float2 origin = _RippleFollow > 0.5 ? float2(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m23) : float2(0, 0);
            [unroll] for (int layer = 0; layer < 2; layer++)
            {
                float scale = layer == 0 ? 2.0 : 2.9;
                float2 q = (p.xz - origin) * scale + layer * 37.7;
                float2 cell = floor(q);
                float2 f = frac(q) - 0.5;
                float h = WfHash(cell);
                // (scattered ±0.1 of a cell, so a grown ring never reaches the cell's edge, where it would be cut off)
                float2 centre = (float2(h, frac(h * 13.7)) - 0.5) * 0.2;
                float t = frac(_WfTime * (0.8 + 0.35 * layer) + h);
                float2 d = f - centre;
                float r = max(length(d), 1e-4);
                // the ring's profile exp(-x²) at x = (r - its radius) · 12, fading as it grows; its slope across the plan
                float x = (r - t * 0.28) * 12;
                float ring = exp(-x * x) * (1 - t);
                slope += (d / r) * (-24 * x * ring * scale);
                crest += ring;
            }
            float fade = saturate((160 - distance(p, _WorldSpaceCameraPos)) / 60);
            n.xz -= (half2)(slope * (0.013 * k * fade));
            rings = (half)(saturate(crest) * k * fade);
            return normalize(n);
        }

        // What a surface is at a point, before the light: shared by the lit pass and the depth-normals pass (which needs
        // the same normal and smoothness for the screen-space reflections).
        struct WfSurfaceOut
        {
            half3 albedo;
            // the vertex colour times the tint, as it was before any shading (what glows after dark glows in it)
            half3 tint;
            half smoothness;
            half metallic;
            half3 normalWS;
            half glow;
            // how much rain-ring crest is here (the lit pass gives the crests a little light of their own)
            half rings;
            // how much standing water lies here (the ground's puddles), where the rain's drops ring
            half pool;
            // inside the hall under its high-bay lamps (after dark)
            half wfIn;
            // the ground pressed to slush in lying snow by the wheels and feet (WorldTracks): its snow's own light goes
            half trackSnow;
        };

        // The kind's layer sampled three ways in the part's own space (Ben Golus' triplanar with the whiteout blend and
        // the mirrored sides put right): the albedo and gloss codes, and the detail's normal in object space. Flat faces
        // (nearly all of the world) take one sample; only slanted and curved ones blend two or three. The samples sit in
        // branches, so they take their mip from the point's screen-space change (dqx, dqy), found outside any branch.
        void WfTriplanar(float layer, float3 q, float3 dqx, float3 dqy, half3 nO, half strength, out half2 code, out half3 nDetail)
        {
            half3 w = max(abs(nO) - 0.4h, 0.0h);
            w /= max(w.x + w.y + w.z, 1e-4h);
            half3 sgn = step(0.0h, nO) * 2.0h - 1.0h;
            code = 0;
            half3 acc = 0;
            [branch] if (w.x > 0.01h)
            {
                half4 t = SAMPLE_TEXTURE2D_ARRAY_GRAD(_WfSurfTex, sampler_WfSurfTex, float2(q.z * sgn.x, q.y), layer, float2(dqx.z * sgn.x, dqx.y), float2(dqy.z * sgn.x, dqy.y));
                half2 tn = (t.ba * 2.0h - 1.0h) * strength;
                tn.x *= sgn.x;
                half tz = sqrt(saturate(1.0h - dot(tn, tn)));
                half3 n3 = half3(tn + nO.zy, tz * nO.x);
                code += t.rg * w.x;
                acc += n3.zyx * w.x;
            }
            [branch] if (w.y > 0.01h)
            {
                half4 t = SAMPLE_TEXTURE2D_ARRAY_GRAD(_WfSurfTex, sampler_WfSurfTex, float2(q.x * sgn.y, q.z), layer, float2(dqx.x * sgn.y, dqx.z), float2(dqy.x * sgn.y, dqy.z));
                half2 tn = (t.ba * 2.0h - 1.0h) * strength;
                tn.x *= sgn.y;
                half tz = sqrt(saturate(1.0h - dot(tn, tn)));
                half3 n3 = half3(tn + nO.xz, tz * nO.y);
                code += t.rg * w.y;
                acc += n3.xzy * w.y;
            }
            [branch] if (w.z > 0.01h)
            {
                half4 t = SAMPLE_TEXTURE2D_ARRAY_GRAD(_WfSurfTex, sampler_WfSurfTex, float2(-q.x * sgn.z, q.y), layer, float2(-dqx.x * sgn.z, dqx.y), float2(-dqy.x * sgn.z, dqy.y));
                half2 tn = (t.ba * 2.0h - 1.0h) * strength;
                tn.x *= -sgn.z;
                half tz = sqrt(saturate(1.0h - dot(tn, tn)));
                half3 n3 = half3(tn + nO.xy, tz * nO.z);
                code += t.rg * w.z;
                acc += n3.xyz * w.z;
            }
            nDetail = normalize(acc + nO * 1e-3h);
        }

        // Everything the surface is at p: the vertex colour (its alpha carrying a part's own gloss or glow), the ground's
        // texture, the surface detail of the part's kind, the weather (wet, snow, puddles, rain rings) and the indoor light.
        // `pOS`/`nOS` are the point and the normal in the part's own space; `kindSeed` its first UV channel.
        WfSurfaceOut WfSurface(float3 p, float3 pOS, half3 normalWS, half3 nOS, half4 color, float2 kindSeed)
        {
            WfSurfaceOut s;
            s.pool = 0;
            s.trackSnow = 0;
            half3 geomN = normalWS;
            // how the part's own position changes across the screen, for the detail's mips (taken before any branch)
            float3 dpx = ddx(pOS), dpy = ddy(pOS);
            // inside the building's box: the high-bay lamps' light after dark (up to the lamps), and never any weather
            // (up to the top of the walls); nor in the office block
            half inBox = step(_WfIndoorBox.x, p.x) * step(p.x, _WfIndoorBox.z) * step(_WfIndoorBox.y, p.z) * step(p.z, _WfIndoorBox.w);
            s.wfIn = inBox * step(p.y, _WfIndoorTop);
            half dry = inBox * step(p.y, _WfWeatherTop);
            if (_WfDryTop > 0)
                dry = max(dry, step(_WfDryBox.x, p.x) * step(p.x, _WfDryBox.z) * step(_WfDryBox.y, p.z) * step(p.z, _WfDryBox.w) * step(p.y, _WfDryTop));
            half outdoor = 1.0h - dry;
            // how squarely a surface faces the sky: 1 for a roof or a box's top, 0 for a wall
            half up = saturate(normalWS.y * 2.5h - 1.5h);

            // the vertex alpha (GeoBuilder.AlphaOf): 1 neither; 0.5..0.99 this part's own smoothness; 0..0.45 its glow
            half va = color.a;
            bool partGloss = va >= 0.495h && va < 0.995h;
            half smoothness = partGloss ? saturate((va - 0.5h) * (1.0h / 0.49h)) : _Smoothness;
            s.glow = va < 0.475h ? saturate(1.0h - va * (1.0h / 0.45h)) : 0.0h;

            s.tint = color.rgb * _BaseColor.rgb;
            half3 albedo = s.tint;
            // the ground's grain or slabs, tiled over the plan (x east; Unity's z is the plan's north)
            if (_GroundTile > 0) albedo *= SAMPLE_TEXTURE2D(_GroundTex, sampler_GroundTex, p.xz / _GroundTile).rgb;
            half metallic = _Metallic;
            // the tracks the traffic and the people have made here (graphics round 8: WorldTracks), on the ground outdoors
            half track = 0;
        #if defined(_WF_TRACKS)
            if (_WfTrack.x > 0 && outdoor > 0.5h && p.y < 0.35 && geomN.y > 0.8h)
            {
                float2 tuv = (p.xz - _WfTrackBox.xy) * _WfTrackBox.zw;
                if (tuv.x > 0 && tuv.y > 0 && tuv.x < 1 && tuv.y < 1) track = (half)SAMPLE_TEXTURE2D_LOD(_WfTrackTex, sampler_WfTrackTex, tuv, 0).r;
            }
        #endif
            // snow lying on the ground and on what faces the sky hides the detail under it
            half lying = (half)_WfSnow * outdoor * smoothstep(0.35h, 0.85h, normalWS.y) * step(0.5h, abs(_Weather)) * (1.0h - track * 0.8h);

            // ---- surface detail
            int kind = (int)(kindSeed.x + 0.5);
            if (_WfSurfOn > 0.5 && kind > 0 && kind < 17)
            {
                float4 A = _WfSurfA[kind], B = _WfSurfB[kind], C = _WfSurfC[kind];
                float dist = distance(p, _WorldSpaceCameraPos);
                half amount = (half)_WfSurfAmount * (1.0h - saturate(lying * 1.4h));
                // the bumps fade far off, where they could only shimmer, and soften when wet (water fills the pores)
                half nAmount = (half)A.z * amount * saturate((260.0h - (half)dist) / 160.0h) * (1.0h - 0.5h * (half)_WfWet * outdoor * up);
                float3 q = pOS * A.x;
                if (B.z > 0.5) q += kindSeed.y * float3(7.13, 3.71, 5.29);
                half3 nO = normalize(nOS);
                half2 code;
                half3 nDetail;
                WfTriplanar(kind, q, dpx * A.x, dpy * A.x, nO, nAmount, code, nDetail);
                half mulA = code.x / max((half)C.x, 0.05h);
                albedo *= lerp(1.0h, mulA, (half)A.y * amount);
                if (!partGloss && _KindGloss > 0.5 && B.x >= 0) smoothness = (half)B.x;
                smoothness = saturate(smoothness + (code.y - (half)C.y) * (half)A.w * amount);
                if (B.y > 0 && _KindGloss > 0.5) metallic = max(metallic, (half)B.y);
                if (nAmount > 0.001h) normalWS = normalize(TransformObjectToWorldNormal(nDetail));
                // tone that wanders over metres, so a big floor, yard or wall never shows its repeat (Ultra and High)
                if (C.z > 0 && _WfDetail > 1.5)
                {
                    half m = WfNoise(p.xz * 0.11 + p.y * 0.07).r * 0.6h + WfNoise(p.xz * 0.033 + 13.1).g * 0.4h;
                    albedo *= 1.0h + (m - 0.5h) * 0.18h * (half)C.z * amount;
                }
                // grime at the foot of walls and upright things: splash and dust, thickest at the ground
                if (B.w > 0)
                {
                    half upright = 1.0h - saturate(abs(geomN.y) * 1.5h);
                    half foot = (1.0h - smoothstep(0.02h, 0.85h, (half)p.y)) * upright;
                    half grime = saturate(foot * (half)B.w * amount * (0.75h + (mulA - 1.0h) * 1.5h));
                    albedo *= lerp(half3(1, 1, 1), half3(0.8h, 0.76h, 0.7h), grime);
                    smoothness *= 1.0h - 0.4h * grime;
                }
                // grass on the ground (not hedges or tree crowns): turf is never one green, but drier, yellower patches and
                // lusher, bluer ones over tens of metres and over a few, yellowing in a heatwave; and the site's own lawns
                // are mown in stripes, each a mower's width, light or dark as the blades lie towards the camera or away
                // (the finer shading only: _WF_FINE, see the lit pass)
            #if defined(_WF_FINE)
                if (kind == 12 && geomN.y > 0.85h && p.y < 0.6)
                {
                    half n1 = WfNoise(p.xz * 0.045 + 3.7).r, n2 = WfNoise(p.xz * 0.17 + 11.3).g;
                    half dry = saturate((n1 - 0.46h) * 2.6h + (n2 - 0.5h) * 0.9h + (half)_WfGrassDry);
                    half lush = saturate((0.44h - n1) * 2.6h + (0.5h - n2) * 0.5h) * (1.0h - (half)_WfGrassDry);
                    albedo *= lerp(half3(1, 1, 1), half3(1.22h, 1.07h, 0.62h), dry * 0.7h);
                    albedo *= lerp(half3(1, 1, 1), half3(0.78h, 0.88h, 0.82h), lush * 0.6h);
                    // the mown stripes: on the site's lawns and the landscaped belt round it (30 m), fading out beyond
                    float2 outBy = max(max(_WfSiteBox.xy - p.xz, p.xz - _WfSiteBox.zw), 0);
                    half mown = (half)saturate(1 - max(outBy.x, outBy.y) / 30);
                    if (mown > 0)
                    {
                        half band = frac(p.z * (1.0 / 3.2)) < 0.5 ? 1.0h : -1.0h;
                        half toCam = (half)saturate((_WorldSpaceCameraPos.z - p.z) * 0.05) * 2.0h - 1.0h;
                        albedo *= 1.0h + 0.08h * band * toCam * mown * (1.0h - dry * 0.5h);
                    }
                }
            #endif
                // shallow puddles where the ground dips, mirror-smooth and darker (the ground's own kinds)
                if (C.w > 0 && _WfWet > 0.01 && abs(_Weather) > 0.5)
                {
                    half flat = outdoor * up;
                    float pn = WfNoise(p.xz * 0.27).r * 0.65 + WfNoise(p.xz * 0.77 + 7.7).g * 0.35;
                    half pud = (half)(smoothstep(0.7, 0.76, pn + (C.w - 1) * 0.12) * saturate(_WfWet * 1.6 - 0.25)) * flat;
                    albedo *= 1.0h - 0.12h * pud;
                    smoothness = lerp(smoothness, 0.97h, pud);
                    metallic *= 1.0h - pud;
                    normalWS = normalize(lerp(normalWS, geomN, pud));
                    s.pool = pud;
                    // drying in patches after the shower (the ground's own wet is one even darkening: _Weather < 0): the high
                    // spots dry first, the dips and the puddles in them last, so for a while the yard is mottled dark and pale
                    // as real asphalt and concrete are (the finer shading only)
                #if defined(_WF_FINE)
                    if (_Weather < 0 && _WfWet < 0.995 && _WfSnow < 0.01)
                    {
                        half wl = (half)saturate((_WfWet - (1 - pn) * 0.75) * 4) * outdoor;
                        albedo *= (1.0h - 0.24h * wl) / (1.0h - 0.24h * (half)_WfWet * outdoor);
                        smoothness = saturate(smoothness + 0.36h * (wl - (half)_WfWet * outdoor));
                    }
                #endif
                }
            }

            // ---- open water (graphics round 7: the river and the harbour, _Water): no longer a flat pale blue but water as
            // it is seen from above, dark and clear, taking its light from the sky it reflects (the lit pass's Fresnel) and
            // the sun's glitter; three trains of waves of different lengths run downwind at their own speeds, rougher as the
            // wind rises (the site's wind: WorldWind), the shortest fading out where a pixel is too big to hold them; and the
            // rain's rings show on all of it (the puddles' share)
            if (_Water > 0.5)
            {
                float t = _WfWind.w;
                float2 wdir = _WfWind.xz;
                half rough = 0.35h + (half)_WfWind.y;
                half far = (half)saturate(1.0 - (length(dpx) + length(dpy)) * 2.0);
                half2 slope = 0;
                [unroll] for (int k = 0; k < 3; k++)
                {
                    float sc = k == 0 ? 0.09 : k == 1 ? 0.27 : 0.8;
                    float sp = k == 0 ? 1.6 : k == 1 ? 0.9 : 0.5;
                    half amp = k == 0 ? 0.55h : k == 1 ? 0.35h : 0.22h * far;
                    float2 uv = p.xz * sc + wdir * (t * sp * sc) + k * 17.3;
                    half h0 = WfNoise(uv).r, hx = WfNoise(uv + float2(0.3, 0)).r, hz = WfNoise(uv + float2(0, 0.3)).r;
                    slope += half2(hx - h0, hz - h0) * amp;
                }
                slope *= rough * 1.6h;
                normalWS = normalize(half3(-slope.x, 1.0h, -slope.y));
                // its own colour: the vertex blue taken down to deep water's, a little green in it
                albedo = s.tint * half3(0.13h, 0.17h, 0.16h);
                smoothness = 0.93h - 0.08h * rough;
                metallic = 0;
                s.pool = 1;
            }

            // ---- leaves (graphics round 7): a crown, a hedge or a shrub is a mass of leaves, not a smooth skin. Over it lie
            // broad clumps some 70 cm across, lighter and darker masses as the leaves bunch; and in them leaves in small
            // sprays of 15-20 cm, each a shade of its own and tipped its own way (so the light breaks up into flecks), with
            // the darker gaps between them where the light does not reach in, and a waxy glint on the leaves. Laid in the
            // part's own space, so they ride with its sway; the sprays fade out where a pixel would hold several (they could
            // only shimmer there), the clumps stay
            if (kind == 12 && p.y > 0.25)
            {
                half clump = WfNoise(pOS.xz * 1.4 + pOS.y * 1.1 + 3.1).r;
                albedo *= 0.86h + clump * 0.28h;
                half near = (half)saturate((0.12 - (length(dpx) + length(dpy)) * 0.5) * 12.0);
                if (near > 0.01h)
                {
                    float3 q = pOS * 5.5 + kindSeed.y * 13.1;
                    half2 a = WfNoise(q.xz + q.y * 0.71);
                    half2 b = WfNoise(q.zy * 1.13 + q.x * 0.53 + 7.3);
                    half spray = a.r * 0.55h + b.g * 0.45h;
                    half lit = smoothstep(0.26h, 0.44h, spray);
                    albedo *= lerp(1.0h, lerp(0.66h, 1.0h + (a.g - 0.5h) * 0.3h, lit), near);
                    normalWS = normalize(normalWS + half3(a.g - 0.5h, b.r - 0.5h, b.g - 0.5h) * (0.9h * near * lit));
                    smoothness = lerp(smoothness, max(smoothness, 0.4h * lit), near);
                }
            }

            // ---- the leaves turning in the wind (WorldWind): on the trees' crowns, the hedges and the shrubs, patches of
            // leaves tip this way and that as the breeze runs over them, so the light on a crown flickers and shimmers
            // downwind, more in a gust (the finer shading only: the sway itself is in WfWind, on every preset)
        #if defined(_WF_FINE)
            if (kind == 12 && p.y > 0.25 && _WfWind.y > 0.001)
            {
                float2 drift = _WfWind.xz * (_WfWind.w * 1.8);
                half2 w = WfNoise(p.xz * 1.9 + p.y * 1.3 - drift) - WfNoise(p.zx * 2.7 - p.y * 0.9 - drift * 1.4 + 5.3);
                normalWS = normalize(normalWS + half3(w.x, 0.0h, w.y) * (0.9h * (half)_WfWind.y));
            }
        #endif

            // ---- weather on the outdoor surfaces (WorldWeather): rain darkens them (flat ones most) and wets them glossy;
            // snow lies on whatever faces the sky, thinner on the paint at ground level so the lanes still show
            if (_Weather > 0 && (_WfWet > 0.001 || _WfSnow > 0.001))
            {
                // wet in full from a weather of 0.5 up; snow in full only at 1, a dusting below
                half k = outdoor * saturate((half)_Weather * 2.0h);
                half ks = outdoor * (_Weather > 0.99 ? 1.0h : (half)_Weather * 0.6h);
                // (the traffic's lanes dry first, and its ruts show the paint through the snow: WorldTracks)
                half wet = (half)_WfWet * k * (1.0h - track * 0.6h);
                albedo *= 1.0h - 0.22h * wet * lerp(0.45h, 1.0h, up);
                smoothness = lerp(smoothness, max(smoothness, lerp(0.5h, 0.8h, up)), wet);
                // thinner on the paint at ground level, so the lanes and bays keep their colour
                half lies = smoothstep(0.35h, 0.85h, geomN.y) * lerp(0.45h, 0.8h, saturate((half)p.y * 2.0h));
                half snow = (half)_WfSnow * ks * lies * (1.0h - track * 0.9h);
                albedo = lerp(albedo, half3(0.8h, 0.83h, 0.88h), snow);
                smoothness = lerp(smoothness, 0.22h, snow);
                metallic = lerp(metallic, 0.0h, snow);
                normalWS = normalize(lerp(normalWS, geomN, saturate(snow * 1.5h)));
            }
            // the ground's own tracks (graphics round 8: WorldTracks; the ground and the paving shade their own wet and snow,
            // _Weather < 0): in lying snow the wheels press it to wet grey slush in ruts and the people tread paths; on a wet
            // yard the traffic's lanes dry first, paler and duller than the wet ground either side
        #if defined(_WF_TRACKS)
            if (_Weather < 0 && track > 0.004h)
            {
                half sn = track * (half)saturate(_WfTrack.y * 1.5);
                albedo = lerp(albedo, half3(0.3h, 0.31h, 0.33h), sn * 0.8h);
                smoothness = lerp(smoothness, 0.5h, sn);
                half dried = track * (half)_WfTrack.z * (1.0h - sn);
                albedo *= 1.0h + 0.3h * dried;
                smoothness *= 1.0h - 0.55h * dried;
                s.trackSnow = sn;
            }
        #endif
            // rain ripples on the wet ground and roofs (not on snow still lying), on Ultra and High (_WfDetail 2): drops ring
            // on standing water, so the rings show in full only in the puddles; on wet ground and roofs, where a drop splashes
            // rather than rings, a fifth as much
            s.rings = 0;
            if (_WfRain > 0.01 && _WfDetail > 1.5 && abs(_Weather) > 0.5)
            {
                half k = (half)_WfRain * up * outdoor * (1.0h - saturate((half)_WfSnow)) * lerp(0.2h, 1.0h, s.pool);
                // (only where a pixel is small enough to hold a ring, some 3 cm across: from further off the rings would
                // only alias into a lattice of dots, and the wet sheen and the falling rain carry the shower)
                k *= (half)saturate((0.03 - (length(dpx) + length(dpy)) * 0.5) * 70);
                if (k > 0.01h) normalWS = WfRipples(p, normalWS, k, s.rings);
            }

            // geometric specular anti-aliasing (Kaplanyan and Tokuyoshi's, as HDRP's NormalFiltering has it): where the
            // normal turns within a pixel (fine detail far off, rain rings, ribs), the highlight widens to cover what the
            // pixel holds instead of glinting on and off from frame to frame as the camera moves
            // (the finer shading only: _WF_FINE)
        #if defined(_WF_FINE)
            {
                float3 dndx = ddx(normalWS), dndy = ddy(normalWS);
                float variance = 0.1 * (dot(dndx, dndx) + dot(dndy, dndy));
                float rough = (1 - smoothness) * (1 - smoothness);
                smoothness = (half)(1 - sqrt(sqrt(saturate(rough * rough + min(2 * variance, 0.04)))));
            }
        #endif

            s.albedo = albedo;
            s.smoothness = smoothness;
            s.metallic = metallic;
            s.normalWS = normalWS;
            return s;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION
            // the finer shading (GraphicsQuality: Balanced and up, not on integrated graphics, whose GPUs it slowed by some
            // 3 % even switched off at run time, its code alone costing them registers): the turf, the geometric specular
            // anti-aliasing, the multi-bounce occlusion, the air's haze, and the hall's roof reflections (its lamp-light
            // field is in the site's field since round 5, on every preset)
            #pragma multi_compile_fragment _ _WF_FINE
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            // the trees' leaf cards (graphics round 8: WorldLeaves): their cut-out sprays, each leaf's shade, the sun through them
            #pragma multi_compile_local _ _WF_LEAVES
            // the wheels' and people's tracks on the ground (graphics round 8: WorldTracks), only while snow lies or the yard is
            // wet: a variant of its own, so in fine weather no pixel pays for them (on Intel even a branch skipped costs)
            #pragma multi_compile_fragment _ _WF_TRACKS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // the hour's sky that glossy surfaces reflect (SkyReflection), and whether it is there yet
            TEXTURECUBE(_WfSkyCube);
            SAMPLER(sampler_WfSkyCube);
            float _WfSkyOn;
            // the hour's directional ambient light (Daylight) as spherical harmonics in the engine's own packing, and whether it is set
            float _WfAmbientOn;
            float4 _WfSHAr, _WfSHAg, _WfSHAb, _WfSHBr, _WfSHBg, _WfSHBb, _WfSHC;
            // the hour's grade after the tone map (Daylight): saturation, contrast, -, on; and its white balance
            float4 _WfGrade;
            float4 _WfGradeTint;
            // how strongly the parts built to glow shine (WorldNight): 0 by day, 2.5 at night
            float _WfGlow;
            // the ground haze (Daylight): strength, 1 / the height it halves over, where it starts from the camera, 1 / how far it thickens
            float4 _WfHaze;
            // the clouds' shadows (CloudShadows): their noise; x the noise value a cloud starts at, y how soft its edge is,
            // z how much of the sun a cloud takes (0: no clouds, the branch skipped), w 1 / the ground one tile covers (m);
            // the drift so far (tile units) and how much faster the detail goes; the sun's slant (sideways metres per metre
            // up, x and z) and the cloud base's height
            TEXTURE2D(_WfCloudTex);
            SAMPLER(sampler_WfCloudTex);
            float4 _WfCloud, _WfCloudMove, _WfCloudSun;
            // the far fog's sun side (Daylight): the light the air scatters towards the camera round the sun or the moon
            // (rgb, added to the fog's colour) and how tightly it gathers round it (w, a cosine power; 0 none); the way to it
            float4 _WfFogSun;
            float4 _WfToSun;
            // the air's own haze (Daylight): x how fast it thickens (1 / the metres over which it halves the view)
            float4 _WfAir;
            // the grade's white balance in the shade (Daylight; w 1 once set): at the golden hour the sunlit parts take the
            // warm balance and the shade, lit by the blue sky alone, keeps a cool one
            float4 _WfGradeShade;
            // the sky's occlusion over the site (WorldSkyOcclusion): a 3D texture over the site's box holding, for each
            // quarter round a point, the share of the sky its horizons hide; its strength (x, 0: off) and how much it takes
            // from the sky's reflections (z); the box (x0, z0 and 1 / its size) and its height (half a slice, 1 / its height)
            TEXTURE3D(_WfSkyOccTex);
            SAMPLER(sampler_WfSkyOccTex);
            float4 _WfSkyOcc, _WfSkyOccBox, _WfSkyOccY;
            // the hall lit as a building is (WorldHallLight): the ceiling map (R the lamps' lenses, G the rooflights'
            // openings, its mips the reflections' blur) over the building's box (x0, z0, 1 / its size); x on, y the
            // ceiling's height, z the roof's, w the ceiling map's texel (m); a rooflight panel's radiance from below (rgb)
            // and the daylight's share (w); the roof deck's own radiance (rgb) and the lamps' least share (w); the walls and
            // stock a level reflection meets (rgb) and the lamps' lens radiance over their light (w). The hall's light field
            // on the floor comes in the site's field (its B and A).
            TEXTURE2D(_WfCeilTex);
            SAMPLER(sampler_WfCeilTex);
            float4 _WfHall, _WfHallBox, _WfHallSky, _WfHallCeil, _WfHallWall;
            // the site's light and shade field (WorldSiteField), over the site's box (x0, z0 and 1 / its size): R how much
            // of the light from above whatever stands over the ground there hides (things that move, pallets, the foot of
            // walls and racks), G the yard lamps' light where they are not real lights (the square root of half its share),
            // B and A the hall's lamp light and daylight on the floor (each over the hall's mean, halved); x on, y the share
            // of the sun it takes as well (1 without a shadow map: Low), z the yard's lamps lit through it, w the hall
            // floor's height; the yard lamps' light at a pool's middle (rgb, times 2 for G's coding)
            TEXTURE2D(_WfFieldTex);
            SAMPLER(sampler_WfFieldTex);
            float4 _WfField, _WfFieldBox, _WfFieldLamp;
            // the roof's underside as a whole (its mean radiance: Balanced and Low reflect it in place of the map)
            float4 _WfHallAvg;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                // the part's surface kind and seed (GeoBuilder); (0, 0) on meshes made without one: no detail
                float2 kindSeed : TEXCOORD0;
            #if defined(_WF_LEAVES)
                // a leaf card's place in the leaves' atlas (WorldLeaves)
                float2 leafUV : TEXCOORD1;
            #endif
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : COLOR;
                half fog : TEXCOORD2;
                float3 positionOS : TEXCOORD3;
                half3 normalOS : TEXCOORD4;
                float2 kindSeed : TEXCOORD5;
            #if defined(_WF_LEAVES)
                float2 leafUV : TEXCOORD6;
            #endif
            };

            // The original's tone mapping (three's NeutralToneMapping, Khronos PBR Neutral): colours pass through all but
            // unchanged up to a bright grey and only the brightest are rolled off, so the palette shows as chosen and the
            // sunlit whites keep their shape. Done here, before any glow, so everything lit stays at or under 1.0 and the
            // bloom (PostStack) catches only what glows.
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

            // The hour's grade (Daylight's keys, flattened by cloud and fog): saturation about the colour's luminance, an
            // S-curve of contrast about a mid grey (on the square root, close to how the eye sees it, keeping black and white
            // where they are) and a white balance at the brightness of white. Gentle: noon nearly neutral with a touch more
            // contrast and colour, the golden hour warm, the blue hour cool. `sunlit` is the share of the light here that comes
            // straight from the sun: at the golden hour that share takes the warm balance and the rest (the shade, lit by the
            // sky) the shade's cooler one, so shadows read blue against the warm light as a camera sees them, not sepia.
            // Never past 1.0.
            half3 WfGrade(half3 c, half sunlit)
            {
                half l = dot(c, half3(0.2126h, 0.7152h, 0.0722h));
                c = saturate(l + (c - l) * (half)_WfGrade.x);
                half3 s = sqrt(c);
                s += (half)_WfGrade.y * s * (1.0h - s) * (2.0h * s - 1.0h);
                half3 tint = (half3)_WfGradeTint.rgb;
                if (_WfGradeShade.w > 0) tint = lerp((half3)_WfGradeShade.rgb, tint, sunlit);
                return saturate(s * s * tint);
            }

            // How much of the sun reaches p past the clouds (1 in the clear): the cloud noise where the line from p towards
            // the sun meets the cloud base, its large shapes and finer detail drifting a little faster (so the clouds change
            // shape as they go), against the threshold that gives the sky's cover, with a soft edge.
            half WfCloudShadow(float3 p)
            {
                float2 q = (p.xz + _WfCloudSun.xy * max(_WfCloudSun.z - p.y, 0)) * _WfCloud.w;
                half a = SAMPLE_TEXTURE2D(_WfCloudTex, sampler_WfCloudTex, q + _WfCloudMove.xy).r;
                half b = SAMPLE_TEXTURE2D(_WfCloudTex, sampler_WfCloudTex, q * 2.7 + 0.37 + _WfCloudMove.xy * _WfCloudMove.z).r;
                half n = a * 0.72h + b * 0.28h;
                half cloud = smoothstep((half)(_WfCloud.x - _WfCloud.y), (half)(_WfCloud.x + _WfCloud.y), n);
                return 1.0h - (half)_WfCloud.z * cloud;
            }

            // How much of a point the far fog leaves to be seen (1: none of the fog's colour), as URP's MixFogColor works it
            // out (with no fog keyword on, or fog off, all of it).
            half WfFogSeen(half fogFactor)
            {
                bool any = false;
            #if defined(FOG_LINEAR_KEYWORD_DECLARED)
                if (FOG_LINEAR) any = true;
            #endif
            #if defined(FOG_EXP_KEYWORD_DECLARED)
                if (FOG_EXP) any = true;
            #endif
            #if defined(FOG_EXP2_KEYWORD_DECLARED)
                if (FOG_EXP2) any = true;
            #endif
                return any && IsFogEnabled() ? ComputeFogIntensity(fogFactor) : 1.0h;
            }

            // The far fog's colour seen from the camera towards p: the horizon's, brighter and warmer towards the sun, where
            // the air scatters its light forwards (most at a low sun, as at the golden hour, and in fog).
            half3 WfFogColour(float3 p)
            {
                half3 fog = unity_FogColor.rgb;
                if (_WfFogSun.w > 0)
                    fog = saturate(fog + (half3)_WfFogSun.rgb * (half)pow(saturate(dot(normalize(p - _WorldSpaceCameraPos), _WfToSun.xyz)), _WfFogSun.w));
                return fog;
            }

            // The hour's ambient light on a surface facing n (Daylight.SetAmbient): the even grey, the cool sky above, the
            // ground's bounce below and the warm lobe from the sun's side.
            half3 WfAmbient(half3 n)
            {
                half3 a = SHEvalLinearL0L1(n, _WfSHAr, _WfSHAg, _WfSHAb) + SHEvalLinearL2(n, _WfSHBr, _WfSHBg, _WfSHBb, _WfSHC);
                return max(half3(0, 0, 0), a);
            }

            // How much of the sky's light reaches p (1 in the open). The volume holds, for each quarter round a point (towards
            // +x, +z, -x and -z), how much of the sky its horizons hide: a floor or a roof counts all four, a wall or a
            // pallet's side only the quarter it faces (not the object behind it), looked up a little out along its normal.
            // Nothing beyond the site's box.
            half WfSkyOcclusion(float3 p, half3 n)
            {
                float3 q = p + (float3)n * 0.4;
                float3 uvw = float3((q.x - _WfSkyOccBox.x) * _WfSkyOccBox.z, (q.z - _WfSkyOccBox.y) * _WfSkyOccBox.w, (q.y + _WfSkyOccY.x) * _WfSkyOccY.y);
                half4 o = (half4)SAMPLE_TEXTURE3D_LOD(_WfSkyOccTex, sampler_WfSkyOccTex, uvw, 0);
                half4 w = saturate(half4(n.x, n.z, -n.x, -n.z));
                half side = dot(o, w) / max(dot(w, half4(1, 1, 1, 1)), 1e-3h);
                half hidden = lerp(side, dot(o, half4(0.25h, 0.25h, 0.25h, 0.25h)), abs(n.y));
                float2 edge = saturate(min(uvw.xy, 1 - uvw.xy) * 25);
                return 1.0h - hidden * (half)(edge.x * edge.y * _WfSkyOcc.x);
            }

            // Light that bounces more than once in a corner (Jimenez et al.'s fit to ray-traced references, from their
            // ground-truth ambient occlusion): the screen-space occlusion `ao` as it is for a dark
            // surface, but lighter and tinted with the surface's own colour for a pale or coloured one, so a white wall's
            // corner or the floor under a yellow pallet is not the flat grey a single bounce gives.
            half3 WfMultiBounce(half ao, half3 albedo)
            {
                half3 a = 2.0404h * albedo - 0.3324h;
                half3 b = -4.7951h * albedo + 0.6417h;
                half3 c = 2.7552h * albedo + 0.6903h;
                return max((half3)ao, ((ao * a + b) * ao + c) * ao);
            }

            // Where a point of the plan falls in the hall's maps (0..1 over the building's box).
            float2 WfHallUV(float2 xz)
            {
                return (xz - _WfHallBox.xy) * _WfHallBox.zw;
            }

            // How much of the sun reaches p inside the hall: the line from p towards the sun followed up to the roof. Through
            // a rooflight the sun gets in (its edge a little soft, as the glass and the sun's own size make it); anywhere else
            // on the roof, the roof's shade; out of the building's box below the roof, a wall's. A texture read, so it works
            // on every preset, Low's too (no shadow map), and the cutaway lifting the roof changes nothing inside.
            half WfHallSun(float3 p, float3 toSun)
            {
                if (toSun.y < 0.02) return 0.0h;
                float2 uv = WfHallUV(p.xz + toSun.xz * ((_WfHall.z - p.y) / toSun.y));
                if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1) return 0.0h;
                return (half)SAMPLE_TEXTURE2D_LOD(_WfCeilTex, sampler_WfCeilTex, uv, 1).g;
            }

            // What a glossy surface inside the hall reflects along r: the roof's dark underside with the lamps as bright
            // points and the rooflights as pale strips where r meets the ceiling, read from the ceiling map's mip as blurred
            // as the surface is rough (the reflection's footprint on the ceiling: about the distance times the roughness);
            // where r runs level, or leaves the hall's box, the pale walls and the stock lit by the lamps.
            half3 WfHallReflection(float3 p, half3 r, half perceptualRoughness)
            {
                half3 wall = (half3)_WfHallWall.rgb;
                if (r.y < 0.05h) return wall;
                float t = (_WfHall.y - p.y) / r.y;
                if (t <= 0) return wall;
                float2 uv = WfHallUV(p.xz + r.xz * t);
                half a = perceptualRoughness * perceptualRoughness;
                float mip = log2(max(t * a, 1e-3) / _WfHall.w);
                half2 c = (half2)SAMPLE_TEXTURE2D_LOD(_WfCeilTex, sampler_WfCeilTex, uv, max(mip, 0)).rg;
                half3 ceil = (half3)_WfHallCeil.rgb + c.r * (half3)_WfIndoor.rgb * (half)_WfHallWall.w + c.g * (half3)_WfHallSky.rgb;
                half inside = (half)(step(0, uv.x) * step(uv.x, 1) * step(0, uv.y) * step(uv.y, 1));
                return lerp(wall, ceil, inside * saturate((r.y - 0.05h) * 5.0h));
            }

            // The ground haze (Daylight): thickest low over the ground and away from the camera, halving every few metres up.
            half WfHaze(float3 p)
            {
                float dist = distance(p, _WorldSpaceCameraPos);
                return (half)(_WfHaze.x * exp2(-max(p.y, 0) * _WfHaze.y) * saturate((dist - _WfHaze.z) * _WfHaze.w));
            }

            // URP's UniversalFragmentPBR (Lighting.hlsl) step for step, the clear coat and the debug views left out, with the
            // environment's reflection taken from the game's own sky (SkyReflection) once it is there: under Forward+ the
            // engine's default reflection reaches a shader that does not blend probes only through the per-draw
            // unity_SpecCube0, which does not follow the hour, so the shader reads the game's cubemap itself. Where URP's
            // screen-space reflections found what the surface sees (Ultra and High), that wins over the sky, as URP blends it.
            //
            // `sunlit` comes back as the share of the light that came straight from the sun or the moon (for the grade);
            // `skyOcc` (WfSkyOcclusion) takes the sky's reflection down where little of the sky is seen. Inside the hall
            // (`hall`) the sun comes in only through the rooflights and glossy surfaces reflect the roof's underside.
            // `shade` is what stands over the ground here (the site's field: under a lorry, a forklift, a person): it takes
            // the reflections and the lamps' light, and the sun's only where there is no shadow map (Low).
            half3 WfLit(InputData inputData, SurfaceData surfaceData, half skyOcc, half shade, bool hall, out half sunlit)
            {
                BRDFData brdfData;
                InitializeBRDFData(surfaceData, brdfData);
                half4 shadowMask = CalculateShadowMask(inputData);
                AmbientOcclusionFactor aoFactor = CreateAmbientOcclusionFactor(inputData, surfaceData);
                Light mainLight = GetMainLight(inputData, shadowMask, aoFactor);
                // a cloud passing over takes the sun's light (the sky's stays, as under a real cloud)
                if (_WfCloud.z > 0) mainLight.shadowAttenuation *= WfCloudShadow(inputData.positionWS);
                // inside, the roof and the walls keep the sun out but for the rooflights (after dark the moon not at all: what it
                // would give through them is lost beside the lamps, and the read is saved: _WfHallSky.w's sign)
                if (hall) mainLight.shadowAttenuation *= _WfHallSky.w > 0 ? WfHallSun(inputData.positionWS, mainLight.direction) : 0.0h;
                // without a shadow map, the field's shade under things stands in for their shadow (as the decals did)
                mainLight.shadowAttenuation *= lerp(1.0h, shade, (half)_WfField.y);

                half3 reflectVector = reflect(-inputData.viewDirectionWS, inputData.normalWS);
                half NoV = saturate(dot(inputData.normalWS, inputData.viewDirectionWS));
                half fresnelTerm = Pow4(1.0h - NoV);
                half3 indirectSpecular;
                if (hall)
                    // (Ultra and High with the finer shading; elsewhere the roof's mean, cheaper than the sky's cubemap was)
                #if defined(_WF_FINE)
                    indirectSpecular = _WfDetail > 1.5 ? WfHallReflection(inputData.positionWS, reflectVector, brdfData.perceptualRoughness) : (half3)_WfHallAvg.rgb;
                #else
                    indirectSpecular = (half3)_WfHallAvg.rgb;
                #endif
                else if (_WfSkyOn > 0.5)
                    indirectSpecular = SAMPLE_TEXTURECUBE_LOD(_WfSkyCube, sampler_WfSkyCube, reflectVector, PerceptualRoughnessToMipmapLevel(brdfData.perceptualRoughness)).rgb;
                else
                    indirectSpecular = GlossyEnvironmentReflection(reflectVector, inputData.positionWS, brdfData.perceptualRoughness, 1.0h, inputData.normalizedScreenSpaceUV);
                // the sky (or the roof) reflected less where racks, walls or a shelf hide it, or a lorry stands over it (what
                // the screen-space reflections find stays)
                indirectSpecular *= lerp(1.0h, skyOcc, (half)_WfSkyOcc.z) * shade;
                half4 ssr = GetScreenSpaceReflection(inputData.normalizedScreenSpaceUV, inputData.positionWS, brdfData.perceptualRoughness);
                indirectSpecular = lerp(indirectSpecular, ssr.rgb, ssr.a);
                // (the screen-space occlusion's corners with the light they bounce: only where it runs, and not on integrated graphics)
            #if defined(_SCREEN_SPACE_OCCLUSION) && defined(_WF_FINE)
                half3 color = EnvironmentBRDF(brdfData, inputData.bakedGI, indirectSpecular, fresnelTerm) * WfMultiBounce(aoFactor.indirectAmbientOcclusion, surfaceData.albedo);
            #else
                half3 color = EnvironmentBRDF(brdfData, inputData.bakedGI, indirectSpecular, fresnelTerm) * aoFactor.indirectAmbientOcclusion;
            #endif
                half3 sun = LightingPhysicallyBased(brdfData, mainLight, inputData.normalWS, inputData.viewDirectionWS);
                color += sun;

            #if defined(_ADDITIONAL_LIGHTS)
                // (the lamps are shadowless real lights, high over what they light: the shade under a lorry or a forklift
                // stands in for the shadow each casts straight down)
                uint pixelLightCount = GetAdditionalLightsCount();
            #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
                    Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
                    color += LightingPhysicallyBased(brdfData, light, inputData.normalWS, inputData.viewDirectionWS) * shade;
                }
            #endif
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor);
                    color += LightingPhysicallyBased(brdfData, light, inputData.normalWS, inputData.viewDirectionWS) * shade;
                LIGHT_LOOP_END
            #endif
                // (only while the grade splits its white balance: the warm hours)
                sunlit = 1;
                if (_WfGradeShade.w > 0)
                    sunlit = saturate(dot(sun, half3(0.2126h, 0.7152h, 0.0722h)) / max(dot(color, half3(0.2126h, 0.7152h, 0.0722h)), 1e-4h));
                return color;
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                // (the wind's sway on foliage: WfPositionInputs; a leaf card's own flutter too)
            #if defined(_WF_LEAVES)
                VertexPositionInputs p = WfLeafPositionInputs(v.positionOS.xyz, v.kindSeed, v.leafUV);
                o.leafUV = v.leafUV;
            #else
                VertexPositionInputs p = WfPositionInputs(v.positionOS.xyz, v.kindSeed.x);
            #endif
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                o.fog = ComputeFogFactor(p.positionCS.z);
                o.positionOS = v.positionOS.xyz;
                o.normalOS = v.normalOS;
                o.kindSeed = v.kindSeed;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
            #if defined(_WF_LEAVES)
                half4 leaf = WfLeafCut(i.leafUV);
            #endif
                float3 p = i.positionWS;
                WfSurfaceOut s = WfSurface(p, i.positionOS, normalize(i.normalWS), i.normalOS, i.color, i.kindSeed);
            #if defined(_WF_LEAVES)
                // each leaf its own shade (darker at its stalk and under the others), and tipped its own way, so the light
                // on a crown breaks up leaf by leaf
                s.albedo *= 0.45h + leaf.r * 0.75h;
                s.normalWS = normalize(s.normalWS + half3(leaf.g - 0.5h, 0.0h, leaf.b - 0.5h) * 1.2h);
            #endif

                InputData input = (InputData)0;
                input.positionWS = p;
                input.positionCS = i.positionCS;
                input.normalWS = s.normalWS;
                input.viewDirectionWS = GetWorldSpaceNormalizeViewDir(p);
                input.shadowCoord = TransformWorldToShadowCoord(p);
                input.fogCoord = i.fog;
                if (_WfAmbientOn > 0.5) input.bakedGI = WfAmbient(s.normalWS);
                else input.bakedGI = SampleSH(s.normalWS);
                // the sky's light, less where the racks, walls, trailers or a shelf overhead hide the sky (WorldSkyOcclusion)
                half skyOcc = _WfSkyOcc.x > 0 ? WfSkyOcclusion(p, normalize(i.normalWS)) : 1.0h;
                input.bakedGI *= skyOcc;
                // the site's light and shade field (WorldSiteField), one read: the shade of whatever stands over the ground
                // here (under a lorry, a forklift, a person, a pallet on the floor; at the foot of a wall or a rack), up to
                // 60 cm over the ground or the hall's floor and most on what faces up; the yard's lamplight after dark where
                // the lamps are not real lights; and the hall's light field (B, A). Without it: no shade, the hall's mean.
                half4 fld = half4(0, 0, 0.5h, 0.5h);
                half shade = 1.0h;
                half ny = s.normalWS.y;
                if (_WfField.x > 0)
                {
                    fld = (half4)SAMPLE_TEXTURE2D_LOD(_WfFieldTex, sampler_WfFieldTex, (p.xz - _WfFieldBox.xy) * _WfFieldBox.zw, 0);
                    half low = saturate(1.0h - (half)(p.y - _WfField.w * s.wfIn) * 1.65h);
                    shade = 1.0h - fld.r * low * (ny >= 0 ? lerp(0.35h, 1.0h, ny) : 1.0h);
                    // the yard's lamps from above, as the real ones light the ground on Ultra and High (not inside the hall)
                    if (_WfField.z > 0) input.bakedGI += (half3)_WfFieldLamp.rgb * (fld.g * fld.g * (0.55h + 0.45h * ny) * (1.0h - s.wfIn));
                }
                // inside the hall (WorldHallLight): the sky's light only through the rooflights, and the high-bay lamps' from
                // above (tops lit most, sides less, undersides by the floor's bounce; brightest under the lamps, less in the
                // aisles' depths and under the shelves), day and night
                bool hall = _WfHall.x > 0 && s.wfIn > 0.5h;
                if (hall)
                {
                    half2 field = fld.ba * 2.0h;
                    half facing = 0.55h + (ny >= 0 ? 0.45h : 0.4h) * ny;
                    half lamps = (half)_WfHallCeil.w + (1.0h - (half)_WfHallCeil.w) * field.r;
                    input.bakedGI = input.bakedGI * ((half)abs(_WfHallSky.w) * field.g) + (half3)_WfIndoor.rgb * (facing * lamps * lerp(1.0h, skyOcc, 0.6h));
                }
                // what stands over the ground takes the light from above: the sky's, the lamps', the hall's
                input.bakedGI *= shade;
                input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                input.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = s.albedo;
                // (the opacity of a see-through material; opaque ones blend One Zero and leave it unused)
                surface.alpha = _BaseColor.a;
                surface.metallic = s.metallic;
                surface.smoothness = s.smoothness;
                surface.occlusion = 1;
                surface.specular = half3(0, 0, 0);
                surface.normalTS = half3(0, 0, 1);

                half sunlit;
                half3 c = WfLit(input, surface, skyOcc, shade, hall, sunlit);
            #if defined(_WF_LEAVES)
                // the sun through the leaves: a crown seen towards the light glows green where the sun comes through it, and
                // the leaves on its far side pass a little light (thin leaves transmit what they do not reflect)
                {
                    Light sun = GetMainLight(input.shadowCoord);
                    half back = saturate(dot(-input.viewDirectionWS, sun.direction));
                    half through = back * back * back * 0.5h + saturate(-dot(s.normalWS, sun.direction)) * 0.12h;
                    c += s.albedo * sun.color * (sun.shadowAttenuation * through * shade);
                }
            #endif
                // snow's own brightness on the ground; the ripples' crests catching a little of the sky's light
                c += _Lift * (1.0h - s.trackSnow * 0.9h) + input.bakedGI * (s.rings * 0.12h);
                // (before the hall's maps are made: the high-bay lamps' light as an even light inside the building)
                if (!hall) c += surface.albedo * _WfIndoor.rgb * (s.wfIn * lerp(1.0h, skyOcc, 0.5h));
                c = PbrNeutral(c);
                if (_WfGrade.w > 0) c = WfGrade(c, sunlit);
                // what glows after dark goes on after the tone map, so only it passes 1.0 and the bloom catches only it:
                // the material's warm glow (lit windows, screens) and each part's own in its own colour
                c += _GlowColor.rgb * _Emission + s.tint * (s.glow * (half)_WfGlow);
                // the far fog and the ground haze, worked out only where there is some (by day the fog starts some 300 m out)
                half seen = WfFogSeen(input.fogCoord);
                // and the air itself between here and the camera (aerial perspective): a few per cent of the horizon's light
                // over a couple of hundred metres in fine weather, more in rain, snow and a heatwave's haze, so the far side
                // of the site sits back a little paler, as it does from a drone
                // (the horizon's plain colour, so the far fog's sun-side work still runs only where there is fog)
            #if defined(_WF_FINE)
                if (_WfAir.x > 0) c = lerp((half3)unity_FogColor.rgb, c, (half)exp2(-distance(p, _WorldSpaceCameraPos) * _WfAir.x));
            #endif
                half haze = _WfHaze.x > 0 ? WfHaze(p) : 0.0h;
                if (seen < 0.999h || haze > 0.001h)
                {
                    half3 fog = WfFogColour(p);
                    c = lerp(lerp(fog, c, seen), fog, haze);
                }
                return half4(c, surface.alpha);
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
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            // (the leaf cards' shadows are cut out as the cards are: dappled)
            #pragma multi_compile_local _ _WF_LEAVES
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 kindSeed : TEXCOORD0;
            #if defined(_WF_LEAVES)
                float2 leafUV : TEXCOORD1;
            #endif
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
            #if defined(_WF_LEAVES)
                float2 leafUV : TEXCOORD0;
            #endif
            };

            ShadowVaryings vert(Attributes v)
            {
                ShadowVaryings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                // the foliage's shadow sways with it (WfWind), a leaf card's flutters with it
                positionWS += WfWind(positionWS, v.kindSeed.x);
            #if defined(_WF_LEAVES)
                positionWS += WfFlutter(positionWS, v.kindSeed, v.leafUV);
                o.leafUV = v.leafUV;
            #endif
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
                o.positionCS = positionCS;
                return o;
            }

            half4 frag(ShadowVaryings i) : SV_Target
            {
            #if defined(_WF_LEAVES)
                WfLeafCut(i.leafUV);
            #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ _WF_LEAVES

            // (the lit pass's own transform, step for step: with depth priming the lit pass draws only where its depth
            // equals this one's)
        #if defined(_WF_LEAVES)
            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 leafUV : TEXCOORD0;
            };
            DepthVaryings vert(float4 positionOS : POSITION, float2 kindSeed : TEXCOORD0, float2 leafUV : TEXCOORD1)
            {
                DepthVaryings o;
                o.positionCS = WfLeafPositionInputs(positionOS.xyz, kindSeed, leafUV).positionCS;
                o.leafUV = leafUV;
                return o;
            }
            half frag(DepthVaryings i) : SV_Target
            {
                WfLeafCut(i.leafUV);
                return 0;
            }
        #else
            float4 vert(float4 positionOS : POSITION, float2 kindSeed : TEXCOORD0) : SV_POSITION { return WfPositionInputs(positionOS.xyz, kindSeed.x).positionCS; }
            half frag() : SV_Target { return 0; }
        #endif
            ENDHLSL
        }

        // The normals (for the ambient occlusion) and, while URP's screen-space reflections run (Ultra and High:
        // _WRITE_SMOOTHNESS), the smoothness in alpha. With the reflections on, the normal is the lit pass's own (surface
        // detail, puddles, rain rings) and the smoothness takes the same wet and snow; without them the plain geometric
        // normal is enough for the occlusion and costs nothing more.
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _WRITE_SMOOTHNESS
            #pragma multi_compile_local _ _WF_LEAVES

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 kindSeed : TEXCOORD0;
            #if defined(_WF_LEAVES)
                float2 leafUV : TEXCOORD1;
            #endif
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
            #if defined(_WRITE_SMOOTHNESS)
                float3 positionWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                half3 normalOS : TEXCOORD3;
                half4 color : COLOR;
                float2 kindSeed : TEXCOORD4;
            #endif
            #if defined(_WF_LEAVES)
                float2 leafUV : TEXCOORD5;
            #endif
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                // (the lit pass's own transform: the depth this pass writes is the one the lit pass then draws to, with depth
                // priming on: GraphicsQuality's Preset.msaa)
            #if defined(_WF_LEAVES)
                VertexPositionInputs p = WfLeafPositionInputs(v.positionOS.xyz, v.kindSeed, v.leafUV);
                o.leafUV = v.leafUV;
            #else
                VertexPositionInputs p = WfPositionInputs(v.positionOS.xyz, v.kindSeed.x);
            #endif
                o.positionCS = p.positionCS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
            #if defined(_WRITE_SMOOTHNESS)
                o.positionWS = p.positionWS;
                o.positionOS = v.positionOS.xyz;
                o.normalOS = v.normalOS;
                o.color = v.color;
                o.kindSeed = v.kindSeed;
            #endif
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
            #if defined(_WF_LEAVES)
                WfLeafCut(i.leafUV);
            #endif
            #if defined(_WRITE_SMOOTHNESS)
                WfSurfaceOut s = WfSurface(i.positionWS, i.positionOS, normalize(i.normalWS), i.normalOS, i.color, i.kindSeed);
                return half4(NormalizeNormalPerPixel(s.normalWS), s.smoothness);
            #else
                return half4(NormalizeNormalPerPixel(i.normalWS), 0);
            #endif
            }
            ENDHLSL
        }

        // Each moving object's own motion since the last frame, for the temporal upscalers (DLSS, FSR 2, STP:
        // UpscalerChoice): without it they see only the camera's motion, and a truck, forklift or person moving across
        // the yard leaves a smear behind it. URP draws it for opaque things that moved (a renderer whose transform
        // changed, or a skinned mesh, whose last frame's vertices come in TEXCOORD4); everything still gets the camera's
        // motion from the depth. The shader moves no vertex of its own, so URP's object pass fits it as it is.
        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode" = "MotionVectors" }
            ColorMask RG

            HLSLPROGRAM
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ObjectMotionVectors.hlsl"
            ENDHLSL
        }
    }
}
