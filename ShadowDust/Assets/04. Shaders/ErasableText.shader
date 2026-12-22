// 壁畫上的文字：顏色是 _Color 乘上貼圖顏色，形狀取自貼圖的 alpha。
// 名字、標題的貼圖是純白，顏色就是 _Color；壁畫的眼淚由白轉黑，乘上去就是從顏料色流成黑色。
// _MaskTex 為擦除遮罩（1 = 已擦掉），由 NameEraseController 在執行時更新；沒有指定時完整顯示。
Shader "ShadowDust/Erasable Text"
{
    Properties
    {
        _MainTex ("Text (Color × Alpha)", 2D) = "white" {}
        _Color ("Color", Color) = (0.1, 0.04, 0.02, 1)
        _MaskTex ("Erase Mask", 2D) = "black" {}
        _Visibility ("Visibility", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _MaskTex;
            fixed4 _Color;
            fixed _Visibility;

            struct v2f
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                UNITY_TRANSFER_FOG(o, o.position);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 color = _Color * tex2D(_MainTex, i.uv);
                color.a *= (1 - tex2D(_MaskTex, i.uv).r) * _Visibility;
                UNITY_APPLY_FOG(i.fogCoord, color); // Level003 的濃霧要蓋住壁畫
                return color;
            }
            ENDCG
        }
    }
}
