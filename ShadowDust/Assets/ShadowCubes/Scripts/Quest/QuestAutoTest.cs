using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// Quest 場景的自動測試，不用頭盔：執行檔帶 -questtest 輸出資料夾 -questreplay Tests/hand3d_replay.jsonl。
    /// 假的手部追蹤走跟真頭盔一樣的 XRHandSubsystem，檢查關節對應、影子、碰撞、移動燈和對位，寫 result.json 後結束。
    /// </summary>
    public class QuestAutoTest : MonoBehaviour
    {
        public ShadowCubesSettings settings;
        public QuestFakeHands fake;
        public QuestHandSource source;
        public QuestRig rig;
        public QuestLightGrab grab;
        public ShadowHand3D hand;
        public ShadowHandProjector projector;
        public ShadowCubesHud cubes;
        public ShadowCubeSpawner spawner;

        string _dir;
        readonly StringBuilder _json = new StringBuilder();
        int _pass, _total;

        void Awake()
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-questtest") _dir = args[i + 1];
        }

        IEnumerator Start()
        {
            if (_dir == null) yield break;
            Directory.CreateDirectory(_dir);
            spawner.spawning = false;
            spawner.ClearSpawned();
            yield return new WaitForSeconds(1.5f); // 方塊落定
            Check("手部追蹤有啟動", fake.Running && source.SubsystemRunning, $"假來源 {fake.Running}，接到 {source.SubsystemRunning}");

            fake.FreezeBothHands = true;
            yield return new WaitForSeconds(0.3f);
            yield return new WaitForEndOfFrame();
            Check("兩隻手都有", source.HandCount == 2 && projector.TrackedHands == 2, $"來源 {source.HandCount}，手模型 {projector.TrackedHands}");
            JointChecks(true, fake.SentLeft);
            JointChecks(false, fake.SentRight);
            Check("影子有建出碰撞方塊", hand.BoxCount > 3, $"{hand.BoxCount} 個 BoxCollider");
            yield return Shot("1_hands.png");
            fake.Offset = Vector3.up * 0.12f; // 手舉高，影子落在沒有方塊的牆面上再量
            yield return null;
            yield return new WaitForEndOfFrame();
            ShadowCheck();
            yield return Shot("1_hands_up.png");
            fake.Offset = Vector3.zero;

            // 移動燈：一隻手捏住不動、兩隻手捏住才動
            var spot = projector.spot.transform;
            var home = spot.position;
            yield return Drag(true, false, new Vector3(0.1f, 0f, 0f));
            Check("只捏一隻手，燈不動", Vector3.Distance(spot.position, home) < 1e-4f, $"移動 {Vector3.Distance(spot.position, home):0.000}");
            yield return Drag(true, true, new Vector3(0.1f, 0f, 0f));
            float expect = 0.1f * settings.handScale * settings.lightGrabGain;
            Check("兩手捏住拖 10 公分，燈往同方向移動", Mathf.Abs(spot.position.x - home.x - expect) < 0.05f * expect && Mathf.Abs(spot.position.z - home.z) < 0.01f,
                $"燈 x 移動 {spot.position.x - home.x:0.00}，預期 {expect:0.00}");
            yield return Drag(true, true, new Vector3(0f, 0f, 2f));
            Check("燈不會超出範圍", spot.position.z <= settings.lightZRange.y + 1e-3f, $"z {spot.position.z:0.00}，上限 {settings.lightZRange.y}");
            spot.position = home;

            // 燈左右移，影子掃過方塊
            cubes.ResetBodies();
            yield return new WaitForSeconds(0.5f);
            for (float t = 0; t < 4f; t += Time.deltaTime)
            {
                spot.position = new Vector3(Mathf.Lerp(7f, -7f, t / 4f), home.y, home.z);
                if (t > 2f && t - Time.deltaTime <= 2f) yield return Shot("2_sweep.png");
                yield return null;
            }
            spot.position = home;
            yield return new WaitForSeconds(0.5f);
            Check("手影推動方塊", cubes.MovedCount() >= 3, $"推動 {cubes.MovedCount()}/{cubes.bodies.Length}");

            fake.ShowHands = false;
            yield return new WaitForSeconds(settings.handTimeout + 0.3f);
            Check("手不見時碰撞體關閉", hand.BoxCount == 0 && projector.TrackedHands == 0, $"剩 {hand.BoxCount} 個");
            yield return new WaitForSeconds(1.5f);
            yield return Shot("3_no_hands.png");

            // 對位：不管頭在追蹤空間哪裡、朝哪邊，都要回到預定位置面向牆
            var p = new Vector3(1.3f, 1.65f, -0.7f);
            var r = Quaternion.Euler(20f, 130f, 5f);
            rig.Align(p, r);
            var worldHead = rig.transform.TransformPoint(p);
            var look = rig.transform.rotation * r * Vector3.forward;
            Check("戴上後眼睛在預定位置、面向牆",
                Vector3.Distance(worldHead, settings.questHeadPosition) < 1e-3f && Mathf.Abs(look.x) < 1e-3f && look.z > 0f && Vector3.Angle(rig.transform.up, Vector3.up) < 0.01f,
                $"眼睛 {worldHead}，視線 {look}");

            File.WriteAllText(Path.Combine(_dir, "result.json"), $"{{\"pass\":{_pass},\"total\":{_total},\"checks\":[{_json}]}}");
            Debug.Log($"[QuestAutoTest] {_pass}/{_total} 通過 → {_dir}");
            yield return new WaitForSeconds(0.3f);
            Application.Quit();
        }

        /// <summary>用送進去的關節獨立算一次預期結果：26 根骨頭的位置和方向都要一樣，變形後的模型也要貼著關節。</summary>
        void JointChecks(bool left, Vector3[] sent)
        {
            string side = left ? "左手" : "右手";
            var model = System.Array.Find(projector.hands, h => h.isLeft == left) as QuestNativeHand;
            if (model == null || !model.Tracked || sent == null) { Check(side + "關節對應", false, "沒有手"); return; }
            float worst = 0f, turn = 0f;
            var want = new Vector3[model.Bones.Length];
            for (int i = 0; i < want.Length; i++)
            {
                var id = XRHandJointIDUtility.FromIndex(i);
                want[i] = settings.questHeadPosition + sent[(int)id] * settings.handScale;
                worst = Mathf.Max(worst, Vector3.Distance(model.Bones[i].position, want[i]));
                turn = Mathf.Max(turn, Quaternion.Angle(model.Bones[i].rotation, QuestFakeHands.JointRotation(sent, id, left)));
            }
            Check(side + "26 個關節直接套用", worst < 0.001f && turn < 0.1f, $"最大誤差 {worst:0.0000}，方向 {turn:0.00} 度");

            var baked = new Mesh();
            model.Renderer.BakeMesh(baked, false);
            var place = Matrix4x4.TRS(model.transform.position, model.transform.rotation, Vector3.one);
            float far = 0f;
            foreach (var v in baked.vertices)
            {
                var p = place.MultiplyPoint3x4(v);
                float near = float.MaxValue;
                foreach (var w in want) near = Mathf.Min(near, Vector3.Distance(p, w));
                far = Mathf.Max(far, near / settings.handScale * 100f);
            }
            Check(side + "模型貼著真手", baked.vertexCount > 0 && far < 1.5f, $"{baked.vertexCount} 頂點，離最近的關節最遠 {far:0.0} 公分（真實大小）");
            Destroy(baked);
        }

        void ShadowCheck()
        {
            var light = projector.spot.transform.position;
            var palm = (source.GetHand(true) ?? source.GetHand(false)).World(XRHandJointID.Palm);
            float k = (hand.wallZ - light.z) / (palm.z - light.z);
            var onWall = new Vector2(light.x + (palm.x - light.x) * k, light.y + (palm.y - light.y) * k);
            var renderers = new System.Collections.Generic.List<SkinnedMeshRenderer>();
            foreach (var h in projector.hands) renderers.AddRange(h.GetComponentsInChildren<SkinnedMeshRenderer>());
            foreach (var r in renderers) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            float dark = Luma(onWall);
            foreach (var r in renderers) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            foreach (var r in renderers) r.enabled = false;
            float lit = Luma(onWall);
            foreach (var r in renderers) { r.enabled = true; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; }
            Check("聚光燈真的照出手影", dark < lit * 0.6f, $"手掌投影點 {onWall} 亮度 {lit:0.000} → {dark:0.000}");
        }

        IEnumerator Drag(bool left, bool right, Vector3 move)
        {
            fake.Offset = Vector3.zero;
            fake.PinchLeft = left;
            fake.PinchRight = right;
            yield return new WaitForSeconds(settings.lightGrabDelay + 0.2f);
            for (float t = 0; t < 1f; t += Time.deltaTime)
            {
                fake.Offset = move * t;
                yield return null;
            }
            fake.Offset = move;
            yield return null;
            yield return null;
            fake.PinchLeft = fake.PinchRight = false;
            yield return null;
            yield return null;
            fake.Offset = Vector3.zero;
            yield return null;
        }

        void Check(string name, bool ok, string detail)
        {
            _total++;
            if (ok) _pass++;
            if (_json.Length > 0) _json.Append(',');
            _json.Append($"{{\"name\":\"{name}\",\"ok\":{(ok ? "true" : "false")},\"detail\":\"{detail}\"}}");
            Debug.Log($"[QuestAutoTest] {(ok ? "PASS" : "FAIL")} {name}：{detail}");
        }

        IEnumerator Shot(string file)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, file));
        }

        /// <summary>把主相機畫到小貼圖，取牆上某點附近的平均亮度。</summary>
        float Luma(Vector2 wallPoint)
        {
            const int size = 640;
            var cam = Camera.main;
            var rt = RenderTexture.GetTemporary(size, size, 24);
            var prev = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            var sp = cam.WorldToViewportPoint(new Vector3(wallPoint.x, wallPoint.y, hand.wallZ - 0.01f));
            cam.targetTexture = prev;
            int px = Mathf.Clamp(Mathf.RoundToInt(sp.x * size), 4, size - 5);
            int py = Mathf.Clamp(Mathf.RoundToInt(sp.y * size), 4, size - 5);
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
