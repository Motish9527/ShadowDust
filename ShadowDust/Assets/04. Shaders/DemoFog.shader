// 第三關示範用的霧：兩層柔和的薄霧，前面那層會隨著視角錯開，看起來有厚度；被吹開的邊緣會透一點光。
// 離吹氣點越近的地方越先散開，正在吹時霧會往外推；四周淡掉、變暗，跟示範場景的聚光燈一致。
// _Density、_Flow 由 FogController 設定；_BlowPos、_Gust、_Push、_Radius 和顏色由 DemoBreath 設定。
Shader "ShadowDust/Demo Fog"
{
    Properties
    {
        _LightColor ("Light Color", Color) = (0.62, 0.67, 0.76, 1)
        _DarkColor ("Dark Color", Color) = (0.1, 0.13, 0.2, 1)
        _RimColor ("Opening Rim Glow", Color) = (0.8, 0.74, 0.6, 1)
        _Density ("Density", Range(0, 1)) = 1
        _Scale ("Noise Scale", Float) = 0.3
        _Softness ("Edge Softness", Range(0.05, 2)) = 1
        _Depth ("Front Layer Distance", Float) = 1.4
        _Flow ("Flow", Float) = 0
        _BlowPos ("Blow Position (world xy)", Vector) = (0, 0, 0, 0)
        _Radius ("Wall Radius", Float) = 4
        _Gust ("Gust (current breath 0-1)", Range(0, 1)) = 0
        _Push ("Push (accumulated outward flow)", Float) = 0
        _Spread ("Clear Order Width", Range(0.05, 0.5)) = 0.25
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _LightColor;
            fixed4 _DarkColor;
            fixed4 _RimColor;
            float _Density;
            float _Scale;
            float _Softness;
            float _Depth;
            float _Flow;
            float4 _BlowPos;
            float _Radius;
            float _Gust;
            float _Push;
            float _Spread;

            struct v2f
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 uv : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.uv = v.texcoord.xy;
                return o;
            }

            float2 gradient(float2 cell)
            {
                float3 p = frac(float3(cell.xyx) * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yzx + 33.33);
                float angle = frac((p.x + p.y) * p.z) * 6.2831853;
                return float2(cos(angle), sin(angle));
            }

            // 梯度雜訊，比原本的方格雜訊圓滑，看不出格子
            float noise(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                float2 u = f * f * f * (f * (f * 6 - 15) + 10);
                float value = lerp(
                    lerp(dot(gradient(cell), f), dot(gradient(cell + float2(1, 0)), f - float2(1, 0)), u.x),
                    lerp(dot(gradient(cell + float2(0, 1)), f - float2(0, 1)), dot(gradient(cell + 1), f - 1), u.x),
                    u.y);
                return value * 0.7 + 0.5;
            }

            float fbm(float2 p, int octaves)
            {
                float value = 0;
                float amplitude = 0.5;
                float total = 0;
                for (int i = 0; i < octaves; i++)
                {
                    value += noise(p) * amplitude;
                    total += amplitude;
                    p = float2(1.6 * p.x + 1.2 * p.y, -1.2 * p.x + 1.6 * p.y) + 17.1; // 每層轉個角度
                    amplitude *= 0.45;
                }
                return saturate(value / total);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 toPoint = i.world.xy - _BlowPos.xy;
                float dist = length(toPoint);
                float2 dir = toPoint / max(dist, 1e-4);
                float near = 1 - saturate(dist / max(_Radius, 0.01)); // 1 在吹氣點，0 在最遠處

                // 正在吹：霧往外流，帶一點旋轉
                float2 swirl = float2(-dir.y, dir.x);
                float2 offset = (dir + swirl * 0.25 * near) * _Push * (0.3 + 0.7 * near) * smoothstep(0, 1.2, dist);
                float2 back = (i.world.xy - offset) * _Scale;

                // 前面那層離牆 _Depth 公尺，左右眼看到的位置不同
                float3 view = i.world - _WorldSpaceCameraPos;
                float2 slope = view.xy / max(abs(view.z), 0.01);
                float2 front = (i.world.xy - slope * _Depth - offset * 1.3) * _Scale * 1.35;

                float2 warp = float2(fbm(back + float2(_Flow * 0.5, 3.1), 3), fbm(back + float2(7.7, -_Flow * 0.4), 3)) - 0.5;
                float body = fbm(back + warp * 1.6 + float2(-_Flow, _Flow * 0.25), 5);
                float veil = fbm(front + warp * 1.1 + float2(_Flow * 1.4, 11.3), 4);

                // 離吹氣點越近越先散，邊緣用雜訊打亂，不會是正圓
                float edge = fbm(i.world.xy * _Scale * 0.8 + 31.7, 3);
                float order = saturate(near * 0.72 + edge * 0.28);
                float c = _Spread + (1 - 2 * _Spread) * order;
                float local = saturate((_Density - (c - _Spread)) / (2 * _Spread));
                local = saturate(local - _Gust * 0.3 * near * near);

                // local 1 時完全遮住，0 時完全透明
                float shape = saturate((lerp(body, veil, 0.4) - 0.25) * 2);
                float alpha = saturate((local * (1 + _Softness) - (1 - shape)) / _Softness);
                alpha = alpha * alpha * (3 - 2 * alpha);

                float glow = smoothstep(0.28, 0.75, body) * 0.6 + smoothstep(0.45, 0.8, veil) * 0.4;
                fixed3 color = lerp(_DarkColor.rgb, _LightColor.rgb, glow);
                color += _RimColor.rgb * alpha * (1 - alpha) * 0.5;

                float2 side = min(i.uv, 1 - i.uv);
                float rim = smoothstep(0, 0.14, side.x) * smoothstep(0, 0.2, side.y);
                color *= 1 - 0.8 * smoothstep(0.12, 0.55, length((i.uv - 0.5) * float2(1, 0.75)));

                return fixed4(color, alpha * rim);
            }
            ENDCG
        }
    }
}
