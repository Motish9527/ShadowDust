// 條狀的黑色液體，給 LineRenderer 使用（Texture Mode 需設為 Tile）。
// 依線條的橫向位置算出圓柱狀的法線，所以彎曲時反光會跟著轉。
Shader "ShadowDust/Black Liquid Line"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.015, 0.01, 0.02, 1)
        _SheenColor ("Sheen Color", Color) = (0.1, 0.07, 0.16, 1)
        _HighlightColor ("Highlight Color", Color) = (0.85, 0.85, 0.95, 1)
        _Gloss ("Gloss", Range(4, 128)) = 38
        _NoiseScale ("Surface Scale", Float) = 1.6
        _Bump ("Surface Bump", Range(0, 2)) = 0.7
        _FlowSpeed ("Flow Speed", Float) = 0.8
        _EdgeWobble ("Edge Wobble", Range(0, 0.6)) = 0.22
        _Pulse ("Pulse", Range(0, 1)) = 0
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

            float _NoiseScale;
            float _Bump;
            float _FlowSpeed;
            float _EdgeWobble;
            float _Pulse;

            struct v2f
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 world : TEXCOORD1;
                UNITY_FOG_COORDS(2)
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                UNITY_TRANSFER_FOG(o, o.position);
                o.world = mul(unity_ObjectToWorld, v.vertex).xy;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // 橫向位置在世界座標中的方向，用來把圓柱法線轉到正確角度
                float2 dx = ddx(i.world);
                float2 dy = ddy(i.world);
                float vx = ddx(i.uv.y);
                float vy = ddy(i.uv.y);
                float det = dx.x * dy.y - dx.y * dy.x;
                float2 across = float2(vx * dy.y - vy * dx.y, vy * dx.x - vx * dy.x) * (det < 0 ? -1 : 1);
                across /= max(length(across), 1e-6);

                float along = i.uv.x * _NoiseScale - _Time.y * _FlowSpeed;
                float side = i.uv.y * 2 - 1;

                // 邊緣隨液體流動微微起伏；_Pulse 讓觸手像在收縮
                float edge = 1 - _EdgeWobble * liquidNoise(float2(along * 1.7, side > 0 ? 3.1 : 9.7));
                edge -= _Pulse * 0.22 * (0.5 + 0.5 * sin(i.uv.x * 5 - _Time.y * 9));
                side /= edge;
                float softness = max(fwidth(side), 0.001);
                float alpha = saturate((1 - abs(side)) / softness);
                clip(alpha - 0.01);

                float bump = liquidNoise(float2(along * 2, i.uv.y * 2)) - 0.5;
                side = clamp(side + bump * _Bump, -0.98, 0.98);
                float3 normal = float3(across * side, sqrt(1 - side * side));

                fixed4 color = fixed4(shadeLiquid(normal), alpha);
                UNITY_APPLY_FOG(i.fogCoord, color);
                return color;
            }
            ENDCG
        }
    }
}
