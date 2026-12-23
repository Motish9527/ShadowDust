// 文字發光：疊在文字上的一層加法光，形狀取自文字圖片的 alpha。
// 光暈用圖片較小的 mipmap（本身就是模糊過的字形）疊出來，不需要另外做模糊貼圖；圖片要開 Generate Mip Maps。
// _Intensity 0 時完全看不到，由 NameCompleteGlow 在名字寫完時調亮。用加法混合，只會讓字和周圍變亮，不會蓋住字。
Shader "ShadowDust/Text Glow"
{
    Properties
    {
        _MainTex ("Text (Alpha)", 2D) = "white" {}
        _Color ("Glow Color", Color) = (1, 0.78, 0.36, 1)
        _Intensity ("Intensity", Range(0, 4)) = 0
        _Core ("Letter Brightening", Range(0, 2)) = 0.3
        _Halo ("Halo Strength", Range(0, 6)) = 1.3
        _Spread ("Halo Spread (mip level)", Range(1, 6)) = 5
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            fixed4 _Color;
            float _Intensity;
            float _Core;
            float _Halo;
            float _Spread;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                UNITY_TRANSFER_FOG(o, o.position);
                return o;
            }

            // 某一層 mipmap 的字形，四個斜角各取一次，抹掉低解析度的方塊感
            float Blurred(float2 uv, float lod)
            {
                float2 offset = _MainTex_TexelSize.xy * exp2(lod) * 0.5;
                float sum = tex2Dlod(_MainTex, float4(uv + float2( offset.x,  offset.y), 0, lod)).a
                          + tex2Dlod(_MainTex, float4(uv + float2(-offset.x,  offset.y), 0, lod)).a
                          + tex2Dlod(_MainTex, float4(uv + float2( offset.x, -offset.y), 0, lod)).a
                          + tex2Dlod(_MainTex, float4(uv + float2(-offset.x, -offset.y), 0, lod)).a;
                return sum * 0.25;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float letter = tex2D(_MainTex, i.uv).a;
                // 近的一層亮、遠的一層淡，疊成往外柔和散開的光暈
                float halo = Blurred(i.uv, _Spread - 1) * 0.5
                           + Blurred(i.uv, _Spread) * 0.35
                           + Blurred(i.uv, _Spread + 1) * 0.15;

                // 光暈主要留在字的外面，字面上只稍微提亮，金屬的紋理才不會被洗白
                float3 glow = _Color.rgb * (letter * _Core + halo * (1 - letter * 0.75) * _Halo) * _Intensity;
                fixed4 color = fixed4(glow, 1);
                UNITY_APPLY_FOG_COLOR(i.fogCoord, color, fixed4(0, 0, 0, 0)); // 加法的光在霧裡變暗，不是變成霧的顏色
                return color;
            }
            ENDCG
        }
    }
}
