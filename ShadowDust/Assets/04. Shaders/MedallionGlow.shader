// Level002 壁畫上的印記和終點發光：疊在畫好的徽章上的一圈光，形狀用算的，不用貼圖。
// 印記和終點沒啟動前用 _Intensity 0 的材質（完全看不到），啟動時換成會發光的材質（BirdCheckpoint／Level02Controller 換材質）。
// 用加法混合，只會讓徽章周圍變亮，不會蓋住畫。
Shader "ShadowDust/Medallion Glow"
{
    Properties
    {
        _Color ("Glow Color", Color) = (1, 0.78, 0.36, 1)
        _Intensity ("Intensity", Range(0, 4)) = 1
        _Radius ("Ring Radius (0-1 of quad)", Range(0.1, 0.95)) = 0.7
        _Width ("Ring Width", Range(0.01, 0.5)) = 0.1
        _Halo ("Inner Halo", Range(0, 1)) = 0.3
        _PulseSpeed ("Pulse Speed", Float) = 2.2
        _PulseAmount ("Pulse Amount", Range(0, 1)) = 0.25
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
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;
            float _Intensity;
            float _Radius;
            float _Width;
            float _Halo;
            float _PulseSpeed;
            float _PulseAmount;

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
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float r = length(i.uv * 2 - 1);
                // 徽章外緣的一圈光，往外柔和散開；裡面一層淡淡的光暈，讓整個徽章亮起來
                float d = (r - _Radius) / _Width;
                float ring = exp(-d * d) + exp(-max(d, 0) * 0.8) * 0.35 * step(_Radius, r);
                float halo = _Halo * (1 - smoothstep(0, _Radius, r));
                float edge = 1 - smoothstep(0.85, 1, r); // quad 邊緣歸零，看不出方形
                float pulse = 1 + _PulseAmount * sin(_Time.y * _PulseSpeed);

                float3 glow = _Color.rgb * (ring + halo) * edge * pulse * _Intensity;
                return fixed4(glow, 1);
            }
            ENDCG
        }
    }
}
