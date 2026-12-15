// 遮住壁畫的霧氣。_Density 為 1 時完全不透明，降低時從較薄的地方先散開；
// _Flow 為累積的流動距離，由 FogController 更新，吹氣時流動較快。
Shader "ShadowDust/Wall Fog"
{
    Properties
    {
        _LightColor ("Light Color", Color) = (0.74, 0.71, 0.66, 1)
        _DarkColor ("Dark Color", Color) = (0.45, 0.42, 0.39, 1)
        _Density ("Density", Range(0, 1)) = 1
        _Scale ("Noise Scale", Float) = 0.35
        _Softness ("Edge Softness", Range(0.05, 1)) = 0.45
        _Flow ("Flow", Float) = 0
    }

    SubShader
    {
        // 比壁畫文字（Transparent）晚畫，才能蓋住文字
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _LightColor;
            fixed4 _DarkColor;
            float _Density;
            float _Scale;
            float _Softness;
            float _Flow;

            struct v2f
            {
                float4 position : SV_POSITION;
                float2 world : TEXCOORD0;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xy;
                return o;
            }

            float hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float noise(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(
                    lerp(hash(cell), hash(cell + float2(1, 0)), f.x),
                    lerp(hash(cell + float2(0, 1)), hash(cell + float2(1, 1)), f.x),
                    f.y);
            }

            float fbm(float2 p)
            {
                float value = 0;
                float amplitude = 0.5;
                for (int i = 0; i < 5; i++)
                {
                    value += noise(p) * amplitude;
                    p = p * 2.03 + 17.1;
                    amplitude *= 0.5;
                }
                return saturate(value / 0.97);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 p = i.world * _Scale;
                float warp = fbm(p + float2(_Flow * 0.4, -_Flow * 0.2));
                float shape = fbm(p + warp * 1.5 + float2(-_Flow, _Flow * 0.3));

                // 密度 1 時每一點都不透明，密度 0 時每一點都透明
                float alpha = saturate((_Density * (1 + _Softness) - (1 - shape)) / _Softness);

                fixed4 color = lerp(_DarkColor, _LightColor, smoothstep(0.25, 0.75, shape));
                color.a = alpha;
                return color;
            }
            ENDCG
        }
    }
}
