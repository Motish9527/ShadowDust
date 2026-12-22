// Level003 飄在空中的霧團（FogWisps 的粒子）：一團柔和、邊緣不規則的霧，形狀用 Gradient Noise 算，不用貼圖。
// 粒子的頂點顏色管每團的淡入淡出，_Tint 由 FogWisps 每幀照房間霧色和濃度設定（PropertyBlock，不改材質檔）。
// 不吃場景霧：它本身就是霧色，在濃霧裡也看得到它在飄動。
Shader "ShadowDust/Fog Wisp"
{
    Properties
    {
        _Tint ("Tint (FogWisps 會覆寫)", Color) = (0.42, 0.4, 0.37, 0.5)
        _Softness ("Edge Softness", Range(0.05, 1)) = 0.7
        _Breakup ("Edge Breakup", Range(0, 1)) = 0.45
        _NoiseScale ("Noise Scale", Float) = 2.5
        _NoiseSpeed ("Noise Speed", Float) = 0.04
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Tint;
            float _Softness;
            float _Breakup;
            float _NoiseScale;
            float _NoiseSpeed;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            // Shader Graph 的 Gradient Noise，輸出約 0～1
            float2 gradientDir(float2 p)
            {
                p = p % 289;
                float x = (34 * p.x + 1) * p.x % 289 + p.y;
                x = (34 * x + 1) * x % 289;
                x = frac(x / 41) * 2 - 1;
                return normalize(float2(x - floor(x + 0.5), abs(x) - 0.5));
            }

            float gradientNoise(float2 p)
            {
                float2 ip = floor(p);
                float2 fp = frac(p);
                float d00 = dot(gradientDir(ip), fp);
                float d01 = dot(gradientDir(ip + float2(0, 1)), fp - float2(0, 1));
                float d10 = dot(gradientDir(ip + float2(1, 0)), fp - float2(1, 0));
                float d11 = dot(gradientDir(ip + float2(1, 1)), fp - float2(1, 1));
                fp = fp * fp * fp * (fp * (fp * 6 - 15) + 10);
                return lerp(lerp(d00, d01, fp.y), lerp(d10, d11, fp.y), fp.x) + 0.5;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float2 p = i.uv * 2 - 1;
                float t = _Time.y * _NoiseSpeed;
                float n = gradientNoise(i.uv * _NoiseScale + float2(t, -t * 0.6)) * 0.65
                        + gradientNoise(i.uv * _NoiseScale * 2.3 + 11.3 - float2(t, t)) * 0.35;

                // 圓形往外淡出，邊緣被雜訊咬得不規則；中間也有濃淡，不會是一顆實心球
                float r = length(p) + (n - 0.5) * _Breakup;
                float shape = 1 - smoothstep(1 - _Softness, 1, r);
                shape *= lerp(0.55, 1, n);

                fixed4 color = i.color * _Tint;
                color.a *= saturate(shape);
                return color;
            }
            ENDCG
        }
    }
}
