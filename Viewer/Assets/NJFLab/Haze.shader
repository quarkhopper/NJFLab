// Air that's a bit hazy lights up around the fire. It's the light of up to eight points, spread by all the air between the
// camera and what's behind it. That sum has an exact answer, so there are no steps in here.
// It's drawn before the fire, because smoke hides the lit air behind it. Fire.shader adds what's in front of and in the smoke.
Shader "NJFLab/Haze"
{
    Properties { _Sees ("How far you can see (m)", Float) = 1500 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-1" "RenderPipeline" = "UniversalPipeline" }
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
            #include "Haze.hlsl"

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
                return float4(HazeUpTo(eye, way, far, _Sees), 0);
            }
            ENDHLSL
        }
    }
}
