// Level001 拼圖碎片邊緣發光的遮罩：用碎片原本的形狀在 stencil 寫 1，不畫顏色。
// 之後的 PuzzleEdgeGlow 只畫 stencil 不是 1 的地方，所以光只出現在碎片外圍一圈，不會蓋在碎片上。
// 放在 Resources 裡，執行時由 Level01CompleteFeedback 載入，打包時才會被帶進去。
Shader "ShadowDust/Puzzle Edge Mask"
{
    SubShader
    {
        // 比 PuzzleEdgeGlow 早一格：所有碎片的遮罩先寫好，光才不會疊到旁邊的碎片上
        Tags { "Queue" = "Transparent+9" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        ColorMask 0
        ZWrite Off
        ZTest LEqual
        Cull Off // FBX 鏡像時正反面會顛倒，兩面都畫比較保險

        Stencil
        {
            Ref 1
            Comp Always
            Pass Replace
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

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

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return 0;
            }
            ENDCG
        }
    }
}
