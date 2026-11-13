// What falls through the air over the site (graphics round 8: WorldPrecip), worked out on the GPU from each particle's
// number and the clock, with nothing kept from frame to frame: so tens of thousands cost no more on the CPU than one.
// Each particle is a quad facing the camera, made from the vertex's number (four corners a particle; the mesh holds no
// positions). One shader, four kinds (_Kind):
//   0 rain: streaks as long as a drop falls while the eye takes it in, slanted by the wind, soft across and fading at the
//     ends, a pixel wide at the least (thinner ones are fainter instead, so they never flicker);
//   1 splashes: where the rain lands, a crown of droplets springs up and spreads in a few hundredths of a second, on the
//     ground and on the roof (seen close in; they fade out further off, where they would only twinkle);
//   2 snow: soft flakes of different sizes drifting down, each swaying and turning on a path of its own, carried downwind;
//   3 leaves: in autumn, and now and then in a gust, leaves come off the trees and spin down, fluttering and sliding,
//     carried downwind, in the trees' own colours of the moment.
// They fall in a box round the look-at point anchored in the world (a drop stays where it is as the view pans), as wide as
// the view and some 30 m deep; none falls inside the building (rain and snow stop on its roof). Lit as the world is
// (VertexLit, Puff): the hour's sky and ground light, the sun's or moon's (rain and snow brighter looking towards it), the
// yard's lamps after dark (a shower shows in a lamp's light as a real one does), then the same tone map, grade and fog.
// Premultiplied alpha, no depth write.
Shader "WareFlow/Precip"
{
    Properties
    {
        _Kind ("Kind (0 rain, 1 splashes, 2 snow, 3 leaves)", Float) = 0
        _Amount ("How much is falling (0..1)", Float) = 1
        _Count ("Particles drawn", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Precip"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // the kind, how much of it is falling (0..1) and how many of the mesh's particles are drawn (WorldPrecip: each
            // kind its own material)
            CBUFFER_START(UnityPerMaterial)
                float _Kind;
                float _Amount;
                float _Count;
            CBUFFER_END

            // the box (WorldPrecip): x, z its middle, w its side (m), h its depth; the clock (s, held while the game is paused)
            // and the wind's push (m/s, y and z: x and z of the plan); the building (x0, z0, x1, z1) and its roof's height; a
            // pixel's size at a metre from the camera
            float4 _WfPrecipBox, _WfPrecipMove, _WfPrecipRoof;
            float _WfPrecipRoofY, _WfPrecipPixel;
            // the trees the leaves come off (xyz the crown's middle, w its reach) and their colours now (rgb), how many
            float4 _WfPrecipTrees[128];
            float4 _WfPrecipTreeCol[128];
            float _WfPrecipTreeCount;

            // the hour's light (Daylight), the grade, the haze, the night's glow and the yard lamps' light (WorldSiteField), as
            // VertexLit and Puff have them
            float _WfAmbientOn;
            float4 _WfSHAr, _WfSHAg, _WfSHAb, _WfSHBr, _WfSHBg, _WfSHBb, _WfSHC;
            float4 _WfGrade, _WfGradeTint;
            float4 _WfHaze;
            float _WfGlow;
            TEXTURE2D(_WfFieldTex);
            SAMPLER(sampler_WfFieldTex);
            float4 _WfField, _WfFieldBox, _WfFieldLamp;

            struct Attributes
            {
                float4 positionOS : POSITION;
                uint id : SV_VertexID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                // xy the corner (-1..1), z how opaque, w the particle's seed
                float4 uv : TEXCOORD1;
                // the light on it (rgb, before the tone map) and the fog
                half4 light : TEXCOORD2;
                half3 tint : TEXCOORD3;
            };

            // A fixed hash of a particle's number (0..1 each), as VertexLit's WfHash (Dave Hoskins)
            float4 Hash4(float n)
            {
                float4 p4 = frac(float4(n, n, n, n) * float4(0.1031, 0.1030, 0.0973, 0.1099));
                p4 += dot(p4, p4.wzxy + 33.33);
                return frac((p4.xxyz + p4.yzzw) * p4.zywx);
            }

            // A coordinate of the plan wrapped into the box round its middle `c` (side `w`): the particle's own place in
            // the world, so it stays put as the box moves with the view.
            float Wrap(float x, float c, float w)
            {
                return c + (frac((x - c) / w + 0.5) - 0.5) * w;
            }

            bool UnderRoof(float3 p)
            {
                return p.x > _WfPrecipRoof.x && p.x < _WfPrecipRoof.z && p.z > _WfPrecipRoof.y && p.z < _WfPrecipRoof.w && p.y < _WfPrecipRoofY;
            }

            half3 Ambient(half3 n)
            {
                if (_WfAmbientOn > 0.5)
                    return max(half3(0, 0, 0), SHEvalLinearL0L1(n, _WfSHAr, _WfSHAg, _WfSHAb) + SHEvalLinearL2(n, _WfSHBr, _WfSHBg, _WfSHBb, _WfSHC));
                return SampleSH(n);
            }

            // The light falling on a particle at p: the sky's from above and all round, the ground's from below, the sun's or
            // the moon's (more looking towards it, as rain and snow scatter it forwards), and the yard's lamps after dark.
            half3 LightAt(float3 p, half forwardGain)
            {
                half3 amb = Ambient(half3(0, 1, 0)) * 0.55h + Ambient(half3(0, -1, 0)) * 0.2h + Ambient(half3(0.6h, 0.2h, 0.6h)) * 0.25h;
                Light sun = GetMainLight();
                half3 toCam = (half3)normalize(_WorldSpaceCameraPos - p);
                half forward = saturate(dot(-toCam, (half3)sun.direction));
                half phase = 0.35h + forwardGain * forward * forward * forward * forward;
                half3 l = amb + sun.color * (phase * saturate(sun.direction.y * 3.0h + 0.2h));
                // the yard's lamps light what falls near them after dark (the field's G: their light's square root, halved)
                if (_WfField.x > 0)
                {
                    float2 uv = (p.xz - _WfFieldBox.xy) * _WfFieldBox.zw;
                    if (uv.x > 0 && uv.y > 0 && uv.x < 1 && uv.y < 1)
                    {
                        half g = (half)SAMPLE_TEXTURE2D_LOD(_WfFieldTex, sampler_WfFieldTex, uv, 0).g;
                        // (brighter high up near a lamp's head, where a pool on the ground is only its foot)
                        l += (half3)_WfFieldLamp.rgb * (g * g * 2.0h * (1.0h + saturate((half)p.y * 0.12h)));
                    }
                }
                // and a little of the night's glow everywhere (windows, signs, the hall through its doors)
                l += half3(1.0h, 0.9h, 0.78h) * (0.04h * saturate((half)_WfGlow * 0.4h));
                return l;
            }

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                uint n = v.id >> 2;
                uint k = v.id & 3;
                float2 corner = float2((k == 1 || k == 2) ? 1 : -1, (k >= 2) ? 1 : -1);
                o.uv.xy = corner;
                // past the count asked for: nothing (a degenerate quad behind the camera)
                if ((float)n >= _Count)
                {
                    o.positionCS = float4(0, 0, -2, 1);
                    return o;
                }
                float4 h = Hash4((float)n + _Kind * 7919.0);
                float4 h2 = Hash4((float)n * 1.37 + 311.7 + _Kind * 104.3);
                float t = _WfPrecipMove.x;
                float2 wind = _WfPrecipMove.yz;
                float w = _WfPrecipBox.z, top = _WfPrecipBox.w;
                float3 camRight = UNITY_MATRIX_V[0].xyz, camUp = UNITY_MATRIX_V[1].xyz;
                float3 p;
                float3 axisA, axisB;
                float alpha = 1;
                half3 tint = half3(1, 1, 1);
                half forwardGain = 2.0h;
                int kind = (int)(_Kind + 0.5);
                if (kind == 0)
                {
                    // rain: 7-9 m/s, falling the box's depth and round again, carried by the wind as it falls
                    float speed = 7.5 + 2.0 * h.z;
                    float fall = frac(t * speed / top + h.w);
                    p.y = top * (1 - fall);
                    p.x = Wrap(h.x * w + wind.x * t, _WfPrecipBox.x, w);
                    p.z = Wrap(h.y * w + wind.y * t, _WfPrecipBox.y, w);
                    // the streak: along its fall (and the wind's slant), as long as the eye smears it, a centimetre or so wide
                    float3 vel = float3(wind.x, -speed, wind.y);
                    float len = length(vel) * (0.07 + 0.04 * h2.x);
                    float3 along = normalize(vel);
                    float3 toCam = normalize(_WorldSpaceCameraPos - p);
                    float3 across = normalize(cross(along, toCam) + 1e-5);
                    float dist = distance(p, _WorldSpaceCameraPos);
                    float px = dist * _WfPrecipPixel;
                    float width = 0.02;
                    float drawn = max(width, px * 1.2);
                    // a streak thinner than a pixel is drawn a pixel wide and fainter, so it never flickers
                    alpha = (0.34 + 0.24 * h2.y) * sqrt(width / drawn) * saturate(0.25 + _Amount);
                    axisA = across * drawn * 0.5;
                    axisB = along * len * 0.5;
                    // (the streak's top is where the drop is: the smear trails behind it)
                    p -= along * len * 0.5;
                    if (UnderRoof(p)) alpha = 0;
                    tint = half3(0.78h, 0.83h, 0.9h);
                    forwardGain = 3.0h;
                }
                else if (kind == 1)
                {
                    // splashes: each place lands a drop now and then (its own beat), a crown springing up for 0.12 s
                    float life = 0.55 + 0.5 * h.z;
                    float age = frac(t / life + h.w) * life;
                    float g = age / 0.12;
                    p.x = Wrap(h.x * w * 0.5 + floor(t / life + h.w) * 13.17, _WfPrecipBox.x, w * 0.5);
                    p.z = Wrap(h.y * w * 0.5 + floor(t / life + h.w) * 7.31, _WfPrecipBox.y, w * 0.5);
                    p.y = 0.04;
                    if (p.x > _WfPrecipRoof.x && p.x < _WfPrecipRoof.z && p.z > _WfPrecipRoof.y && p.z < _WfPrecipRoof.w) p.y = _WfPrecipRoofY + 0.02;
                    float dist = distance(p, _WorldSpaceCameraPos);
                    // seen only close in (the crowns are a few centimetres: far off they would only twinkle)
                    alpha = g < 1 ? (1 - g) * saturate((70 - dist) / 30) * saturate(_Amount * 1.5) : 0;
                    float s = 0.05 + 0.13 * saturate(g) + 0.03 * h2.x;
                    // standing up off the ground towards the camera, a little flattened
                    float3 toCam = normalize(_WorldSpaceCameraPos - p);
                    float3 flatRight = normalize(float3(camRight.x, 0, camRight.z));
                    axisA = flatRight * s;
                    axisB = normalize(float3(0, 1, 0) * 0.55 + float3(toCam.x, 0, toCam.z) * 0.45) * s * 0.8;
                    p += axisB;
                    o.uv.w = g;
                    tint = half3(0.85h, 0.88h, 0.94h);
                    forwardGain = 1.5h;
                }
                else if (kind == 2)
                {
                    // snow: 0.8-1.4 m/s, each flake swaying on its own path and carried downwind
                    float speed = 0.8 + 0.6 * h.z;
                    float fall = frac(t * speed / top + h.w);
                    float age = (fall + floor(t * speed / top + h.w)) * top / speed;
                    float sway = 0.35 + 0.35 * h2.x;
                    p.y = top * (1 - fall);
                    p.x = Wrap(h.x * w + wind.x * t * 1.6 + sin(age * (0.9 + 0.8 * h2.y) + h2.z * 6.28) * sway, _WfPrecipBox.x, w);
                    p.z = Wrap(h.y * w + wind.y * t * 1.6 + cos(age * (0.7 + 0.9 * h2.w) + h2.y * 6.28) * sway, _WfPrecipBox.y, w);
                    float dist = distance(p, _WorldSpaceCameraPos);
                    float px = dist * _WfPrecipPixel;
                    // (a game's snow: flakes a little bigger than life, so a fall reads from the yard's height)
                    float size = 0.03 + 0.04 * h2.x * h2.x;
                    float drawn = max(size, px * 1.6);
                    alpha = (0.75 + 0.25 * h2.w) * min(1, (size / drawn) * (size / drawn) * 4) * saturate(0.3 + _Amount);
                    axisA = camRight * drawn;
                    axisB = camUp * drawn;
                    if (UnderRoof(p)) alpha = 0;
                    // (a flake's shaded side: a little grey in it, so a fall shows against lying snow)
                    tint = half3(0.92h, 0.94h, 0.98h);
                    forwardGain = 1.6h;
                }
                else
                {
                    // leaves: off a tree's crown, spinning down at about a metre a second, sliding to and fro, downwind
                    int tree = (int)min(h.x * _WfPrecipTreeCount, _WfPrecipTreeCount - 1);
                    float4 crown = _WfPrecipTrees[tree];
                    float drop = crown.y + crown.w * 0.3;
                    float speed = 0.7 + 0.5 * h.z;
                    float life = drop / speed + 1.5;
                    float age = frac(t / life + h.w) * life;
                    float cycle = floor(t / life + h.w);
                    float4 hs = Hash4((float)n + cycle * 17.77 + 5.5);
                    float2 from = (hs.xy - 0.5) * crown.w * 1.6;
                    float y = drop - age * speed;
                    float slide = sin(age * (2.2 + 1.2 * hs.z) + hs.w * 6.28);
                    p = float3(crown.x + from.x + wind.x * age * 0.9 + slide * 0.35, max(y, 0.03), crown.z + from.y + wind.y * age * 0.9 + cos(age * 1.7 + hs.z * 6.28) * 0.25);
                    // only some of the trees' leaves are falling now (how much: the move's w), and they settle and fade
                    alpha = step(hs.z, _Amount) * saturate((y + 0.5) * 2) * saturate(age * 3);
                    float dist = distance(p, _WorldSpaceCameraPos);
                    float px = dist * _WfPrecipPixel;
                    float size = 0.045 + 0.025 * h2.x;
                    float drawn = max(size, px * 0.9);
                    alpha *= min(1, size / drawn) * saturate((90 - dist) / 30);
                    // a leaf spins as it falls: its face turning (the quad's width swinging) and the leaf going round
                    float spin = age * (4 + 3 * h2.y) + h2.z * 6.28;
                    float turn = age * (1.5 + h2.w) + h2.x * 6.28;
                    float3 r = camRight * cos(turn) + camUp * sin(turn);
                    float3 u = -camRight * sin(turn) + camUp * cos(turn);
                    axisA = r * drawn * (0.25 + 0.75 * abs(cos(spin)));
                    axisB = u * drawn * 0.6;
                    tint = (half3)_WfPrecipTreeCol[tree].rgb * (half)(0.75 + 0.35 * h2.w);
                    forwardGain = 1.2h;
                    o.uv.w = h2.y;
                }
                float3 ws = p + axisA * corner.x + axisB * corner.y;
                o.positionWS = ws;
                o.positionCS = TransformWorldToHClip(ws);
                o.uv.z = alpha;
                if (kind != 1 && kind != 3) o.uv.w = h2.z;
                o.light.rgb = LightAt(p, forwardGain);
                // (a flake carries snow's own brightness, the even light the lying snow has: WorldWeather's _Lift, so a fall
                // never shows darker than the snow it lands on, after dark least of all)
                if (kind == 2) o.light.rgb += 0.3h;
                o.light.a = (half)ComputeFogFactor(o.positionCS.z);
                o.tint = tint;
                if (alpha <= 0.001) o.positionCS = float4(0, 0, -2, 1);
                return o;
            }

            // VertexLit's tone map (Khronos PBR Neutral) and the hour's grade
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

            half4 frag(Varyings i) : SV_Target
            {
                float2 c = i.uv.xy;
                half a;
                int kind = (int)(_Kind + 0.5);
                if (kind == 0)
                    // a streak: soft across, fading at both ends
                    a = (half)(exp(-c.x * c.x * 3.0) * saturate((1 - abs(c.y)) * 3.0));
                else if (kind == 1)
                {
                    // a crown: a ring of droplets round the drop's landing, thinning as it spreads, and a central spout
                    float r = length(float2(c.x, c.y * 1.4));
                    float g = i.uv.w;
                    float ring = exp(-pow((r - 0.55 - 0.35 * g) * 7.0, 2));
                    float drops = 0.55 + 0.45 * sin(atan2(c.y, c.x) * 9.0 + i.uv.w * 3.0);
                    float spout = exp(-dot(c, c) * 12.0) * (1 - g);
                    a = (half)saturate(ring * drops + spout);
                }
                else if (kind == 2)
                {
                    // a flake: soft round, denser in the middle
                    half r2 = (half)dot(c, c);
                    a = saturate(1.0h - r2);
                    a = a * a * (0.6h + 0.4h * a);
                }
                else
                {
                    // a leaf: a pointed oval, its midrib a shade darker
                    float hw = 0.42 * pow(saturate(1 - c.y * c.y), 0.7);
                    a = (half)saturate((hw - abs(c.x)) * 14.0);
                }
                a *= (half)i.uv.z;
                clip(a - 0.003h);
                half3 col = i.tint * i.light.rgb;
                if (kind == 3) col *= (half)(abs(c.x) < 0.04 ? 0.8 : 1.0);
                col = (half3)PbrNeutral(col);
                if (_WfGrade.w > 0) col = Grade(col);
                col = MixFog(col, i.light.a);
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
