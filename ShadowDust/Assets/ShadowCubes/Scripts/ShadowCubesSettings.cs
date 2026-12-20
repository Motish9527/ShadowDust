using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 3D 手影推方塊場景的可調數值，全部集中在這裡（Assets/ShadowCubes/Settings/ShadowCubesSettings.asset）。
    /// 在 Project 視窗點這個檔案，Inspector 就能改；Play 中改的值也會留下來。
    /// </summary>
    [CreateAssetMenu(menuName = "ShadowDust/手影方塊設定", fileName = "ShadowCubesSettings")]
    public class ShadowCubesSettings : ScriptableObject
    {
        [Header("手部追蹤（Python）")]
        [Tooltip("PythonBridge 資料夾，相對於 Unity 專案資料夾（ShadowDust）；也可以填絕對路徑")]
        public string pythonBridgeFolder = "../PythonBridge";
        [Tooltip("進 Play 自動啟動手部追蹤；關掉的話按 C 手動開")]
        public bool autoStartBridge = true;
        [Tooltip("auto＝Mac 用內建鏡頭、Windows 用第 0 支鏡頭；填數字＝第幾支鏡頭；也可以填影片檔路徑")]
        public string camera = "auto";
        [Tooltip("傳給 shadow_bridge.py 的其他參數，例如 --matte landmarks")]
        public string extraBridgeArgs = "";
        public int handPort = 5065;
        public int silhouettePort = 5067;
        public int previewPort = 5069;
        [Tooltip("超過這麼久沒收到手的資料，就當作手不見了（秒）")]
        public float handTimeout = 0.3f;

        [Header("3D 手的大小與位置")]
        [Tooltip("真實的手放大幾倍放進房間")]
        public float handScale = 7f;
        [Tooltip("鏡頭水平視角（度），筆電內建鏡頭約 60 到 70")]
        public float cameraHorizontalFov = 65f;
        [Tooltip("手離鏡頭這麼遠時，對應到手部空間的中心（公尺）")]
        public float referenceDistance = 0.55f;
        [Tooltip("手的基準高度（公尺，放大前）")]
        public float heightOffset = 0.22f;
        [Tooltip("手左右上下移動的放大倍率")]
        public float positionGain = 1.4f;
        [Tooltip("手前後移動的放大倍率")]
        public float depthGain = 1f;
        [Range(0f, 0.95f), Tooltip("手腕位置的平滑程度，越大越穩但越慢")]
        public float positionSmoothing = 0.6f;
        [Range(0f, 0.95f), Tooltip("手指形狀的平滑程度")]
        public float shapeSmoothing = 0.35f;

        [Header("聚光燈（W/A/S/D 上下左右、Q/E 前後）")]
        public float lightMoveSpeed = 4f;
        [Tooltip("燈離牆最遠和最近的 z")]
        public Vector2 lightZRange = new Vector2(-16f, -9.6f);

        [Header("Quest 3")]
        [Tooltip("戴上頭盔時眼睛在房間裡的位置；手要在燈和牆之間")]
        public Vector3 questHeadPosition = new Vector3(0f, 0.6f, -12f);
        [Tooltip("拇指尖和食指尖靠近到這個距離算捏住（公尺，真實大小）")]
        public float pinchStartDistance = 0.02f;
        [Tooltip("捏住之後，分開超過這個距離才算放開")]
        public float pinchEndDistance = 0.035f;
        [Tooltip("兩隻手都捏住這麼久才開始移動燈，避免比手影時誤觸（秒）")]
        public float lightGrabDelay = 0.25f;
        [Tooltip("手移動 1，燈移動幾倍")]
        public float lightGrabGain = 2f;
        [Tooltip("燈左右、上下可以離中心多遠")]
        public Vector2 lightXYLimit = new Vector2(7f, 4f);

        [Header("影子碰撞體")]
        [Tooltip("影子切成幾欄來建碰撞方塊，越多越貼合但越慢")]
        public int colliderColumns = 96;
        public int maxColliderBoxes = 600;

        [Header("掉方塊（F 暫停、R 清掉）")]
        public bool spawnOnStart = true;
        [Tooltip("每幾秒掉一顆")]
        public float spawnInterval = 1f;
        [Tooltip("場上最多幾顆，超過就把最舊的移掉")]
        public int maxCubes = 150;
        public Vector2 cubeSizeRange = new Vector2(0.5f, 0.9f);
        public float spawnHeight = 5.5f;
        public Vector2 spawnXRange = new Vector2(-7f, 7f);
        public Vector2 spawnZRange = new Vector2(-2.4f, -0.6f);
        [Tooltip("掉到這個高度以下就移掉")]
        public float removeBelowY = -10f;
    }
}
