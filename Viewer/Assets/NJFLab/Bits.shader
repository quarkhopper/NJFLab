// Draws the bits as streaks: each is as long as the way it goes while the shutter is open. They glow and block light like soot does, so
// hot ones light up, and cold ones are dark in front of the fire. Smoke that's in front of a bit hides it.
Shader "NJFLab/Bits"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Off
            ZTest LEqual
            ZWrite Off
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Smoke.hlsl"
            #include "Bits.hlsl"

            StructuredBuffer<Bit> _Shown;
            TEXTURE3D(_Fire);
            TEXTURE3D(_Light);
            SAMPLER(sampler_linear_clamp);
            float3 _Low, _Size;
            float _Cell, _WhiteHot, _Gives, _Exposure, _Shutter, _Half; // m, K, and the shutter and half a frame in s

            struct Varyings { float4 clip : SV_POSITION; float4 color : TEXCOORD0; float2 side : TEXCOORD1; };

            static const int Parts = 4;
            static const int2 Corners[6] = { int2(0, 0), int2(1, 0), int2(0, 1), int2(0, 1), int2(1, 0), int2(1, 1) };

            // Through the three places where it was
            float3 Way(Bit b, float s) { return b.at * (s - 1) * (s - 2) / 2 + b.was * s * (2 - s) + b.older * s * (s - 1) / 2; }

            Varyings Vert(uint vertex : SV_VertexID, uint n : SV_InstanceID)
            {
                Varyings o = (Varyings)0;
                Bit b = _Shown[n];
                float3 eye = GetCameraPositionWS(), to = eye - b.at;
                float far = length(to), through = 0;
                to /= far;
                for (int k = 0; k < 160 && through < 6; k++)
                {
                    float3 uv = (b.at + to * (k + 0.5) * _Cell - _Low) / _Size;
                    if (any(uv < 0) || any(uv > 1)) break;
                    through += 4.55 * SAMPLE_TEXTURE3D_LOD(_Fire, sampler_linear_clamp, uv, 0).g * _Cell;
                }
                if (through >= 6) return o; // all at the same place, so nothing is drawn

                int2 corner = Corners[vertex % 6];
                float part = (vertex / 6 + corner.x) / (float)Parts, most = min(_Shutter / _Half, 2);
                float3 at = Way(b, part * most), along = Way(b, part * most + 0.05) - Way(b, part * most - 0.05);
                float3 across = cross(along, eye - at);
                across = dot(across, across) > 1e-12 ? normalize(across) : normalize(cross(to, float3(0, 1, 0)));
                // Thinner than a pixel can't be drawn, so that gets see-through instead
                float pixel = far * 2 / (UNITY_MATRIX_P._m11 * _ScaledScreenParams.y) * (UNITY_MATRIX_P._m11 < 0 ? -1 : 1);
                float wide = b.wide * saturate(b.life * 8), drawn = max(wide, 1.3 * pixel), goes = length(Way(b, most) - b.at);
                // A dot that doesn't move still is as long as it's wide
                if (goes < drawn) at += normalize(cross(across, to)) * (part - 0.5) * drawn;
                at += across * (corner.y - 0.5) * drawn;
                o.clip = TransformWorldToHClip(at);
                // It's only for a part of the time in each place along its streak. Hot ones are still bright then, like in a photo
                float there = wide / drawn * drawn / (drawn + goes) * exp(-through);
                float3 here = (b.at - _Low) / _Size;
                float4 light = SAMPLE_TEXTURE3D_LOD(_Light, sampler_linear_clamp, here, 0);
                o.color = float4((GlowOf(b.heat, _WhiteHot) + _Gives * light.rgb / max(light.a, 0.01)) * _Exposure * there, there);
                o.side = float2(part, corner.y) * 2 - 1;
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                // Pointed at the ends, and soft at the sides
                float2 off = i.side * i.side;
                float inside = saturate(1 - off.y / max(1 - off.x, 1e-3));
                return i.color * inside * (2 - inside);
            }
            ENDHLSL
        }
    }
}