// Air that's a bit hazy lights up around the fire. It's the light of up to eight points, spread by all the air between the
// camera and what's behind it. That sum has an exact answer, so there are no steps in here.
Shader "NJFLab/Haze"
{
    Properties { _Sees ("How far you can see (m)", Float) = 1500 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+1" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Front
            ZTest Always
            ZWrite Off
            Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Sees;
            CBUFFER_END
            float4 _FiresAt[8], _FiresStrong[8];

            struct Varyings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; };

            Varyings Vert(float3 at : POSITION)
            {
                Varyings o;
                o.world = TransformObjectToWorld(at);
                o.clip = TransformWorldToHClip(o.world);
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float3 eye = GetCameraPositionWS(), way = normalize(i.world - eye);
                float2 screen = i.clip.xy / _ScaledScreenParams.xy;
                float far = min(_Sees, dot(ComputeWorldSpacePosition(screen, SampleSceneDepth(screen), UNITY_MATRIX_I_VP) - eye, way));
                float3 sum = 0;
                for (int n = 0; n < 8; n++)
                {
                    if (_FiresStrong[n].r <= 0) continue;
                    float3 from = eye - _FiresAt[n].xyz;
                    float along = dot(way, from);
                    // The fire isn't really a point, so it doesn't get brighter within its own size
                    float aside = 1 / sqrt(max(dot(from, from) - along * along, 0) + _FiresAt[n].w * _FiresAt[n].w);
                    sum += _FiresStrong[n].rgb * aside * (atan((far + along) * aside) - atan(along * aside));
                }
                // You can see as far as where 2% of the light is left (3.9), and it's spread to all sides
                return float4(sum * 3.9 / _Sees / (4 * PI), 0);
            }
            ENDHLSL
        }
    }
}
