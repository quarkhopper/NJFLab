// Draws the fire as what it is: hot soot. Every bit of soot takes away light from behind it, and glows like
// something black of that temperature. So there's no list of fire colors, and dark smoke is just soot that's cold.
Shader "NJFLab/Fire"
{
    Properties
    {
        [NoScaleOffset] _Fire ("Temperature (K) and soot (g/m3)", 3D) = "" {}
        [NoScaleOffset] _Fog ("Drops of water (g/m3)", 3D) = "black" {}
        [NoScaleOffset] _Dust ("Dust (g/m3)", 3D) = "black" {}
        [NoScaleOffset] _Trail0 ("Where the air came from (m), trail 0", 3D) = "black" {}
        [NoScaleOffset] _Trail1 ("Where the air came from (m), trail 1", 3D) = "black" {}
        [NoScaleOffset] _Trail2 ("Where the air came from (m), trail 2", 3D) = "black" {}
        [NoScaleOffset] _Trail3 ("Where the air came from (m), trail 3", 3D) = "black" {}
        [NoScaleOffset] _Trail4 ("Where the air came from (m), trail 4", 3D) = "black" {}
        [NoScaleOffset] _Trail5 ("Where the air came from (m), trail 5", 3D) = "black" {}
        [NoScaleOffset] _Trail6 ("Where the air came from (m), trail 6", 3D) = "black" {}
        [NoScaleOffset] _Trail7 ("Where the air came from (m), trail 7", 3D) = "black" {}
        [NoScaleOffset] _Trail8 ("Where the air came from (m), trail 8", 3D) = "black" {}
        [NoScaleOffset] _Trail9 ("Where the air came from (m), trail 9", 3D) = "black" {}
        [NoScaleOffset] _Trail10 ("Where the air came from (m), trail 10", 3D) = "black" {}
        [NoScaleOffset] _Trail11 ("Where the air came from (m), trail 11", 3D) = "black" {}
        [NoScaleOffset] _Moved ("From where the shell moved the fire (m)", 3D) = "black" {}
        [NoScaleOffset] _Dice ("Random numbers", 3D) = "black" {}
        [NoScaleOffset] _Light ("Light on the soot", 3D) = "" {}
        _Exposure ("Exposure", Float) = 1
        _WhiteHot ("Temperature that fills the picture (K)", Float) = 1100
        _Gives ("Part of the light that soot gives back", Range(0, 1)) = 0.2
        _Steps ("Steps", Integer) = 500
        _Sees ("How far you can see through the haze (m)", Float) = 1500
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Front
            ZTest Always
            ZWrite Off
            Blend One SrcAlpha // alpha is how much light from behind gets through

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE3D(_Fire);
            TEXTURE3D(_Fog);
            TEXTURE3D(_Dust);
            TEXTURE3D(_Light); // what gets to the soot in each place, from Smoke.compute
            TEXTURE3D(_Trail0); TEXTURE3D(_Trail1); TEXTURE3D(_Trail2); TEXTURE3D(_Trail3);
            TEXTURE3D(_Trail4); TEXTURE3D(_Trail5); TEXTURE3D(_Trail6); TEXTURE3D(_Trail7);
            TEXTURE3D(_Trail8); TEXTURE3D(_Trail9); TEXTURE3D(_Trail10); TEXTURE3D(_Trail11); TEXTURE3D(_Moved); TEXTURE3D(_Dice); // for the grit, from Shell.cs
            SAMPLER(sampler_linear_clamp);
            SAMPLER(sampler_trilinear_repeat);
            CBUFFER_START(UnityPerMaterial)
                float4 _Size;      // m
                float4 _Cells;
                float _Gives, _Exposure, _WhiteHot, _Sees;
                int _Steps;
                float4 _GritLow, _GritNow;                // m, and the clock of the trails and how long one lasts (s), 0 without them
                float4 _GritStrong, _GritSize, _GritPatches; // of fire, smoke, dust and fog. The size is in m
            CBUFFER_END

            float4 _Pass; // of Stage.Draw
            #include "Haze.hlsl"
            #include "Smoke.hlsl"
            #include "Grit.hlsl"

            struct Varyings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; };

            Varyings Vert(float3 at : POSITION)
            {
                Varyings o;
                o.world = TransformObjectToWorld(at);
                o.clip = TransformWorldToHClip(o.world);
                return o;
            }

            // Smooth between the cells (cubic), so they can't be seen
            float2 Look(float3 uv)
            {
                float3 at = uv * _Cells.xyz - 0.5, whole = floor(at), f = at - whole;
                float3 w0 = (1 - f) * (1 - f) * (1 - f) / 6, w1 = (4 - 6 * f * f + 3 * f * f * f) / 6, w3 = f * f * f / 6, w2 = 1 - w0 - w1 - w3;
                float3 a = w0 + w1, b = w2 + w3;
                float3 low = (whole - 0.5 + w1 / a) / _Cells.xyz, high = (whole + 1.5 + w3 / b) / _Cells.xyz;
                #define TAP(x, y, z) SAMPLE_TEXTURE3D_LOD(_Fire, sampler_linear_clamp, float3(x, y, z), 0).rg
                float2 y0z0 = a.x * TAP(low.x, low.y, low.z) + b.x * TAP(high.x, low.y, low.z);
                float2 y1z0 = a.x * TAP(low.x, high.y, low.z) + b.x * TAP(high.x, high.y, low.z);
                float2 y0z1 = a.x * TAP(low.x, low.y, high.z) + b.x * TAP(high.x, low.y, high.z);
                float2 y1z1 = a.x * TAP(low.x, high.y, high.z) + b.x * TAP(high.x, high.y, high.z);
                return a.z * (a.y * y0z0 + b.y * y1z0) + b.z * (a.y * y0z1 + b.y * y1z1);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float3 eye = GetCameraPositionWS(), way = normalize(i.world - eye);
                float3 from = TransformWorldToObject(eye), dir = TransformWorldToObjectDir(way, false);
                float3 t0 = (0 - from) / dir, t1 = (1 - from) / dir, near3 = min(t0, t1), far3 = max(t0, t1);
                float near = max(max(near3.x, max(near3.y, near3.z)), 0), far = min(far3.x, min(far3.y, far3.z));
                float2 screen = i.clip.xy / _ScaledScreenParams.xy;
                float3 behind = ComputeWorldSpacePosition(screen, SampleSceneDepth(screen), UNITY_MATRIX_I_VP);
                far = min(far, dot(behind - eye, way));
                if (far <= near) return float4(0, 0, 0, 1);

                // Small steps close to the camera, where details are large in the picture, and larger ones far away
                const float First = 0.25;
                float finer = max(_Pass.z, 1), noise = InterleavedGradientNoise(floor(i.clip.xy) * finer + _Pass.xy, 0);
                float3 light = 0, through = 1;
                // Of the lit air the blend keeps as much as gets through everything. What's closer gets through better, so that's missing
                float3 lit = HazeUpTo(eye, way, near, _Sees), air = lit;
                float pixel = 2 / (abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y * finer); // how wide one is at 1 m
                bool4 gritty = _GritStrong > 0 && _GritNow.y > 0;
                for (int n = 0; n < _Steps; n++)
                {
                    float u = (n + noise) / _Steps, at = near + (far - near) * u * (First + (1 - First) * u), step = (far - near) * (First + 2 * (1 - First) * u) / _Steps;
                    float3 uv = from + dir * at;
                    float2 fire = Look(uv);
                    float fine = max(step, at * pixel), sheen = 1;
                    if (any(gritty.xy) && fire.y > 1e-4)
                    {
                        // Fire and smoke are both soot, and only differ in how hot it is
                        float hot = smoothstep(700, 1100, fire.x);
                        Place place = PlaceOf(uv, _Moved.SampleLevel(sampler_linear_clamp, uv, 0).xyz);
                        float flames = gritty.x && hot > 0 ? hot * Grit(place, 0, fine) : 0, smoke = gritty.y && hot < 1 ? (1 - hot) * Grit(place, 1, fine) : 0;
                        fire.x *= 1 + 0.06 * clamp(flames, -3, 3);
                        fire.y *= Clumps(flames + smoke);
                        sheen = Sheen(smoke);
                    }
                    float3 shade = ShadeOf(fire.y, step);
                    float4 here = SAMPLE_TEXTURE3D_LOD(_Light, sampler_linear_clamp, uv, 0); // its last number is 0 where nothing was worked out
                    light += through * shade * (GlowOf(fire.x, _WhiteHot) + _Gives * sheen * here.rgb / max(here.a, 0.01));
                    through *= 1 - shade;
                    float fog = SAMPLE_TEXTURE3D_LOD(_Fog, sampler_linear_clamp, uv, 0).r, dust = SAMPLE_TEXTURE3D_LOD(_Dust, sampler_linear_clamp, uv, 0).r, mist = 0, grain = 0;
                    if (gritty.z && dust > 1e-3 || gritty.w && fog > 1e-4)
                    {
                        Place place = PlaceOf(uv, 0);
                        if (gritty.z && dust > 1e-3) grain = Grit(place, 2, fine);
                        if (gritty.w && fog > 1e-4) mist = Grit(place, 3, fine);
                    }
                    float veil = VeilOf(fog * Clumps(mist), step);
                    light += through * veil * Sheen(mist) * here.rgb / max(here.a, 0.01);
                    through *= 1 - veil;
                    float grains = DustOf(dust * Clumps(grain), step);
                    light += through * grains * Sheen(grain) * Grain * here.rgb / max(here.a, 0.01);
                    through *= 1 - grains;
                    if (n % 10 == 9)
                    {
                        float3 next = HazeUpTo(eye, way, at, _Sees);
                        air += through * (next - lit);
                        lit = next;
                    }
                    if (through.r < 0.003) break;
                }
                float gets = dot(through, 1.0 / 3);
                return float4(light * _Exposure + max(air - gets * lit, 0), gets);
            }
            ENDHLSL
        }
    }
}
