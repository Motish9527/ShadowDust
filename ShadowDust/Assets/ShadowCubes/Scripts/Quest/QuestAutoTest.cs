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
        public QuestCubesMenu menu;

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
            yield return MenuChecks();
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

        void ShadowCheck(string name = "聚光燈真的照出手影", Light flat = null)
        {
            var palm = (source.GetHand(true) ?? source.GetHand(false)).World(XRHandJointID.Palm);
            Vector2 onWall;
            if (flat == null)
            {
                var light = projector.spot.transform.position;
                float k = (hand.wallZ - light.z) / (palm.z - light.z);
                onWall = new Vector2(light.x + (palm.x - light.x) * k, light.y + (palm.y - light.y) * k);
            }
            else
            {
                var d = flat.transform.forward;
                float k = (hand.wallZ - palm.z) / d.z;
                onWall = new Vector2(palm.x + d.x * k, palm.y + d.y * k);
            }
            var renderers = new System.Collections.Generic.List<SkinnedMeshRenderer>();
            foreach (var h in projector.hands) renderers.AddRange(h.GetComponentsInChildren<SkinnedMeshRenderer>());
            foreach (var r in renderers) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            float dark = Luma(onWall);
            foreach (var r in renderers) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            foreach (var r in renderers) r.enabled = false;
            float lit = Luma(onWall);
            foreach (var r in renderers) { r.enabled = true; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; }
            Check(name, dark < lit * 0.6f, $"手掌投影點 {onWall} 亮度 {lit:0.000} → {dark:0.000}");
        }

        /// <summary>右下角「設定」取代鍵盤：位置、轉頭不跟、每顆按鈕的效果。指尖從按鈕前 2 公分戳到後面 0.5 公分。</summary>
        IEnumerator MenuChecks()
        {
            if (menu == null) { Check("右下角設定：存在", false, "沒有 QuestCubesMenu"); yield break; }
            var cam = Camera.main;
            Vector3 v = cam.WorldToViewportPoint(menu.Button(0).position);
            Check("右下角設定：在視野右下角，寫「設定」", v.z > 0f && v.x > 0.6f && v.x < 0.98f && v.y > 0.02f && v.y < 0.4f && menu.Label(0).text == "設定",
                $"畫面位置 ({v.x:0.00}, {v.y:0.00})，字「{menu.Label(0).text}」");

            var head = cam.transform;
            Quaternion keep = head.localRotation;
            Vector3 before = menu.transform.position;
            int placements = menu.Placements;
            for (float t = 0f; t < 0.6f; t += Time.unscaledDeltaTime)
            {
                head.localRotation = keep * Quaternion.Euler(20f, 40f, 0f);
                yield return null;
            }
            float moved = Vector3.Distance(before, menu.transform.position);
            Check("右下角設定：轉頭不會跟著轉", moved < 1e-4f && menu.Placements == placements, $"移動 {moved:0.00000}");
            head.localRotation = keep;
            yield return null;

            Vector3 Front(int i, float z) => menu.Button(i).TransformPoint(new Vector3(0f, 0f, z));
            int Tap(int i) { menu.Poke(2, Front(i, -0.02f)); return menu.Poke(2, Front(i, 0.005f)); }

            int hit = Tap(QuestCubesMenu.ToggleIndex);
            yield return null;
            Check("右下角設定：戳「設定」展開", hit == 0 && menu.Open && menu.Count == 6 && menu.Label(0).text == "收起", $"按到 {hit}，展開 {menu.Open}，按鈕 {menu.Count} 顆");
            bool fit = true;
            string sizes = "";
            for (int i = 0; i < menu.Count; i++)
            {
                Bounds tb = menu.Label(i).GetComponent<Renderer>().bounds, bb = menu.Back(i).bounds;
                Vector3 tl = menu.Button(i).InverseTransformVector(tb.size), bl = menu.Button(i).InverseTransformVector(bb.size);
                fit &= Mathf.Abs(tl.x) < Mathf.Abs(bl.x) && Mathf.Abs(tl.y) < Mathf.Abs(bl.y);
                sizes += $"{menu.Label(i).text} {Mathf.Abs(tl.x) * 100f:0.0}/{Mathf.Abs(bl.x) * 100f:0.0}cm ";
            }
            Check("右下角設定：每個字都在按鈕裡", fit, sizes);
            yield return Shot("4_menu.png");

            // F：暫停或繼續掉方塊
            bool was = spawner.spawning;
            int spawned = spawner.TotalSpawned;
            Tap(QuestCubesMenu.SpawnIndex);
            string onLabel = menu.Label(QuestCubesMenu.SpawnIndex).text;
            yield return new WaitForSeconds(settings.spawnInterval * 2.5f);
            int during = spawner.TotalSpawned - spawned;
            Tap(QuestCubesMenu.SpawnIndex);
            Check("右下角設定：「開始／暫停掉方塊」取代 F", !was && during >= 1 && onLabel == "暫停掉方塊" && !spawner.spawning && menu.Label(QuestCubesMenu.SpawnIndex).text == "開始掉方塊",
                $"開始後掉了 {during} 個，字「{onLabel}」→「{menu.Label(QuestCubesMenu.SpawnIndex).text}」");

            // R：方塊重擺、清掉掉下來的
            var b0 = cubes.bodies[0];
            b0.position += Vector3.right * 1.5f;
            b0.transform.position = b0.position;
            yield return null;
            int movedBefore = cubes.MovedCount();
            Tap(QuestCubesMenu.ResetIndex);
            yield return null;
            Check("右下角設定：「方塊重擺」取代 R", movedBefore >= 1 && cubes.MovedCount() == 0 && spawner.FirstSpawned == null,
                $"重擺前移動 {movedBefore} 個，之後 {cubes.MovedCount()} 個");

            // H：藏起手只看影子
            var renderers = new System.Collections.Generic.List<SkinnedMeshRenderer>();
            foreach (var h in projector.hands) renderers.AddRange(h.GetComponentsInChildren<SkinnedMeshRenderer>());
            Tap(QuestCubesMenu.HandIndex);
            yield return null;
            bool hidden = renderers.Count > 0 && renderers.TrueForAll(r => r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly);
            string hideLabel = menu.Label(QuestCubesMenu.HandIndex).text;
            int maskHidden = projector.MaskPixels;
            Tap(QuestCubesMenu.HandIndex);
            yield return null;
            bool back = renderers.TrueForAll(r => r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.On);
            Check("右下角設定：「藏起手」取代 H，影子還在", hidden && back && hideLabel == "顯示手" && maskHidden > 0,
                $"藏起 {hidden}（{renderers.Count} 個模型），影子 {maskHidden} 格，再按顯示 {back}");

            // V：換光，聚光燈 ↔ 平行光（影子跟手一樣大）
            yield return null;
            int spotMask = projector.MaskPixels;
            Tap(QuestCubesMenu.LightIndex);
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            int flatMask = projector.MaskPixels;
            Check("右下角設定：「改平行光」取代 V", menu.Parallel && !projector.spot.enabled && menu.parallelLight.enabled && projector.parallel == menu.parallelLight
                && flatMask > 0 && flatMask < spotMask && menu.Label(QuestCubesMenu.LightIndex).text == "改聚光燈",
                $"聚光燈影子 {spotMask} 格 → 平行光 {flatMask} 格");
            ShadowCheck("平行光也照出手影", menu.parallelLight);
            yield return Shot("4_parallel.png");
            Tap(QuestCubesMenu.LightIndex);
            yield return null;
            Check("右下角設定：換回聚光燈", !menu.Parallel && projector.spot.enabled && !menu.parallelLight.enabled && projector.parallel == null, $"聚光燈 {projector.spot.enabled}");

            // 燈回原位
            var spot = projector.spot.transform;
            var home = spot.position;
            spot.position = home + new Vector3(2f, 1f, 1f);
            Tap(QuestCubesMenu.HomeIndex);
            Check("右下角設定：「燈回原位」", Vector3.Distance(spot.position, home) < 1e-4f, $"差 {Vector3.Distance(spot.position, home):0.0000}");

            Tap(QuestCubesMenu.ToggleIndex);
            yield return null;
            Check("右下角設定：再戳一次收起來", !menu.Open && menu.Label(0).text == "設定", $"展開 {menu.Open}");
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
