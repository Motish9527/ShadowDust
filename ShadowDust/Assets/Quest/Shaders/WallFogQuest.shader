// Quest 版的壁畫霧氣，從 ShadowDust/Wall Fog 改來，原本那支不動。
// 差別：霧從吹氣的位置（頭對著牆的那一點）先散開，邊緣跟著雜訊不規則地往外推；
// 正在吹的時候，霧被氣流往外推開、靠近吹氣點的地方暫時變薄，停下來會慢慢流回來。
// _Density、_Flow 由 FogController 設定；_BlowPos、_Gust、_Push、_Radius 由 QuestFogBlow 設定。
Shader "ShadowDust/Wall Fog Quest"
{
    Properties
    {
        _LightColor ("Light Color", Color) = (0.74, 0.71, 0.66, 1)
        _DarkColor ("Dark Color", Color) = (0.45, 0.42, 0.39, 1)
        _Density ("Density", Range(0, 1)) = 1
        _Scale ("Noise Scale", Float) = 0.35
        _Softness ("Edge Softness", Range(0.05, 1)) = 0.45
        _Flow ("Flow", Float) = 0
        _BlowPos ("Blow Position (world xy)", Vector) = (0, 0, 0, 0)
        _Radius ("Wall Radius", Float) = 4
        _Gust ("Gust (current breath 0-1)", Range(0, 1)) = 0
        _Push ("Push (accumulated outward flow)", Float) = 0
        _Spread ("Clear Order Width", Range(0.05, 0.5)) = 0.22
    }

    SubShader
    {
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
            float4 _BlowPos;
            float _Radius;
            float _Gust;
            float _Push;
            float _Spread;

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
                float2 toPoint = i.world - _BlowPos.xy;
                float dist = length(toPoint);
                float2 dir = toPoint / max(dist, 1e-4);
                float near = 1 - saturate(dist / max(_Radius, 0.01));   // 1 在吹氣點，0 在最遠處

                // 氣流把霧往外推：取樣位置往吹氣點回拉，看起來就是霧往外流；越近推得越多，再加一點旋轉
                float2 swirl = float2(-dir.y, dir.x);
                float2 offset = (dir * _Push * (0.35 + 0.65 * near) + swirl * _Push * 0.15 * near) * smoothstep(0, 0.6, dist);
                float2 p = (i.world - offset) * _Scale;

                float warp = fbm(p + float2(_Flow * 0.4, -_Flow * 0.2));
                float shape = fbm(p + warp * 1.5 + float2(-_Flow, _Flow * 0.3));

                // 散開的先後：離吹氣點越近越先散，邊緣用低頻雜訊打亂，不會是正圓
                float edge = fbm(i.world * _Scale * 0.6 + 31.7 + float2(_Flow * 0.1, 0));
                float order = saturate((1 - near) * 0.72 + edge * 0.28);
                float s = _Spread;
                float c = s + (1 - 2 * s) * order;
                float local = saturate((_Density - (c - s)) / (2 * s));

                // 正在吹：吹氣點附近暫時變薄，停下來就流回來
                local = saturate(local - _Gust * 0.35 * near * near * (0.6 + 0.4 * shape));

                // 跟原版一樣：local 1 時每一點都不透明，0 時每一點都透明
                float alpha = saturate((local * (1 + _Softness) - (1 - shape)) / _Softness);

                fixed4 color = lerp(_DarkColor, _LightColor, smoothstep(0.25, 0.75, shape));
                color.a = alpha;
                return color;
            }
            ENDCG
        }
    }
}
