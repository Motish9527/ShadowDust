// 昏倒的全螢幕效果：視線模糊、疊影、上下眼皮閉合
Shader "ShadowDust/FaintEffect"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _EyeOpen ("Eye Open", Range(0, 1)) = 1
        _Blur ("Blur", Range(0, 1)) = 0
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _EyeOpen;
            float _Blur;

            #define TAPS 32

            fixed4 frag (v2f_img i) : SV_Target
            {
                float aspect = _ScreenParams.x / _ScreenParams.y;
                float radius = _Blur * 0.022;
                float ghost = _Blur * 0.012;

                // 黃金角螺旋取樣；一半樣本往左、一半往右，形成疊影
                float3 sum = 0;
                for (int k = 0; k < TAPS; k++)
                {
                    float r = sqrt((k + 0.5) / TAPS) * radius;
                    float a = k * 2.39996;
                    float2 offset = float2(cos(a) / aspect, sin(a)) * r;
                    offset.x += (k % 2 == 0) ? ghost : -ghost;
                    sum += tex2Dlod(_MainTex, float4(i.uv + offset, 0, 0)).rgb;
                }
                float3 color = sum / TAPS;

                // 眼皮：中間開口較大、兩側較窄，邊緣柔和
                float2 p = i.uv * 2 - 1;
                float edge = _EyeOpen * (1 + _EyeOpen) * (1 - 0.3 * p.x * p.x);
                float lid = 1 - smoothstep(edge - 0.35, edge, abs(p.y));

                // 快閉上時整體也變暗
                color *= lid * smoothstep(0, 0.35, _EyeOpen);
                return fixed4(color, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
