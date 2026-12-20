using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ShadowDust.ShadowCubes;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Quest 版整段流程的自動測試，不用頭盔：執行檔帶 -questflowtest 輸出資料夾 -questreplay Tests/hand3d_replay.jsonl。
/// 假的手部追蹤走跟真頭盔一樣的 XRHandSubsystem。從主選單舉手進 Level001、捏合、解拼圖，Level002、Level003 檢查手和影子後直接過關，
/// 結局舉手回主選單。每一步截圖，寫 result.json 後結束。平常不動作。
/// </summary>
public class QuestFlowTest : MonoBehaviour
{
    private static QuestFlowTest instance;
    private string dir;
    private readonly StringBuilder json = new StringBuilder();
    private readonly List<string> logs = new List<string>();
    private int pass, total;

    private void Awake()
    {
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-questflowtest") dir = args[i + 1];
        if (dir == null || instance != null)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);
        Application.logMessageReceived += (message, _, _) => logs.Add(message);
    }

    private static T One<T>() where T : Object => Object.FindAnyObjectByType<T>(FindObjectsInactive.Include);

    private IEnumerator Start()
    {
        Directory.CreateDirectory(dir);
        yield return new WaitForSeconds(1f);
        var rig = One<QuestRig>();
        Check("主選單：相機在頭盔架裡", rig != null && Camera.main != null && Camera.main.transform.parent == rig.transform, rig == null ? "沒有 QuestRig" : Camera.main.transform.parent?.name);
        var fake = One<QuestFakeHands>();
        Check("主選單：假的手部追蹤有啟動", fake != null && fake.Running, fake == null ? "沒有 QuestFakeHands" : "Running " + fake.Running);
        yield return Shot("00_menu");
        fake.FreezeBothHands = true;
        yield return WaitScene("Level001", 8f, "主選單：舉起雙手進入 Level001");

        yield return LevelChecks("Level001");
        fake = One<QuestFakeHands>();
        fake.FreezeBothHands = true;
        var pinch = One<ShadowPinchInteractor>();
        logs.Clear();
        fake.PinchRight = true;
        yield return new WaitForSeconds(0.5f);
        Check("Level001：捏住拇指和食指，抓取游標出現", logs.Contains("Pinch Start (Right)") && pinch.pinchCursor != null && pinch.pinchCursor.gameObject.activeSelf,
            $"Pinch Start {logs.Contains("Pinch Start (Right)")}，游標 {(pinch.pinchCursor != null && pinch.pinchCursor.gameObject.activeSelf)}");
        yield return Shot("01_level001_pinch");
        fake.PinchRight = false;
        yield return new WaitForSeconds(0.3f);
        Check("Level001：張開手指放開", logs.Contains("Pinch End (Right)"), "Pinch End " + logs.Contains("Pinch End (Right)"));
        foreach (var piece in Object.FindObjectsByType<PuzzleCube>(FindObjectsSortMode.None))
            piece.transform.position = piece.targetSlot.position;
        yield return new WaitForSeconds(0.5f);
        yield return PassShown("Level001", "01_level001_pass");
        yield return WaitScene("Level002", 8f, "Level001 過關後進入 Level002");

        yield return LevelChecks("Level002");
        One<LevelCompletion>().Complete();
        yield return new WaitForSeconds(0.5f);
        yield return PassShown("Level002", "02_level002_pass");
        yield return WaitScene("Level003", 8f, "Level002 過關後進入 Level003");

        yield return LevelChecks("Level003");
        var level03 = One<Level03Controller>();
        var blow = One<QuestFogBlow>();
        yield return new WaitForSeconds(blow.delay + 1.5f);
        var hintText = One<QuestHint>().text.text;
        Check("Level003：不吹氣霧不會散，牆上提示吹氣", level03.State == Level03State.Fogged && hintText == blow.blowHelp && blow.mic != null,
            $"{level03.State}，霧 {One<FogController>().Density:0.00}，提示「{hintText.Replace("\n", " ")}」，{blow.Mode}");
        yield return Shot("03_level003_blow_hint");
        var fogShader = blow.fogRenderer != null ? blow.fogRenderer.sharedMaterial.shader.name : "沒有";
        Check("Level003：霧用 Quest 版著色器（從吹氣點散開）", fogShader == "ShadowDust/Wall Fog Quest", fogShader);

        // 吹氣強度要線性：小口吹 1 秒、大口吹 1 秒，霧減少的量大約差一倍（霧到 0.6 看到壁畫後照樣能吹）
        var fogCtl = One<FogController>();
        float d0 = fogCtl.Density;
        blow.simulatedBlow = 0.3f; // 代替對著麥克風小口吹
        yield return new WaitForSeconds(1f);
        float d1 = fogCtl.Density;
        yield return Shot("03_level003_soft_blow");
        blow.simulatedBlow = 0.6f; // 大口吹
        yield return new WaitForSeconds(1f);
        float d2 = fogCtl.Density;
        float soft = d0 - d1, strong = d1 - d2, ratio = strong / Mathf.Max(1e-3f, soft);
        Check("Level003：吹越大霧散越快（線性），還沒散完", soft > 0.05f && ratio > 1.4f && ratio < 2.8f && d2 > 0f,
            $"小口 -{soft:0.00}，大口 -{strong:0.00}，比例 {ratio:0.00}，霧 {d2:0.00}，吹氣點 {blow.BlowPoint}");
        yield return Shot("03_level003_strong_blow");

        blow.simulatedBlow = 1f; // 代替對著麥克風用力吹
        float t = 0f;
        while (level03.State == Level03State.Fogged && t < 10f) { t += Time.deltaTime; yield return null; }
        blow.simulatedBlow = 0f;
        Check("Level003：吹氣後霧散開，看到壁畫", level03.State != Level03State.Fogged, $"{t:0.0} 秒後 {level03.State}，霧 {One<FogController>().Density:0.00}");
        yield return Shot("03_level003_mural");
        One<LevelCompletion>().Complete();
        yield return new WaitForSeconds(0.5f);
        yield return PassShown("Level003", "03_level003_pass");
        yield return WaitScene("Ending", 8f, "Level003 過關後進入結局");

        yield return new WaitForSeconds(1f);
        yield return Shot("04_ending");
        One<QuestFakeHands>().FreezeBothHands = true;
        yield return WaitScene("00. MainMenu", 8f, "結局：舉起雙手回到主選單");
        yield return SceneMenu();

        File.WriteAllText(Path.Combine(dir, "result.json"), $"{{\"pass\":{pass},\"total\":{total},\"checks\":[{json}]}}");
        Debug.Log($"[QuestFlowTest] {pass}/{total} 通過 → {dir}");
        Application.Quit(pass == total ? 0 : 1);
    }

    private IEnumerator LevelChecks(string level)
    {
        var fake = One<QuestFakeHands>();
        if (fake != null) fake.FreezeBothHands = true;
        yield return new WaitForSeconds(1.5f);
        yield return new WaitForEndOfFrame();
        var source = One<QuestHandSource>();
        var projector = One<ShadowHandProjector>();
        var shadow = One<ShadowHand3D>();
        var rig = One<QuestRig>();
        Check($"{level}：沒有 MediaPipe，相機在頭盔架裡", One<MediaPipeHandSource>() == null && rig != null && Camera.main.transform.parent == rig.transform, "");
        Check($"{level}：兩隻手都追蹤到", source != null && source.HandCount == 2 && projector.TrackedHands == 2,
            source == null ? "沒有 QuestHandSource" : $"來源 {source.HandCount}，手模型 {projector.TrackedHands}");
        // Level001 用手影碰撞體推東西；Level002、003 的碰撞體在原場景就關掉，改看掌心投影和手勢
        if (shadow != null && shadow.enabled)
            Check($"{level}：手影建出碰撞體", shadow.BoxCount > 0, $"{shadow.BoxCount} 個");
        var dual = One<DualHandShadowInteractor>();
        if (dual != null)
            Check($"{level}：兩隻手的影子都投到牆上", dual.BothTracked && dual.Left.Position != dual.Right.Position, $"左 {dual.Left.Position}，右 {dual.Right.Position}，雙手距離比 {dual.DistanceRatio:0.00}");
        var gesture = One<HandGestureDetector>();
        if (gesture != null)
            Check($"{level}：兩隻手的掌心投到壁畫上", gesture.Left.IsAvailable && gesture.Right.IsAvailable,
                $"左 {gesture.Left.PalmPosition} {gesture.Left.Gesture}，右 {gesture.Right.PalmPosition} {gesture.Right.Gesture}");
        yield return Shot(level.ToLower());
    }

    /// <summary>右下角選場景：在視野右下、用指尖從前面戳下去會展開，字放得進按鈕，戳第二關就跳過去。</summary>
    private IEnumerator SceneMenu()
    {
        // 雙手還舉著，先關掉舉手開始，免得又自己進 Level001
        var raise = One<QuestRaiseHands>();
        if (raise != null) raise.enabled = false;
        yield return new WaitForSeconds(1f);
        var menu = One<QuestSceneMenu>();
        if (menu == null) { Check("右下角選場景：選單存在", false, "沒有 QuestSceneMenu"); yield break; }
        Vector3 v = Camera.main.WorldToViewportPoint(menu.Button(0).position);
        Check("右下角選場景：按鈕在視野右下角", v.z > 0f && v.x > 0.6f && v.x < 0.98f && v.y > 0.02f && v.y < 0.4f, $"畫面位置 ({v.x:0.00}, {v.y:0.00})，距離 {v.z:0.00}");

        // 指尖從按鈕前面 2 公分戳到後面 0.5 公分
        Vector3 Front(int i, float z) => menu.Button(i).TransformPoint(new Vector3(0f, 0f, z));
        menu.Poke(2, Front(0, -0.02f));
        int hit = menu.Poke(2, Front(0, 0.005f));
        yield return null;
        Check("右下角選場景：戳「場景」展開", hit == 0 && menu.Open && menu.Count == 6, $"按到 {hit}，展開 {menu.Open}，共 {menu.Count} 顆");
        bool fit = true;
        string sizes = "";
        for (int i = 0; i < menu.Count; i++)
        {
            Bounds t = menu.Label(i).GetComponent<Renderer>().bounds, b = menu.Back(i).bounds;
            Vector3 tl = menu.Button(i).InverseTransformVector(t.size), bl = menu.Button(i).InverseTransformVector(b.size);
            fit &= Mathf.Abs(tl.x) < Mathf.Abs(bl.x) && Mathf.Abs(tl.y) < Mathf.Abs(bl.y);
            sizes += $"{menu.Label(i).text} {Mathf.Abs(tl.x) * 100f:0.0}x{Mathf.Abs(tl.y) * 100f:0.0}cm ";
        }
        Check("右下角選場景：每個字都在按鈕裡", fit, sizes);
        // 從旁邊滑過去不算按
        menu.Poke(2, menu.Button(3).TransformPoint(new Vector3(0.2f, 0f, 0.01f)));
        int slide = menu.Poke(2, Front(3, 0.01f));
        Check("右下角選場景：手從旁邊滑過去不會按到", slide == -1 && SceneManager.GetActiveScene().name == "00. MainMenu", $"按到 {slide}");
        yield return Shot("05_scene_menu");

        menu.Poke(2, Front(3, -0.02f));
        menu.Poke(2, Front(3, 0.005f));
        yield return WaitScene("Level002", 5f, "右下角選場景：戳「第二關」跳到 Level002");
        Check("右下角選場景：跳關後關卡順序接得上", LevelManager.Instance != null && LevelManager.Instance.CurrentLevelIndex == 1,
            LevelManager.Instance == null ? "沒有 LevelManager" : "CurrentLevelIndex " + LevelManager.Instance.CurrentLevelIndex);
        yield return new WaitForSeconds(1f);
        yield return Shot("05_scene_menu_level002");
    }

    private IEnumerator PassShown(string level, string shot)
    {
        var message = One<QuestWallMessage>();
        Check($"{level}：牆上寫 PASS", message != null && message.text.text == "PASS", message == null ? "沒有 QuestWallMessage" : $"「{message.text.text}」");
        yield return Shot(shot);
    }

    private IEnumerator WaitScene(string scene, float timeout, string name)
    {
        float t = 0f;
        while (SceneManager.GetActiveScene().name != scene && t < timeout) { t += Time.unscaledDeltaTime; yield return null; }
        Check(name, SceneManager.GetActiveScene().name == scene, $"{t:0.0} 秒，現在是 {SceneManager.GetActiveScene().name}");
        yield return new WaitForSeconds(0.2f);
    }

    private IEnumerator Shot(string name)
    {
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
    }

    private void Check(string name, bool ok, string detail)
    {
        total++;
        if (ok) pass++;
        if (json.Length > 0) json.Append(',');
        json.Append($"{{\"name\":\"{name}\",\"pass\":{(ok ? "true" : "false")},\"detail\":\"{detail?.Replace("\"", "'")}\"}}");
        Debug.Log($"[QuestFlowTest] {(ok ? "PASS" : "FAIL")} {name}：{detail}");
    }
}
