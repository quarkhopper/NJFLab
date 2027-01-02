// Flat colors with the same light from everywhere, for the Simulation tab. A little darker to one side, or corners wouldn't show
Shader "NJFLab/Forces"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float3 at : POSITION; float3 normal : NORMAL; float4 color : COLOR; };
            struct Varyings { float4 clip : SV_POSITION; float4 color : TEXCOORD0; };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.clip = TransformObjectToHClip(i.at);
                float3 normal = TransformObjectToWorldDir(i.normal, false);
                float size = length(normal);
                float side = size > 1e-4 ? dot(normal / size, normalize(float3(0.4, 0.8, -0.45))) : 1;
                o.color = float4(i.color.rgb * (0.8 + 0.2 * side), 1);
                return o;
            }
            float4 Frag(Varyings i) : SV_Target { return i.color; }
            ENDHLSL
        }
    }
}
