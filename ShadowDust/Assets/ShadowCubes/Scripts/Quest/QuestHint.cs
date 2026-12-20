using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>牆上的提示文字：手部追蹤沒開、看不到手、怎麼移動燈。</summary>
    public class QuestHint : MonoBehaviour
    {
        public QuestHandSource source;
        public QuestLightGrab grab;
        public TextMesh text;
        [Tooltip("手出現後，移動燈的說明再留幾秒")]
        public float helpSeconds = 12f;
        [Tooltip("手出現後顯示的說明；留空就不顯示")]
        [TextArea] public string help = "用手的影子推方塊\n雙手同時捏住拇指和食指，可以移動燈";
        [Tooltip("關卡要玩家做的事（例如吹氣），有值時蓋過其他提示，只讓位給「移動燈」")]
        [TextArea] public string overrideText = "";

        float _noHand, _withHand;

        void Update()
        {
            if (source.HandCount > 0) { _withHand += Time.deltaTime; _noHand = 0f; }
            else _noHand += Time.deltaTime;

            string s = "";
            if (!source.SubsystemRunning) s = _noHand > 3f ? "沒有手部追蹤\n請放下控制器，並在 Quest 設定開啟手部追蹤" : "";
            else if (_noHand > 1.5f) { s = "把雙手舉到眼前"; _withHand = 0f; }
            else if (grab != null && grab.Grabbing) s = "移動燈";
            else if (_withHand > 0f && _withHand < helpSeconds) s = help;
            if (!string.IsNullOrEmpty(overrideText) && !(grab != null && grab.Grabbing)) s = overrideText;
            if (text.text != s) text.text = s;
        }
    }
}
