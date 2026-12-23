// Level001 拼圖碎片邊緣發光：把碎片的形狀從中心往外放大一點，只畫 PuzzleEdgeMask 沒蓋到的那一圈。
// 三層放大的程度不同、用加法疊起來，越靠近碎片越亮，往外柔和變淡。只會讓周圍變亮，不會蓋住畫。
// _Center、_Scale 由 Level01CompleteFeedback 照碎片的大小算好（物件座標），_Intensity 由它做亮起、淡出。
// 放在 Resources 裡，執行時載入，打包時才會被帶進去。
Shader "ShadowDust/Puzzle Edge Glow"
{
    Properties
    {
        _Color ("Glow Color", Color) = (1, 0.78, 0.36, 1)
        _Intensity ("Intensity", Range(0, 4)) = 0
        _Center ("Center (object space)", Vector) = (0, 0, 0, 0)
        _Scale ("Scale at the outer edge (object space)", Vector) = (1.1, 1.1, 1, 0)
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    fixed4 _Color;
    float _Intensity;
    float4 _Center;
    float4 _Scale;

    struct appdata
    {
        float4 vertex : POSITION;
        UNITY_VERTEX_INPUT_INSTANCE_ID
    };

    struct v2f
    {
        float4 position : SV_POSITION;
        UNITY_VERTEX_OUTPUT_STEREO
    };

    // amount：這一層放大到 _Scale 的幾成（1 是最外圈）
    v2f expand(appdata v, float amount)
    {
        v2f o;
        UNITY_SETUP_INSTANCE_ID(v);
        UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
        float3 scale = lerp(float3(1, 1, 1), _Scale.xyz, amount);
        float3 p = _Center.xyz + (v.vertex.xyz - _Center.xyz) * scale;
        o.position = UnityObjectToClipPos(float4(p, 1));
        return o;
    }

    v2f vertInner(appdata v) { return expand(v, 0.35); }
    v2f vertMiddle(appdata v) { return expand(v, 0.68); }
    v2f vertOuter(appdata v) { return expand(v, 1.0); }

    fixed4 frag(v2f i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
        return fixed4(_Color.rgb * _Intensity * 0.2, 1);
    }
    ENDCG

    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend One One
        ZWrite Off
        ZTest Always // 碎片嵌在牆裡，放大的那一圈跟牆面一樣深，用一般的深度測試會閃
        Cull Off // 正反兩面都畫（FBX 鏡像時正反面會顛倒），所以每層亮度減半

        Stencil
        {
            Ref 1
            Comp NotEqual
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vertInner
            #pragma fragment frag
            #pragma multi_compile_instancing
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vertMiddle
            #pragma fragment frag
            #pragma multi_compile_instancing
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vertOuter
            #pragma fragment frag
            #pragma multi_compile_instancing
            ENDCG
        }
    }
}
