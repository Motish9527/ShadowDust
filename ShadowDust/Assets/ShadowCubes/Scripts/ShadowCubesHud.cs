using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>方塊管理：記住初始位置，R 鍵全部放回去；畫面左上角顯示狀態。</summary>
    public class ShadowCubesHud : MonoBehaviour
    {
        public ShadowHandReceiver receiver;
        public ShadowHand3D hand;
        public ShadowSourceSwitch sourceSwitch;
        public MediaPipeHandSource handProvider;
        public MediaPipeBridgeProcess bridge;
        public MediaPipePreview preview;
        public ShadowCubeSpawner spawner;
        public Rigidbody[] bodies;
        [Tooltip("左上角的文字；頭盔裡看不到這種平面文字，Quest 場景關掉")]
        public bool showOverlay = true;

        Vector3[] _pos;
        Quaternion[] _rot;
        GUIStyle _style;

        void Start()
        {
            if (bodies == null) bodies = new Rigidbody[0];
            _pos = new Vector3[bodies.Length];
            _rot = new Quaternion[bodies.Length];
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i] == null) continue;
                _pos[i] = bodies[i].position;
                _rot[i] = bodies[i].rotation;
            }
        }

        public int MovedCount(float threshold = 0.3f)
        {
            int c = 0;
            if (bodies == null || _pos == null) return 0;
            for (int i = 0; i < bodies.Length && i < _pos.Length; i++)
                if (bodies[i] != null && Vector3.Distance(bodies[i].position, _pos[i]) > threshold) c++;
            return c;
        }

        public void ResetBodies()
        {
            if (bodies == null || _pos == null) return; // 還沒 Start（物件關著）就沒有初始位置可回
            for (int i = 0; i < bodies.Length && i < _pos.Length; i++)
            {
                var b = bodies[i];
                if (b == null) continue;
                b.linearVelocity = Vector3.zero;
                b.angularVelocity = Vector3.zero;
                b.position = _pos[i];
                b.rotation = _rot[i];
                b.transform.SetPositionAndRotation(_pos[i], _rot[i]);
            }
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.R)) ResetBodies();
        }

        void OnGUI()
        {
            if (!showOverlay) return;
            if (_style == null)
                _style = new GUIStyle(GUI.skin.label) { fontSize = 16, normal = { textColor = new Color(1f, 0.95f, 0.85f) } };
            if (bridge != null)
            {
                string cam = bridge.IsRunning ? "鏡頭開著" : "鏡頭關著";
                string pv = preview == null ? "" : (preview.show ? "｜P 隱藏預覽" : "｜P 顯示預覽");
                GUI.Label(new Rect(14, 54, 1400, 24), $"{cam}：{bridge.Status}｜C {(bridge.IsRunning ? "關" : "開")}鏡頭{pv}", _style);
            }
            if (spawner != null)
                GUI.Label(new Rect(14, 76, 1400, 24),
                    $"{(spawner.spawning ? $"每 {spawner.settings.spawnInterval:0.#} 秒掉一顆" : "掉落暫停")}，場上 {spawner.AliveCount} 顆（最多 {spawner.settings.maxCubes}）｜F {(spawner.spawning ? "暫停" : "繼續")}掉落｜R 清掉掉下來的", _style);
            string src = receiver == null ? "-" : receiver.SourceName;
            string rate = receiver == null ? "-" : receiver.PacketRate.ToString("0");
            if (sourceSwitch != null && sourceSwitch.source == ShadowSourceSwitch.Source.Hand3D)
            {
                string r3 = handProvider == null ? "-" : handProvider.PacketRate.ToString("0");
                GUI.Label(new Rect(14, 10, 1200, 24), $"3D 手 UDP {(handProvider != null ? handProvider.Port : 0)}　{r3} 包/秒　追到 {sourceSwitch.projector.TrackedHands} 隻手　碰撞方塊 {hand.BoxCount}　被推動 {MovedCount()}/{bodies.Length}", _style);
                GUI.Label(new Rect(14, 32, 1200, 24), sourceSwitch.Label + "｜R 重擺方塊｜F2 換到吹灰塵", _style);
                return;
            }
            GUI.Label(new Rect(14, 10, 900, 24), $"來源 {src}　{rate} 包/秒　碰撞方塊 {hand.BoxCount}　被推動 {MovedCount()}/{bodies.Length}", _style);
            GUI.Label(new Rect(14, 32, 900, 24), hand.mouseMode ? "滑鼠模擬中：移動＝手影，按住左鍵＝握拳｜M 關閉｜R 重擺方塊" : "M 滑鼠模擬｜R 重擺方塊", _style);
        }
    }
}
