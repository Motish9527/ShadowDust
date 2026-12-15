using System.Collections;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 3D 方塊場景的自動測試：啟動參數帶 -shadow3dtest 輸出資料夾 時執行，平常什麼都不做。
    /// 剪影模式：合成手影從左掃到右，檢查影子讓牆變暗、碰撞方塊有建出來、方塊被推動。
    /// 3D 手模式（另帶 -hand3dreplay 錄好的 3D 關節點 jsonl）：用 UDP 重播給 MediaPipe provider，
    /// 檢查手有出現、真影子和投影出來的碰撞體對齊、燈靠近影子變大、移動燈讓影子掃過方塊。截圖並寫 result.json 後結束。
    /// </summary>
    public class Shadow3DAutoTest : MonoBehaviour
    {
        public ShadowHandReceiver receiver;
        public ShadowHand3D hand;
        public ShadowCubesHud cubes;
        public ShadowSourceSwitch sourceSwitch;
        public ShadowHandProjector projector;
        public MediaPipeHandSource handProvider;
        public ShadowCubeSpawner spawner;

        string _replay3d;
        string[] _lines;
        int _lineIndex;
        float _sendClock;
        UdpClient _udp;

        string _dir;
        readonly StringBuilder _json = new StringBuilder();
        int _pass, _total;

        void Awake()
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-shadow3dtest") _dir = args[i + 1];
                if (args[i] == "-hand3dreplay") _replay3d = args[i + 1];
            }
        }

        IEnumerator Start()
        {
            if (_dir == null) yield break;
            Directory.CreateDirectory(_dir);
            hand.mouseMode = false;
            yield return new WaitForSeconds(1.5f); // 方塊落定
            if (sourceSwitch != null) sourceSwitch.Set(ShadowSourceSwitch.Source.Silhouette);
            yield return null;

            var probe = new Vector2(-5f, 2.2f);
            float litBefore = Luma(probe);
            yield return Shot("1_before.png");

            // 手停在牆上量影子
            for (float t = 0; t < 0.6f; t += Time.deltaTime)
            {
                receiver.Inject(ShadowSynth.MakePacket(receiver, probe + new Vector2(0, -1.0f), 0f, 1.6f));
                yield return null;
            }
            yield return new WaitForFixedUpdate();
            float shadowed = Luma(probe);
            Check("影子讓牆變暗", shadowed < litBefore * 0.6f, $"亮度 {litBefore:0.000} → {shadowed:0.000}");
            Check("碰撞方塊有建出來", hand.BoxCount > 3, $"{hand.BoxCount} 個 BoxCollider");
            var b = hand.HandBoundsWorld;
            var probeIn = b.Contains(probe);
            Check("碰撞範圍蓋住影子位置", probeIn, $"碰撞範圍 {b}，量測點 {probe}");
            yield return Shot("2_shadow_on_wall.png");

            // 從左掃到右，掃過地上的方塊堆
            int movedBefore = cubes.MovedCount();
            for (float t = 0; t < 3.5f; t += Time.deltaTime)
            {
                float x = Mathf.Lerp(-7.5f, 7.5f, t / 3.5f);
                receiver.Inject(ShadowSynth.MakePacket(receiver, new Vector2(x, -4.3f), 0f, 1.8f));
                if (t > 1.6f && t - Time.deltaTime <= 1.6f) yield return Shot("3_sweeping.png");
                yield return null;
            }
            yield return new WaitForSeconds(0.6f);
            int moved = cubes.MovedCount();
            Check("手影推動方塊", moved >= 5, $"推動 {moved}/{cubes.bodies.Length}（掃之前 {movedBefore}）");

            // 手影離開後碰撞體要消失
            yield return new WaitForSeconds(receiver.timeout + 0.3f);
            Check("手不見時碰撞體關閉", hand.BoxCount == 0 && !hand.HandVisible, $"剩 {hand.BoxCount} 個");
            yield return Shot("4_after.png");

            cubes.ResetBodies();
            yield return new WaitForSeconds(0.5f);
            Check("R 重擺方塊", cubes.MovedCount() == 0, $"重擺後被推動 {cubes.MovedCount()}");

            if (_replay3d != null && sourceSwitch != null) yield return Hand3DChecks();
            if (spawner != null) yield return SpawnerChecks();

            var outJson = $"{{\"pass\":{_pass},\"total\":{_total},\"checks\":[{_json}]}}";
            File.WriteAllText(Path.Combine(_dir, "result.json"), outJson);
            Debug.Log($"[Shadow3DAutoTest] {_pass}/{_total} 通過 → {_dir}");
            yield return new WaitForSeconds(0.3f);
            Application.Quit();
        }

        IEnumerator Hand3DChecks()
        {
            _lines = System.Array.FindAll(File.ReadAllLines(_replay3d), l => l.Contains("\"world\""));
            _udp = new UdpClient();
            sourceSwitch.Set(ShadowSourceSwitch.Source.Hand3D);
            cubes.ResetBodies();
            var spot = projector.spot;
            var home = spot.transform.position;

            // 先送 2 秒，等手出現
            int maxHands = 0, maxBoxes = 0;
            for (float t = 0; t < 2f; t += Time.deltaTime)
            {
                Pump();
                maxHands = Mathf.Max(maxHands, projector.TrackedHands);
                maxBoxes = Mathf.Max(maxBoxes, hand.BoxCount);
                yield return null;
            }
            Check("3D 手有出現", maxHands >= 1, $"最多同時 {maxHands} 隻");
            Check("3D 手投影出碰撞方塊", maxBoxes > 3, $"最多 {maxBoxes} 個 BoxCollider");
            yield return Shot("5_hand3d.png");

            // 真影子跟投影對齊：手掌中心從燈投到牆上那一點，要比沒有手影時暗
            Pump();
            yield return null;
            yield return new WaitForFixedUpdate();
            if (handProvider.Hands.Count > 0)
            {
                var L = spot.transform.position;
                var palm = handProvider.Hands[0].Palm;
                Vector2 OnPlane(float z)
                {
                    float k = (z - L.z) / (palm.z - L.z);
                    return new Vector2(L.x + (palm.x - L.x) * k, L.y + (palm.y - L.y) * k);
                }
                var onWall = OnPlane(hand.wallZ);
                var renderers = new System.Collections.Generic.List<SkinnedMeshRenderer>();
                foreach (var hm in projector.hands) renderers.AddRange(hm.GetComponentsInChildren<SkinnedMeshRenderer>());
                foreach (var r in renderers) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                float dark = Luma(onWall);
                foreach (var r in renderers) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                float lit = Luma(onWall);
                sourceSwitch.Apply();
                Check("聚光燈真的照出手影", dark < lit * 0.6f, $"手掌投影點 {onWall} 亮度 {lit:0.000} → {dark:0.000}");
                var onPlane = OnPlane(projector.planeZ);
                Check("碰撞範圍蓋住手掌的影子", hand.HandBoundsWorld.Contains(onPlane), $"碰撞範圍 {hand.HandBoundsWorld}，手掌投影 {onPlane}");

                float a1 = projector.ProjectedArea(home);
                float a2 = projector.ProjectedArea(new Vector3(home.x, home.y, home.z + 2.5f));
                Check("燈靠近手，影子變大", a2 > a1 * 1.2f, $"剪影像素 {a1} → {a2}（燈往前 2.5）");
            }
            else
            {
                Check("聚光燈真的照出手影", false, "量測時手不見了");
            }

            // 燈從右移到左，影子從左掃到右
            cubes.ResetBodies();
            yield return new WaitForSeconds(0.5f);
            for (float t = 0; t < 4f; t += Time.deltaTime)
            {
                Pump();
                spot.transform.position = new Vector3(Mathf.Lerp(7f, -7f, t / 4f), home.y, home.z);
                if (t > 2f && t - Time.deltaTime <= 2f) yield return Shot("6_light_sweep.png");
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);
            int moved = cubes.MovedCount();
            Check("移動燈讓 3D 手影推動方塊", moved >= 3, $"推動 {moved}/{cubes.bodies.Length}");
            spot.transform.position = home;
            _udp.Close();
        }

        IEnumerator SpawnerChecks()
        {
            spawner.ClearSpawned();
            int before = spawner.TotalSpawned;
            spawner.spawning = true;
            yield return new WaitForSeconds(3.3f);
            spawner.spawning = false;
            int made = spawner.TotalSpawned - before;
            Check("每秒掉一顆方塊", made >= 3 && made <= 4, $"3.3 秒掉了 {made} 顆");
            var first = spawner.FirstSpawned;
            bool fell = first != null && first.position.y < spawner.spawnY - 3f;
            Check("新方塊真的往下掉", fell, first == null ? "沒有方塊" : $"第一顆從 y={spawner.spawnY} 掉到 y={first.position.y:0.00}");
            yield return Shot("7_falling.png");
            spawner.ClearSpawned();
        }

        /// <summary>照 30 fps 的速度把錄好的 3D 關節點送給 provider。</summary>
        void Pump()
        {
            _sendClock += Time.deltaTime;
            if (_sendClock < 1f / 30f && _lineIndex > 0) return;
            _sendClock = 0f;
            var bytes = Encoding.UTF8.GetBytes(_lines[_lineIndex++ % _lines.Length]);
            _udp.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Loopback, handProvider.Port));
        }

        void Check(string name, bool ok, string detail)
        {
            _total++;
            if (ok) _pass++;
            if (_json.Length > 0) _json.Append(',');
            _json.Append($"{{\"name\":\"{name}\",\"ok\":{(ok ? "true" : "false")},\"detail\":\"{detail.Replace("\"", "'")}\"}}");
            Debug.Log($"[Shadow3DAutoTest] {(ok ? "PASS" : "FAIL")} {name}：{detail}");
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, name));
        }

        /// <summary>把主相機畫到小貼圖，取牆上某點附近的平均亮度。</summary>
        float Luma(Vector2 wallPoint)
        {
            var cam = Camera.main;
            var rt = RenderTexture.GetTemporary(640, 360, 24);
            var prev = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = prev;
            var sp = cam.WorldToViewportPoint(new Vector3(wallPoint.x, wallPoint.y, hand.wallZ - 0.01f));
            int px = Mathf.Clamp(Mathf.RoundToInt(sp.x * 640), 4, 635);
            int py = Mathf.Clamp(Mathf.RoundToInt(sp.y * 360), 4, 355);
            var active = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(9, 9, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(px - 4, py - 4, 9, 9), 0, 0);
            tex.Apply();
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(rt);
            float sum = 0;
            foreach (var c in tex.GetPixels()) sum += c.grayscale;
            Destroy(tex);
            return sum / 81f;
        }
    }
}
