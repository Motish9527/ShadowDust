// 平面的黑色液體，給 Quad 使用：邊緣不規則並緩慢蠕動，_Ripple 提高時會起漣漪。
Shader "ShadowDust/Black Liquid Pool"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.015, 0.01, 0.02, 1)
        _SheenColor ("Sheen Color", Color) = (0.1, 0.07, 0.16, 1)
        _HighlightColor ("Highlight Color", Color) = (0.85, 0.85, 0.95, 1)
        _Gloss ("Gloss", Range(4, 128)) = 30
        _ShapeScale ("Edge Detail (x, y)", Vector) = (4, 3, 0, 0)
        _ShapeAmount ("Edge Irregularity", Range(0, 0.8)) = 0.4
        _SurfaceScale ("Surface Scale (x, y)", Vector) = (7, 5, 0, 0)
        _Bump ("Surface Bump", Range(0, 3)) = 1
        _Speed ("Crawl Speed", Float) = 0.35
        _Ripple ("Ripple", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "BlackLiquid.cginc"

            float4 _ShapeScale;
            float4 _SurfaceScale;
            float _ShapeAmount;
            float _Bump;
            float _Speed;
            float _Ripple;

            struct v2f
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 seed : TEXCOORD1;
                UNITY_FOG_COORDS(2)
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                UNITY_TRANSFER_FOG(o, o.position);
                // 依物件位置錯開，同一個材質用在不同地方時形狀才不會一樣
                o.seed = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xy * 0.37;
                return o;
            }

            float surfaceHeight(float2 uv, float2 seed)
            {
                float t = _Time.y * _Speed;
                float height = liquidNoise(uv * _SurfaceScale.xy + seed + float2(t, -t * 0.7));
                height += 0.5 * liquidNoise(uv * _SurfaceScale.xy * 2.1 - seed + float2(-t, t));
                float radius = length(uv * 2 - 1);
                return height * _Bump + _Ripple * 0.5 * sin(radius * 22 - _Time.y * 14);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float crawl = _Time.y * _Speed;
                float wobble = liquidNoise(p * _ShapeScale.xy + i.seed + crawl)
                             + 0.5 * liquidNoise(p * _ShapeScale.xy * 2.3 + i.seed - crawl * 1.3);
                float body = 1 - length(p) - _ShapeAmount * wobble * 0.66;

                float alpha = saturate(body / max(fwidth(body) * 1.5, 0.001));
                clip(alpha - 0.01);

                // 中央平坦有波紋，靠近邊緣時像水滴一樣隆起
                const float stepSize = 0.01;
                float center = surfaceHeight(i.uv, i.seed);
                float2 slope = float2(
                    surfaceHeight(i.uv + float2(stepSize, 0), i.seed) - center,
                    surfaceHeight(i.uv + float2(0, stepSize), i.seed) - center) / stepSize;
                float lip = saturate(1 - body / 0.14);
                float2 tilt = -slope * 0.1 + p / max(length(p), 0.001) * lip * 0.9;
                float3 normal = normalize(float3(tilt, 1));

                fixed4 color = fixed4(shadeLiquid(normal), alpha);
                UNITY_APPLY_FOG(i.fogCoord, color);
                return color;
            }
            ENDCG
        }
    }
}
