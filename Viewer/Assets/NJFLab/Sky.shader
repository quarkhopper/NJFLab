// A cloudy sky just after sunset. Dark enough for the fire, and light enough to see black smoke in front of it.
Shader "NJFLab/Sky"
{
    Properties
    {
        _Clouds ("Color of the clouds", Color) = (0.25, 0.30, 0.39, 1)
        _Gaps ("Color between the clouds", Color) = (0.13, 0.155, 0.21, 1)
        _Horizon ("Color at the horizon", Color) = (0.25, 0.235, 0.27, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Background" "Queue" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Clouds, _Gaps, _Horizon;
            CBUFFER_END
            #include "Photo.hlsl"

            struct Varyings { float4 clip : SV_POSITION; float3 way : TEXCOORD0; };

            Varyings Vert(float3 at : POSITION)
            {
                Varyings o;
                o.clip = TransformObjectToHClip(at);
                o.way = at;
                return o;
            }

            float Random(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            float Spots(float2 p)
            {
                float2 i = floor(p), f = p - i;
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Random(i), Random(i + float2(1, 0)), f.x), lerp(Random(i + float2(0, 1)), Random(i + 1), f.x), f.y);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                if (_PhotoShape.z > 0) return float4(PhotoAt(GetNormalizedScreenSpaceUV(i.clip)), 1);
                float3 way = normalize(i.way);
                float up = max(way.y, 0);
                // Clouds are a flat layer, so they get smaller towards the horizon
                float2 at = way.xz / (up + 0.12) * 1.6;
                at += 0.7 * float2(Spots(at * 0.9), Spots(at * 0.9 + 37));
                float thick = 0, part = 0.5;
                for (int n = 0; n < 5; n++, at = at * 2.1 + 17, part *= 0.5) thick += part * Spots(at);
                float3 sky = lerp(_Gaps.rgb, _Clouds.rgb, smoothstep(0.25, 0.75, thick));
                return float4(lerp(_Horizon.rgb, sky, smoothstep(0, 0.35, up)), 1);
            }
            ENDHLSL
        }
    }
}
