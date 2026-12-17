// 開始畫面用的平滑模糊（Dual Kawase）：pass 0 縮小、pass 1 放大。
Shader "Hidden/TitleBlurKawase"
{
    Properties { _MainTex ("", 2D) = "white" {} _Offset ("", Float) = 1 }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float4 _MainTex_TexelSize;
        float _Offset;

        half4 fragDown (v2f_img i) : SV_Target
        {
            float2 uv = i.uv;
            float2 o = _MainTex_TexelSize.xy * _Offset;
            half4 s = tex2D(_MainTex, uv) * 4.0;
            s += tex2D(_MainTex, uv + float2(-o.x, -o.y));
            s += tex2D(_MainTex, uv + float2( o.x,  o.y));
            s += tex2D(_MainTex, uv + float2( o.x, -o.y));
            s += tex2D(_MainTex, uv + float2(-o.x,  o.y));
            return s / 8.0;
        }

        half4 fragUp (v2f_img i) : SV_Target
        {
            float2 uv = i.uv;
            float2 o = _MainTex_TexelSize.xy * _Offset;
            half4 s = tex2D(_MainTex, uv + float2(-o.x * 2.0, 0));
            s += tex2D(_MainTex, uv + float2(-o.x,  o.y)) * 2.0;
            s += tex2D(_MainTex, uv + float2(0,  o.y * 2.0));
            s += tex2D(_MainTex, uv + float2( o.x,  o.y)) * 2.0;
            s += tex2D(_MainTex, uv + float2( o.x * 2.0, 0));
            s += tex2D(_MainTex, uv + float2( o.x, -o.y)) * 2.0;
            s += tex2D(_MainTex, uv + float2(0, -o.y * 2.0));
            s += tex2D(_MainTex, uv + float2(-o.x, -o.y)) * 2.0;
            return s / 12.0;
        }
        ENDCG

        Pass { CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragDown
            ENDCG }
        Pass { CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragUp
            ENDCG }
    }
}
