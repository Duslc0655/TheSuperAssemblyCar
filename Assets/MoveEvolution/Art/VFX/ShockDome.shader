// 衝擊波的圓殼：中間透明、邊緣發亮（像遊戲裡常見的那圈往外擴的空氣波）。
// 用 Fresnel：表面越側對鏡頭越亮，所以看起來是一圈亮邊包著一顆透明的球。
// _Alpha 由 Shockwave.cs 隨著擴散慢慢調到 0。
Shader "SAC/ShockDome"
{
    Properties
    {
        _Color ("顏色", Color) = (1, 0.92, 0.8, 1)
        _Alpha ("透明度", Range(0, 1)) = 0.6
        _Power ("亮邊寬度（越大越細）", Range(0.5, 8)) = 3
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Alpha, _Power;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(ws);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(ws);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half ndv = abs(dot(normalize(i.normalWS), normalize(i.viewWS)));
                half rim = pow(max(1.0 - ndv, 0.0001), _Power);
                return half4(_Color.rgb, rim * _Alpha);
            }
            ENDHLSL
        }
    }
}
