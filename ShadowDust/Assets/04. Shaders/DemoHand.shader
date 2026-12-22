// 示範的手：半透明、邊緣發金光，一看就知道不是玩家自己的手。
// 不吃燈光，在很暗的場景裡也看得到；影子照樣是實心的黑影（ShadowCaster 由 Fallback 提供）。
Shader "ShadowDust/Demo Hand"
{
    Properties
    {
        _Color ("手的顏色（Alpha＝中間的透明度）", Color) = (1, 0.6, 0.12, 0.16)
        [HDR] _RimColor ("邊緣發光", Color) = (1.6, 0.95, 0.2, 1)
        _RimPower ("邊緣寬度（越小越寬）", Range(0.5, 6)) = 2.2
        _Fade ("淡入淡出", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        // 先只寫深度，半透明時才不會看到手指後面的手掌
        Pass
        {
            ZWrite On
            ColorMask 0
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target { return 0; }
            ENDCG
        }

        Pass
        {
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            fixed4 _Color;
            half4 _RimColor;
            half _RimPower;
            half _Fade;
            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 view : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.view = WorldSpaceViewDir(v.vertex);
                return o;
            }
            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half rim = pow(1 - saturate(dot(normalize(i.normal), normalize(i.view))), _RimPower);
                half4 c = lerp(_Color, _RimColor, rim);
                c.a = saturate(c.a) * _Fade;
                return c;
            }
            ENDCG
        }
    }
    Fallback "VertexLit"
}
