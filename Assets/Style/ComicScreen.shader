// 怪天鎮漫畫風（全畫面後製，一次套用到整個畫面，不用改任何模型的材質）：
//   1. 黑色描邊：用深度＋法線找出物體的輪廓和轉角
//   2. 卡通著色：亮度分成幾階（像漫畫上色），顏色稍微更飽和
//   3. 網點：暗的地方疊上漫畫網點（預設關閉：鏡頭移動時會產生干擾紋路，看久眼睛不舒服）
//   4. 紙張：淡淡的紙色（紙紋雜訊預設關閉，同樣原因）
// 由 URP 的 Full Screen Pass Renderer Feature 呼叫（選單「移動演化 → 漫畫風」開關）。
// 參數都在材質 Assets/Style/ComicScreen.mat 上，可以直接在 Inspector 調。
Shader "SAC/ComicScreen"
{
    Properties
    {
        [Header(Outline)]
        _LineColor ("描邊顏色", Color) = (0.1, 0.08, 0.1, 1)
        _LineStrength ("剪影描邊濃度（物體外框）", Range(0, 1)) = 0.95
        _CreaseStrength ("轉角描邊濃度（物體內線）", Range(0, 1)) = 0.35
        _Thickness ("描邊粗細（1080p 像素）", Range(0.5, 4)) = 2.2
        _DepthThreshold ("深度描邊門檻", Range(0.01, 1)) = 0.25
        _NormalThreshold ("轉角描邊門檻", Range(0.05, 2)) = 0.5
        _FadeStart ("描邊開始變淡的距離", Float) = 45
        _FadeEnd ("描邊淡到最淡的距離", Float) = 180

        [Header(Toon)]
        _ToonAmount ("卡通分階程度", Range(0, 1)) = 0.7
        _Bands ("亮度分幾階", Range(2, 8)) = 3
        _BandSoftness ("分階邊緣柔和", Range(0.01, 0.5)) = 0.25
        _Saturation ("飽和度", Range(0.5, 2)) = 1.25

        [Header(Color Grading)]
        _ShadowTint ("暗部色調（冷）", Color) = (0.78, 0.84, 1.0, 1)
        _HighlightTint ("亮部色調（暖）", Color) = (1.0, 0.95, 0.84, 1)
        _SplitAmount ("冷暗暖亮程度", Range(0, 1)) = 0.6
        _Contrast ("對比", Range(0.5, 1.6)) = 1.1

        [Header(Skin)]
        _SkinProtect ("皮膚保護（膚色不分階、不加飽和、不加冷色和對比）", Range(0, 1)) = 0.85
        _SkinLift ("膚色提亮", Range(0.8, 1.4)) = 1.08

        [Header(Comic Panel Frame. Now drawn by UiKit. Keep 0)]
        _FrameColor ("分格框線顏色", Color) = (0.12, 0.1, 0.11, 1)
        _GutterColor ("框外留白顏色", Color) = (0.97, 0.95, 0.9, 1)
        _GutterWidth ("框外留白寬（1080p 像素）", Range(0, 60)) = 0
        _FrameWidth ("框線粗細（1080p 像素）", Range(0, 12)) = 0

        [Header(Halftone)]
        _HalftoneStrength ("網點濃度", Range(0, 1)) = 0
        _HalftoneThreshold ("多暗才出現網點", Range(0, 1)) = 0.25
        _DotSize ("網點大小（1080p 像素）", Range(2, 16)) = 7

        [Header(Paper)]
        _PaperColor ("紙色", Color) = (1, 0.975, 0.93, 1)
        _PaperAmount ("紙色程度", Range(0, 1)) = 0.3
        _Grain ("紙紋", Range(0, 0.2)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "Comic"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _LineColor;
                half _LineStrength, _CreaseStrength, _Thickness, _DepthThreshold, _NormalThreshold;
                half4 _ShadowTint, _HighlightTint, _FrameColor, _GutterColor;
                half _SplitAmount, _Contrast, _GutterWidth, _FrameWidth;
                half _SkinProtect, _SkinLift;
                float _FadeStart, _FadeEnd;
                half _ToonAmount, _Bands, _BandSoftness, _Saturation;
                half _HalftoneStrength, _HalftoneThreshold, _DotSize;
                half4 _PaperColor;
                half _PaperAmount, _Grain;
            CBUFFER_END

            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            bool IsSky(float raw)
            {
            #if UNITY_REVERSED_Z
                return raw <= 0.000001;
            #else
                return raw >= 0.999999;
            #endif
            }

            float EyeDepth(float2 uv)
            {
                float raw = SampleSceneDepth(uv);
                return IsSky(raw) ? 10000.0 : LinearEyeDepth(raw, _ZBufferParams);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half3 col = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;

                float2 px = uv * _ScreenParams.xy;
                float scale = _ScreenParams.y / 1080.0;
                float raw = SampleSceneDepth(uv);
                bool sky = IsSky(raw);
                float dc = sky ? 10000.0 : LinearEyeDepth(raw, _ZBufferParams);

                // ── 膚色偵測：紅 > 綠 > 藍、色相約 5°～45°、中等飽和、不太暗 ──
                // 卡通分階會把中間亮度的皮膚壓到暗的那一階，加上飽和 ×1.25、暗部冷色、對比 ×1.1、紙色，皮膚就變咖啡色；
                // 膚色的地方改用原本的顏色（稍微提亮），描邊照樣畫
                half cMax = max(col.r, max(col.g, col.b)), cMin = min(col.r, min(col.g, col.b));
                half cSat = (cMax - cMin) / max(cMax, 0.001);
                half hr = (col.g - col.b) / max(col.r - col.b, 0.001);
                half skin = smoothstep(0.05, 0.2, hr) * (1.0 - smoothstep(0.7, 0.85, hr))
                          * smoothstep(0.08, 0.18, cSat) * (1.0 - smoothstep(0.6, 0.75, cSat))
                          * smoothstep(0.12, 0.25, cMax)
                          * step(col.b, col.g) * step(col.g, col.r)
                          * _SkinProtect * (sky ? 0.0 : 1.0);

                // ── 描邊（Roberts cross：斜對角四個點） ──
                float2 o = max(_Thickness * scale, 1.0) / _ScreenParams.xy;   // 至少 1 像素，小視窗也描得出來
                float2 uvA = uv + float2(-o.x,  o.y), uvB = uv + float2( o.x, -o.y);
                float2 uvC = uv + float2( o.x,  o.y), uvD = uv + float2(-o.x, -o.y);
                float dA = EyeDepth(uvA), dB = EyeDepth(uvB), dC = EyeDepth(uvC), dD = EyeDepth(uvD);
                float dMin = min(min(dA, dB), min(min(dC, dD), dc));
                // 用 1/深度：在平面上 1/深度 跟螢幕座標是線性的，二次差分 = 0，
                // 所以斜著看的地面不會被誤判成邊；只有輪廓（深度突然跳）才會有值
                float iA = 1.0 / dA, iB = 1.0 / dB, iC = 1.0 / dC, iD = 1.0 / dD;
                float i0 = 1.0 / max(dc, 0.01);
                float i0x = 1.0 / max(dMin, 0.01);
                float dEdge = (abs(iA + iB - 2.0 * i0) + abs(iC + iD - 2.0 * i0)) / i0x;

                half3 nA = SampleSceneNormals(uvA), nB = SampleSceneNormals(uvB);
                half3 nC = SampleSceneNormals(uvC), nD = SampleSceneNormals(uvD);
                half nEdge = sqrt(dot(nA - nB, nA - nB) + dot(nC - nD, nC - nD));

                // 剪影（深度突然跳）畫粗黑；轉角（法線變化）畫淡，畫面才不會滿是線
                float sil = smoothstep(_DepthThreshold * 0.7, _DepthThreshold * 1.3, dEdge);
                float crease = smoothstep(_NormalThreshold * 0.8, _NormalThreshold * 1.2, nEdge) * (sky ? 0.0 : 1.0);
                if (sky && dMin < 9000.0) sil = 1.0;   // 跟天空交界一定描
                float fade = lerp(1.0, 0.2, smoothstep(_FadeStart, _FadeEnd, dMin));   // 遠處變淡
                float edge = max(sil * _LineStrength, crease * _CreaseStrength) * fade;

                // ── 卡通分階（只處理物體，天空保留漸層） ──
                half L = dot(col, half3(0.299, 0.587, 0.114));
                half3 toon = col;
                if (!sky)
                {
                    // 每一階取中間值（暗部不會變全黑），階與階之間用一小段柔和過渡
                    half q = L * _Bands;
                    half f = frac(q);
                    half s = smoothstep(1.0 - _BandSoftness, 1.0, f);
                    half Lq = (floor(q) + 0.5 + s) / _Bands;
                    toon = col * (Lq / max(L, 0.001));
                    toon = lerp(col, toon, _ToonAmount);
                }
                half Lt = dot(toon, half3(0.299, 0.587, 0.114));
                toon = lerp(Lt.xxx, toon, _Saturation);

                // ── 網點（暗的地方） ──
                if (!sky && _HalftoneStrength > 0)
                {
                    float cell = _DotSize * scale;
                    float2 r = float2(px.x + px.y, px.y - px.x) * 0.70710678 / cell;   // 轉 45 度
                    float2 g = frac(r) - 0.5;
                    float dist = length(g);
                    float dark = saturate((_HalftoneThreshold - Lt) / max(_HalftoneThreshold, 0.001));
                    float radius = sqrt(dark) * 0.62;
                    float aa = 1.5 / cell;
                    float dotMask = 1.0 - smoothstep(radius - aa, radius + aa, dist);
                    toon *= 1.0 - dotMask * _HalftoneStrength * step(0.001, dark);
                }

                // ── 描邊疊上去 ──
                // ── 冷暗暖亮＋對比（整片色調，不會閃） ──
                half Lg = saturate(dot(toon, half3(0.299, 0.587, 0.114)));
                half3 tint = lerp(_ShadowTint.rgb, _HighlightTint.rgb, smoothstep(0.15, 0.75, Lg));
                toon *= lerp(half3(1, 1, 1), tint, _SplitAmount);
                toon = saturate((toon - 0.5) * _Contrast + 0.5);

                toon = lerp(toon, saturate(col * _SkinLift), skin);   // 皮膚保護
                half3 outCol = lerp(toon, _LineColor.rgb, saturate(edge));

                // ── 紙張 ──
                outCol *= lerp(half3(1, 1, 1), _PaperColor.rgb, _PaperAmount);
                float grain = Hash(floor(px)) - 0.5;
                float fiber = Hash(floor(px * float2(0.08, 0.6))) - 0.5;
                outCol += (grain * 0.7 + fiber * 0.3) * _Grain;

                // ── 漫畫分格框：外圈留白＋黑框線 ──
                float2 fromEdge = min(px, _ScreenParams.xy - px);
                float e = min(fromEdge.x, fromEdge.y);
                float gutter = _GutterWidth * scale, frameW = _FrameWidth * scale;
                if (gutter + frameW > 0.5)
                {
                    float inFrame = smoothstep(gutter - 0.75, gutter + 0.75, e) * (1.0 - smoothstep(gutter + frameW - 0.75, gutter + frameW + 0.75, e));
                    float inGutter = 1.0 - smoothstep(gutter - 0.75, gutter + 0.75, e);
                    outCol = lerp(outCol, _FrameColor.rgb, inFrame);
                    outCol = lerp(outCol, _GutterColor.rgb, inGutter);
                }

                return half4(saturate(outCol), 1);
            }
            ENDHLSL
        }
    }
}
