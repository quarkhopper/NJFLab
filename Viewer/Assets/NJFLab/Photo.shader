// The ground when there's a photo behind the explosion. It shows the photo, so you don't see that it's there. But it gets lighter where the fire
// shines on it, and darker where something takes the sun away, by as much as the light there changes. So what's in the photo doesn't matter.
Shader "NJFLab/Photo"
{
    Properties { _MainTex ("The file of the photo", 2D) = "gray" {} }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        struct Varyings { float4 clip : SV_POSITION; float3 world : TEXCOORD0; };
        Varyings Vert(float3 at : POSITION)
        {
            Varyings o;
            o.world = TransformObjectToWorld(at);
            o.clip = TransformWorldToHClip(o.world);
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "Floor"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _LIGHT_FALLOFF_QUADRATIC
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Photo.hlsl"
            float4 _PhotoLight; // the light from all around

            float4 Frag(Varyings i) : SV_Target
            {
                InputData inputData = (InputData)0;
                inputData.positionWS = i.world;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.clip);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world), i.world, 1);
                float3 shines = sun.color * saturate(sun.direction.y), before = _PhotoLight.rgb + shines, now = _PhotoLight.rgb + shines * sun.shadowAttenuation;
                #ifdef _ADDITIONAL_LIGHTS
                uint count = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(count)
                    Light light = GetAdditionalLight(lightIndex, i.world, 1);
                    now += light.color * (light.distanceAttenuation * light.shadowAttenuation * saturate(light.direction.y));
                LIGHT_LOOP_END
                #endif
                return float4(PhotoAt(inputData.normalizedScreenSpaceUV) * now / max(before, 1e-3), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float Frag(Varyings i) : SV_Target { return i.clip.z; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings i) : SV_Target { return float4(0, 1, 0, 0); }
            ENDHLSL
        }
        // Takes the curve of the film (ACES) out of the photo, because it goes over the whole picture again. That curve has no exact way back, so it
        // tries brightnesses until the curve gives the color of the photo. Pure white would need endless light, and ends at 8
        Pass
        {
            Name "Undo"
            Tags { "LightMode" = "Undo" }
            ZTest Always
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Flat
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _Across, _Up; // where the right and the top of the picture are in the file, because phones save it turned
            struct Places { float4 clip : SV_POSITION; float2 at : TEXCOORD0; };
            Places Flat(float3 at : POSITION, float2 uv : TEXCOORD0)
            {
                Places o;
                o.clip = TransformObjectToHClip(at);
                o.at = uv;
                return o;
            }
            float4 Frag(Places i) : SV_Target
            {
                float2 at = 0.5 + _Across.xy * (i.at.x - 0.5) + _Up.xy * (i.at.y - 0.5);
                float3 wanted = max(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, at).rgb, 1e-4), light = wanted;
                // In small steps, because each color also changes the other two. The closest one counts, for colors that the curve can't make
                float3 best = light;
                float least = 1e9;
                for (int n = 0; n < 120; n++)
                {
                    float3 gets = max(AcesTonemap(unity_to_ACES(light)), 1e-5), off = sqrt(gets) - sqrt(wanted);
                    float wrong = dot(off, off);
                    if (wrong < least) { least = wrong; best = light; }
                    light = clamp(light * pow(wanted / gets, 0.35), 1e-4, 8);
                }
                return float4(best, 1);
            }
            ENDHLSL
        }
    }
}
