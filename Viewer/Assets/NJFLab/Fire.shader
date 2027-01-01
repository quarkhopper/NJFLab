// Draws the fire as what it is: hot soot. Every bit of soot takes away light from behind it, and glows like
// something black of that temperature. So there's no list of fire colors, and dark smoke is just soot that's cold.
Shader "NJFLab/Fire"
{
    Properties
    {
        [NoScaleOffset] _Fire ("Temperature (K) and soot (g/m3)", 3D) = "" {}
        _Exposure ("Exposure", Float) = 1
        _WhiteHot ("Temperature that fills the picture (K)", Float) = 1100
        _Smoke ("Color of the smoke", Color) = (0.05, 0.045, 0.04, 1)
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
            SAMPLER(sampler_linear_clamp);
            CBUFFER_START(UnityPerMaterial)
                float4 _Size;      // m
                float4 _Cells;
                float4 _Smoke;
                float4 _FireLight; // what the fire itself shines on the smoke
                float _Exposure, _WhiteHot, _Sees;
                int _Steps;
            CBUFFER_END

            #include "Haze.hlsl"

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

            // Red, green and blue light, in micrometers
            static const float3 Waves = float3(0.61, 0.55, 0.465);

            // The glow of something black (Planck), compared to red at the temperature that fills the picture
            float3 Glow(float t)
            {
                const float C = 14388; // micrometer K
                float3 glow = (exp(C / (Waves.r * _WhiteHot)) - 1) / (exp(min(C / (Waves * max(t, 300)), 80)) - 1);
                return glow * pow(Waves.r / Waves, 5);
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

                float step = (far - near) / _Steps;
                float at = near + step * InterleavedGradientNoise(i.clip.xy, 0);
                float3 light = 0, through = 1;
                // Of the lit air the blend keeps as much as gets through everything. What's closer gets through better, so that's missing
                float3 lit = HazeUpTo(eye, way, near, _Sees), air = lit;
                for (int n = 0; n < _Steps; n++, at += step)
                {
                    float2 fire = Look(from + dir * at);
                    // Soot takes up 5 / wavelength, times the part of the room it fills (1.8 million g fill 1 m3)
                    float3 shade = 1 - exp(-5e6 / Waves * fire.y / 1.8e6 * step);
                    light += through * shade * (Glow(fire.x) + _Smoke.rgb * _FireLight.rgb);
                    through *= 1 - shade;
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
