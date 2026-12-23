using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 兩種手影來源，V 鍵切換：
    ///   3D 手：MediaPipe 關節點驅動綁骨手，聚光燈照出真影子（跟之後接頭盔時一樣的流程）。
    ///   剪影：鏡頭畫面去背的剪影直接當影子，平行光垂直照牆（手形最像本人）。
    /// 3D 手模式下預設只看得到影子（手不顯示、只投影），H 鍵可以切回「看得到手」來除錯。
    /// </summary>
    public class ShadowSourceSwitch : MonoBehaviour
    {
        public enum Source { Hand3D, Silhouette }

        public Source source = Source.Hand3D;
        public ShadowHand3D hand;
        public ShadowHandProjector projector;
        public Light silhouetteLight;
        public Light spot;
        // 不存進場景：每個場景以前都存成「看得到手」，現在一律從只投影開始，不用再按 H
        [System.NonSerialized] public bool handVisible = false;

        public string Label => source == Source.Hand3D
            ? $"3D 手（聚光燈）｜V 切到剪影｜H {(handVisible ? "隱藏手" : "顯示手")}｜W/A/S/D/Q/E 移動燈"
            : "剪影（平行光）｜V 切到 3D 手｜M 滑鼠模擬";

        void Start()
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (a == "-silhouette") source = Source.Silhouette;
            Apply();
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.V))
            {
                source = source == Source.Hand3D ? Source.Silhouette : Source.Hand3D;
                Apply();
            }
            if (Input.GetKeyDown(KeyCode.H))
            {
                handVisible = !handVisible;
                Apply();
            }
        }

        public void Set(Source s)
        {
            source = s;
            Apply();
        }

        public void Apply()
        {
            bool h3 = source == Source.Hand3D;
            hand.Clear();
            hand.externalSource = h3;
            if (h3) hand.mouseMode = false;
            projector.enabled = h3;
            if (silhouetteLight != null) silhouetteLight.enabled = !h3;
            if (spot != null) spot.enabled = h3;
            var mode = handVisible ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            foreach (var hm in projector.hands)
                foreach (var r in hm.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    r.shadowCastingMode = mode;
                    if (!h3) r.enabled = false;
                }
        }
    }
}
