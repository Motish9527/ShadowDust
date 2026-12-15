using UnityEngine;

namespace ShadowDust.DustBox
{
    /// <summary>
    /// 吹灰塵場景的可調數值，全部集中在這裡（Assets/DustBox/Settings/DustBoxSettings.asset）。
    /// 在 Project 視窗點這個檔案，Inspector 就能改；Play 中用左上角滑桿調的值也會直接存進這裡。
    /// </summary>
    [CreateAssetMenu(menuName = "ShadowDust/吹灰塵設定", fileName = "DustBoxSettings")]
    public class DustBoxSettings : ScriptableObject
    {
        [Header("麥克風")]
        [Tooltip("auto＝Mac 用內建麥克風（不會開到藍牙耳機）、Windows 用系統預設；default＝系統預設；也可以填裝置名稱的一部分")]
        public string microphone = "auto";

        [Header("吹氣判斷")]
        [Tooltip("比環境噪音大這麼多 dB 才開始算吹（越小越敏感）")]
        public float onsetDb = 8f;
        [Tooltip("再大這麼多 dB 算全力吹")]
        public float rangeDb = 10f;
        [Tooltip("只認頻譜平的聲音（吹氣），講話、唱歌不算")]
        public bool useFlatnessGate = true;
        [Tooltip("頻譜平坦度從 x 開始算、到 y 算完全是吹氣；0.38 左右講話幾乎不會觸發，0.09 講話也會觸發")]
        public Vector2 flatnessGate = new Vector2(0.09f, 0.21f);
        [Tooltip("平坦度的平滑時間（秒）：講話有聲無聲交替，平均起來不平；吹氣一直是平的")]
        public float flatnessSmoothing = 0.3f;
        [Tooltip("吹氣強度上升、下降的時間（秒）")]
        public float attack = 0.04f;
        public float release = 0.18f;
        [Tooltip("環境噪音最低只到這裡；麥克風剛啟動時會讀到全零，不能拿來當環境噪音")]
        public float minFloorDb = -90f;
        [Tooltip("音量一直高於門檻超過這麼多秒，就當成環境變吵，環境噪音加快往上追")]
        public float loudAdaptAfter = 6f;

        [Header("灰塵")]
        [Tooltip("灰塵顆數，越多越細緻但越慢")]
        public int count = 26000;
        [Tooltip("鋪在箱子周圍地上的比例")]
        [Range(0f, 0.5f)] public float floorFraction = 0.14f;
        [Tooltip("附著力中位數（m/s）：表面風速超過它才吹得起來，越大越難吹")]
        public float adhesionMedian = 2.3f;
        [Tooltip("附著力的分散程度（對數常態分布）")]
        public float adhesionSpread = 0.45f;
        public float adhesionMin = 0.9f;
        [Tooltip("細灰的比例：細灰飄得久，粗灰很快落下")]
        [Range(0f, 1f)] public float fineFraction = 0.72f;
        [Tooltip("細灰跟上氣流需要的時間（秒），越小越輕")]
        public Vector2 fineTau = new Vector2(0.015f, 0.05f);
        public Vector2 coarseTau = new Vector2(0.08f, 0.22f);
        [Tooltip("畫面上每顆灰的大小（公尺）")]
        public Vector2 fineSize = new Vector2(0.018f, 0.03f);
        public Vector2 coarseSize = new Vector2(0.032f, 0.055f);
        public Color dustColor = new Color(0.62f, 0.61f, 0.58f);

        [Header("氣流")]
        [Tooltip("全力吹時噴流的出口速度（m/s），也就是風力")]
        public float jetSpeed = 12f;
        [Tooltip("嘴離瞄準點多遠（公尺）")]
        public float mouthDistance = 1.2f;
        [Tooltip("噴流核心長度：這段距離內速度不衰減")]
        public float jetCore = 0.45f;
        [Tooltip("噴流出口半寬（公尺）")]
        public float jetRadius0 = 0.07f;
        [Tooltip("噴流半寬每前進 1 公尺增加多少")]
        public float jetSpread = 0.24f;
        [Tooltip("被箱子擋住的地方剩多少氣流")]
        public float shadowFactor = 0.12f;
        [Tooltip("表面附近多遠內氣流會被表面轉向")]
        public float deflectRange = 0.25f;
        [Tooltip("撞擊後往上翻的氣流佔撞擊速度的比例，越大灰塵揚得越高")]
        public float rollUp = 0.38f;
        public float rollUpRadius = 0.65f;
        [Tooltip("噴流內的亂流強度（佔當地速度）")]
        public float turbulence = 0.3f;
        [Tooltip("停止吹氣後殘留亂流的消退時間（秒），越大灰塵在空中飄越久")]
        public float turbulenceDecay = 2.2f;
        public float turbulenceRadius = 1.6f;
    }
}
