// 爆炸、煙霧序列圖（Flipbook）用的粒子 Shader：
//   ‧貼圖是 Blender 模擬算圖排成的大圖（例如 8×8 = 64 格），存成「預乘 Alpha」：顏色已經乘過透明度，
//     火光（會發光但很透明）才不會被洗白；混合模式 Blend One OneMinusSrcAlpha。
//   ‧RGB 存的時候先 ÷2（火光亮度會超過 1），這裡乘回來，再乘 _Brightness（給 Bloom 吃，火球會發光）。
//   ‧Flipbook Blending：粒子系統 Texture Sheet Animation 打開，Renderer 的 Custom Vertex Streams 加 UV2 + AnimBlend，
//     兩格之間平滑過渡（64 格播 2 秒也不會一格一格跳）。
//   ‧Soft Particles：粒子貼到地面、牆壁時邊緣淡掉，不會出現一條硬硬的切線。
//   ‧粒子顏色：RGB 乘上去當色調，Alpha 當整體淡出。
Shader "SAC/FlipbookPremul"
{
    Properties
    {
        _BaseMap ("序列圖（預乘 Alpha，RGB ÷2）", 2D) = "black" {}
        _Brightness ("亮度", Range(0, 8)) = 1.5
        _SmokeLight ("煙的受光（0 = 照原本算好的光）", Range(0, 1)) = 0.35
        _SoftDistance ("貼地淡出距離（公尺）", Range(0.01, 3)) = 0.6
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Blend One OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "Flipbook"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half _Brightness, _SmokeLight, _SoftDistance;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;       // xy = 這一格，zw = 下一格（Custom Vertex Streams: UV, UV2）
                float animBlend : TEXCOORD1; // AnimBlend
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                float blend : TEXCOORD1;
                float4 screenPos : TEXCOORD2;
                half3 light : TEXCOORD3;
                half fog : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.color = v.color;
                o.uv = v.uv;
                o.blend = v.animBlend;
                o.screenPos = ComputeScreenPos(p.positionCS);
                // 煙跟著場景的光（白天亮、陰天暗）：主光顏色＋環境光
                Light mainLight = GetMainLight();
                half3 amb = SampleSH(half3(0, 1, 0));
                o.light = saturate(mainLight.color * 0.6 + amb);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half4 a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv.xy);
                half4 b = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv.zw);
                half4 c = lerp(a, b, saturate(i.blend));
                c.rgb *= 2.0 * _Brightness;                       // 存的時候 ÷2
                c.rgb *= lerp(half3(1, 1, 1), i.light, _SmokeLight);
                c.rgb *= i.color.rgb;

                // 貼地淡出
                float2 suv = i.screenPos.xy / i.screenPos.w;
                float sceneZ = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                float partZ = i.screenPos.w;
                half soft = saturate((sceneZ - partZ) / _SoftDistance);

                half fade = i.color.a * soft;
                c *= fade;                                        // 預乘：顏色和透明度一起淡
                return c;
            }
            ENDHLSL
        }
    }
}
