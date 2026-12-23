// 壁畫上的文字：顏色是 _Color 乘上貼圖顏色，形狀取自貼圖的 alpha。
// 名字、標題用的是自帶顏色的英文字圖（06. Art/words），_Color 設白色；壁畫的眼淚由白轉黑，乘上去就是從顏料色流成黑色。
// _MaskTex 為擦除遮罩（1 = 已擦掉），由 NameEraseController 在執行時更新；沒有指定時完整顯示。
// _Reveal = 1 時反過來：只在擦過的地方顯示，用在舊名字底下、擦掉後才露出來的字；
// 擦完後 _Visibility 降到 0，舊名字淡出，底下的字同時完整浮現。
Shader "ShadowDust/Erasable Text"
{
    Properties
    {
        _MainTex ("Text (Color × Alpha)", 2D) = "white" {}
        _Color ("Color", Color) = (0.1, 0.04, 0.02, 1)
        _MaskTex ("Erase Mask", 2D) = "black" {}
        _Visibility ("Visibility", Range(0, 1)) = 1
        [ToggleUI] _Reveal ("Reveal (只在擦過的地方顯示)", Float) = 0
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
            fixed _Reveal;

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
                fixed covered = (1 - tex2D(_MaskTex, i.uv).r) * _Visibility; // 舊名字還蓋著的程度
                color.a *= lerp(covered, 1 - covered, _Reveal);
                UNITY_APPLY_FOG(i.fogCoord, color); // Level003 的濃霧要蓋住壁畫
                return color;
            }
            ENDCG
        }
    }
}
