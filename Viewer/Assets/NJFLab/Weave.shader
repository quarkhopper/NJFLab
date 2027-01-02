// Puts one of several drawings in to a larger picture. Each drawing has every second pixel in both directions (or every third, and so on),
// so together they're a real picture of that size. See Stage.Draw
Shader "NJFLab/Weave"
{
    Properties { _MainTex ("Drawing", 2D) = "black" {} }
    SubShader
    {
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Frag
            #include "UnityCG.cginc"
            Texture2D _MainTex;
            float4 _MainTex_TexelSize;
            float4 _Pass; // which pixel of each group this drawing has, and how many drawings there are in each direction
            fixed4 Frag(v2f_img i) : SV_Target
            {
                int2 at = (int2)floor(i.uv * _MainTex_TexelSize.zw * _Pass.z), of = (int2)_Pass.z;
                if (any(at % of != (int2)_Pass.xy)) discard;
                return _MainTex.Load(int3(at / of, 0));
            }
            ENDHLSL
        }
    }
}
