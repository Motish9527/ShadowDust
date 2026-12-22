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
    private bool air; // -questair：跟 -questarduino 一起用，照預設「會充氣」跑。接真板子會真的打氣，只給假板子用
    private bool arduino; // -questarduino：有接 Arduino（拉繩），一起檢查指令和回報。會真的拉繩，不充氣

    private void Awake()
    {
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-questflowtest") dir = args[i + 1];
        foreach (var a in args)
            if (a == "-questarduino") arduino = true;
            else if (a == "-questair") air = true;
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
        QuestMicSensitivity.Value = QuestMicSensitivity.Default; // Mac 上 PlayerPrefs 會留到下一次，從預設開始
        yield return new WaitForSeconds(1f);
        var rig = One<QuestRig>();
        Check("主選單：相機在頭盔架裡", rig != null && Camera.main != null && Camera.main.transform.parent == rig.transform, rig == null ? "沒有 QuestRig" : Camera.main.transform.parent?.name);
        var fake = One<QuestFakeHands>();
        Check("主選單：假的手部追蹤有啟動", fake != null && fake.Running, fake == null ? "沒有 QuestFakeHands" : "Running " + fake.Running);
        yield return Shot("00_menu");
        PlayerPrefs.DeleteKey("ArduinoNoAir2");
        Check("Arduino：沒設定過時預設會充氣", !ArduinoLink.NoAir && ArduinoLink.CanBind, $"不充氣 {ArduinoLink.NoAir}");
        ArduinoLink.NoAir = !air; // 除了 -questair，測試不充氣
        if (arduino) yield return ArduinoMenu();
        // 兩隻手看得到但放低（眼睛下方 50 公分以上），不能開始遊戲
        fake.FreezeBothHands = true;
        fake.Offset = new Vector3(0f, -0.5f, 0f);
        yield return new WaitForSeconds(2.5f);
        var raise0 = One<QuestRaiseHands>();
        var menuCut = One<QuestCutscene>();
        bool menuStarted = menuCut != null && menuCut.director != null && menuCut.director.state == UnityEngine.Playables.PlayState.Playing;
        Check("主選單：手看得到但放低，不會開始", raise0 != null && raise0.Held == 0f && !menuStarted && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "00. MainMenu",
            raise0 == null ? "沒有 QuestRaiseHands" : $"累計 {raise0.Held:0.0} 秒，開場在播 {menuStarted}，手 {QuestRaiseHands.Describe(One<QuestHandSource>(), Camera.main.transform)}");
        fake.Offset = Raised; // 重播的手大約在胸口，往上抬到眼前
        yield return new WaitForSeconds(0.2f);
        Check("主選單：雙手舉到眼前才算", QuestRaiseHands.BothUp(One<QuestHandSource>(), Camera.main.transform),
            QuestRaiseHands.Describe(One<QuestHandSource>(), Camera.main.transform));
        yield return Opening(fake);
        if (arduino)
            Check("Arduino：開場跌倒時送 j（猛拉一下）", Sent("j"), SentList());

        yield return Demo();

        // Level001 從棺木醒來的運鏡：手放下看一段，再雙手舉起跳過（換場景後假手是新的一份）
        fake = One<QuestFakeHands>();
        fake.FreezeBothHands = false;
        fake.ShowHands = false;
        var intro = One<Level01Intro>();
        var cut = One<QuestCutscene>();
        yield return new WaitForSeconds(2.5f);
        Check("Level001：醒來運鏡在播，頭盔架跟著運鏡", intro != null && intro.IsPlaying && cut != null && cut.Following,
            intro == null ? "沒有 Level01Intro" : $"播放 {intro.IsPlaying}，跟著 {(cut != null && cut.Following)}，眼前暗 {(cut != null ? cut.Darkness : -1f):0.00}");
        yield return Shot("01_level001_intro");
        var introRig = One<QuestRig>();
        fake.ShowHands = true;
        fake.FreezeBothHands = true;
        fake.Offset = Raised;
        float waited = 0f;
        while (intro != null && intro.IsPlaying && waited < 6f) { waited += Time.deltaTime; yield return null; }
        yield return new WaitForSeconds(1f);
        var spot = introRig.customSpot ? introRig.headPosition : introRig.settings.questHeadPosition;
        Check("Level001：雙手舉起跳過運鏡，回到玩的位置", intro != null && !intro.IsPlaying && !cut.Following && Vector3.Distance(Camera.main.transform.position, spot) < 0.05f,
            $"{waited:0.0} 秒，頭 {Camera.main.transform.position}，預定 {spot}，大小 {introRig.transform.localScale.x}");
        if (arduino)
            Check("Arduino：醒來時送 t（慢慢收緊），跳過後送 r（放鬆）", Sent("t") && logs.FindLastIndex(l => l.StartsWith("[ArduinoLink] 送出 r")) > logs.FindLastIndex(l => l.StartsWith("[ArduinoLink] 送出 t")), SentList());

        fake.Offset = Vector3.zero;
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
        yield return WaitScene("Tutorial002", 8f, "Level001 過關後進入第二關的示範");
        yield return SecondDemo();

        yield return ArcTransition("Level002");
        yield return LevelChecks("Level002");
        One<LevelCompletion>().Complete();
        yield return new WaitForSeconds(0.5f);
        yield return PassShown("Level002", "02_level002_pass");
        yield return WaitScene("Tutorial003", 8f, "Level002 過關後進入第三關的示範");
        yield return ThirdDemo();

        yield return ArcTransition("Level003");
        yield return LevelChecks("Level003");
        var level03 = One<Level03Controller>();
        var blow = One<QuestFogBlow>();
        yield return new WaitForSeconds(blow.delay + 1.5f);
        var hintText = One<QuestHint>().text.text;
        Check("Level003：不吹氣霧不會散，牆上提示吹氣", level03.State == Level03State.Fogged && hintText == blow.blowHelp && blow.mic != null,
            $"{level03.State}，霧 {One<FogController>().Density:0.00}，提示「{hintText.Replace("\n", " ")}」，{blow.Mode}");
        yield return Shot("03_level003_blow_hint");
        // 霧最濃時伸手不見五指：手在頭前約 3 公尺（handScale 7），Exp2 霧在那裡要剩不到 5%
        float handFog = Mathf.Exp(-Mathf.Pow(3f * RenderSettings.fogDensity, 2f));
        Check("Level003：整間房的濃霧，伸手不見五指", RenderSettings.fog && RenderSettings.fogMode == FogMode.ExponentialSquared && handFog < 0.05f,
            $"霧 {(RenderSettings.fog ? "開" : "關")}，{RenderSettings.fogMode}，濃度 {RenderSettings.fogDensity:0.000}，3 公尺外剩 {handFog:P0}");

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
            $"小口 -{soft:0.00}，大口 -{strong:0.00}，比例 {ratio:0.00}，霧 {d2:0.00}");
        yield return Shot("03_level003_strong_blow");

        blow.simulatedBlow = 1f; // 代替對著麥克風用力吹
        float t = 0f;
        while (level03.State == Level03State.Fogged && t < 10f) { t += Time.deltaTime; yield return null; }
        blow.simulatedBlow = 0f;
        Check("Level003：吹氣後霧散開，看到壁畫", level03.State != Level03State.Fogged, $"{t:0.0} 秒後 {level03.State}，霧 {One<FogController>().Density:0.00}");
        yield return Shot("03_level003_mural");
        if (arduino) yield return ArduinoGrab();

        // 頭盔麥克風的環境音常被算成小小的吹氣，沒辦法要求玩家安靜 7 秒；霧還是要長回來，換成問題後再吹一次
        blow.simulatedBlow = 0.15f;
        t = 0f;
        while (level03.State != Level03State.QuestionHidden && t < 45f) { t += Time.deltaTime; yield return null; }
        Check("Level003：一直有環境音，第二次霧還是會長回來", level03.State == Level03State.QuestionHidden && fogCtl.Density >= 0.99f,
            $"{t:0.0} 秒後 {level03.State}，霧 {fogCtl.Density:0.00}");
        yield return Shot("03_level003_second_fog");
        blow.simulatedBlow = 1f;
        t = 0f;
        while (level03.State == Level03State.QuestionHidden && t < 10f) { t += Time.deltaTime; yield return null; }
        blow.simulatedBlow = 0f;
        Check("Level003：第二次霧吹散後開始擦字", level03.State == Level03State.Erasing, $"{t:0.0} 秒後 {level03.State}，霧 {fogCtl.Density:0.00}");
        yield return Shot("03_level003_question");
        One<LevelCompletion>().Complete();
        yield return new WaitForSeconds(0.5f);
        yield return PassShown("Level003", "03_level003_pass");
        yield return WaitScene("Ending", 8f, "Level003 過關後進入結局");

        yield return new WaitForSeconds(1f);
        yield return Shot("04_ending");
        var endFake = One<QuestFakeHands>();
        endFake.FreezeBothHands = true;
        endFake.Offset = new Vector3(0f, -0.5f, 0f);
        yield return new WaitForSeconds(1f);
        endFake.Offset = Raised;
        yield return WaitScene("00. MainMenu", 8f, "結局：舉起雙手回到主選單");
        yield return SceneMenu();

        File.WriteAllText(Path.Combine(dir, "result.json"), $"{{\"pass\":{pass},\"total\":{total},\"checks\":[{json}]}}");
        Debug.Log($"[QuestFlowTest] {pass}/{total} 通過 → {dir}");
        Application.Quit(pass == total ? 0 : 1);
    }

    /// <summary>主選單舉手：播開場（頭盔架跟著運鏡走、眼皮變暗），手放下看一段，再雙手舉起跳過，進 Level001。</summary>
    private IEnumerator Opening(QuestFakeHands fake)
    {
        var menu = One<MainMenuController>();
        var cut = One<QuestCutscene>();
        if (menu == null || cut == null)
        {
            Check("主選單：有開場演出", false, $"MainMenuController {menu != null}，QuestCutscene {cut != null}");
            yield return WaitScene("Tutorial001", 8f, "主選單：舉起雙手進入示範");
            yield break;
        }
        float t = 0f;
        while (!(cut.director != null && cut.director.state == UnityEngine.Playables.PlayState.Playing) && t < 6f) { t += Time.deltaTime; yield return null; }
        Check("主選單：舉起雙手開始播開場", cut.director != null && cut.director.state == UnityEngine.Playables.PlayState.Playing, $"{t:0.0} 秒");
        // 開場只有 11 秒左右：先收手 1.5 秒，再讓手放低看得到 3 秒（不能跳過），最後舉到眼前跳過
        fake.FreezeBothHands = false;
        fake.ShowHands = false;
        yield return new WaitForSeconds(1.5f);
        Check("開場：頭盔架跟著運鏡走", cut.Following && Vector3.Distance(Camera.main.transform.position, cut.shot.position) < 0.05f,
            $"跟著 {cut.Following}，眼睛 {Camera.main.transform.position}，運鏡 {cut.shot.position}");
        yield return Shot("00_opening_walk");
        fake.ShowHands = true;
        fake.FreezeBothHands = true;
        fake.Offset = new Vector3(0f, -0.5f, 0f);
        float darkest = 0f;
        for (float w = 0f; w < cut.skipHoldSeconds + 1f; w += Time.deltaTime) { darkest = Mathf.Max(darkest, cut.Darkness); yield return null; }
        bool stillPlaying = cut != null && cut.director != null && cut.director.state == UnityEngine.Playables.PlayState.Playing;
        Check("開場：手看得到但放低，不會跳過", stillPlaying && cut.SkipHeld == 0f,
            $"還在播 {stillPlaying}，累計 {(cut != null ? cut.SkipHeld : -1f):0.0} 秒，播到 {(cut != null && cut.director != null ? cut.director.time : -1):0.0}/{(cut != null && cut.director != null ? cut.director.duration : -1):0.0} 秒，手 {QuestRaiseHands.Describe(One<QuestHandSource>(), Camera.main.transform)}");
        yield return Shot("00_opening_later");
        Check("開場：眼皮黑幕跟著 Timeline 變暗", darkest > 0.2f || cut.director.time < cut.director.duration * 0.5, $"最暗 {darkest:0.00}，播到 {cut.director.time:0.0}/{cut.director.duration:0.0} 秒");
        fake.Offset = Raised;
        yield return WaitScene("Tutorial001", cut.skipHoldSeconds + 6f, "開場：雙手舉起跳過，進示範");
    }

    // 重播的手掌心大約在眼睛下方 42 公分（胸口），往上 35 公分才是「舉到眼前」
    private static readonly Vector3 Raised = new Vector3(0f, 0.35f, 0f);

    /// <summary>第一關前的示範：碎片掉下來，示範的手捏起來拼回壁畫，不用玩家動手，演完自動進 Level001。</summary>
    private IEnumerator Demo()
    {
        var fake = One<QuestFakeHands>();
        var demo = One<PuzzleDemo>();
        var piece = One<PuzzleCube>();
        if (demo == null || piece == null)
        {
            Check("示範：場景有示範流程", false, $"PuzzleDemo {demo != null}，PuzzleCube {piece != null}");
            yield break;
        }

        fake.FreezeBothHands = false;
        fake.ShowHands = false;
        yield return WaitStep(demo, PuzzleDemoStep.RaiseHand, 8f, "示範：碎片掉下來，示範的手出現");
        Check("示範：碎片離開缺口", !piece.isSnapped && Vector3.Distance(piece.transform.position, piece.targetSlot.position) > 1f, $"碎片 {piece.transform.position}");
        yield return new WaitForSeconds(2.2f);
        yield return Shot("01_demo_hand");
        yield return WaitStep(demo, PuzzleDemoStep.Carry, 8f, "示範：捏住碎片");
        yield return new WaitForSeconds(1.4f);
        yield return Shot("01_demo_carry");
        yield return WaitStep(demo, PuzzleDemoStep.Restored, 6f, "示範：碎片拼回壁畫");
        yield return Shot("01_demo_restored");
        yield return WaitScene("Level001", 12f, "示範：演完自動進 Level001");
    }

    /// <summary>第二關前的示範：捧起小鳥，碰牆掉回去，再走中間、碰印記開門、帶到終點，演完自動進 Level002。</summary>
    private IEnumerator SecondDemo()
    {
        var fake = One<QuestFakeHands>();
        var demo = One<BirdDemo>();
        var bird = One<BirdController>();
        var gate = One<GateController>();
        if (demo == null || bird == null || gate == null)
        {
            Check("示範二：場景有示範流程", false, $"BirdDemo {demo != null}，BirdController {bird != null}，GateController {gate != null}");
            yield break;
        }

        fake.FreezeBothHands = false;
        fake.ShowHands = false;
        yield return WaitStep(demo, BirdDemoStep.Carry, 14f, "示範二：雙手捧起小鳥");
        Check("示範二：小鳥真的被捧著", bird.IsHeld, bird.State.ToString());
        yield return Shot("02_demo_carry");
        yield return WaitStep(demo, BirdDemoStep.HitWall, 8f, "示範二：碰到牆");
        Check("示範二：小鳥因為碰牆掉落", demo.ShowedWallHit, $"{bird.State}，碰牆 {bird.HitWall}");
        yield return new WaitForSeconds(0.3f);
        yield return Shot("02_demo_wall");
        yield return WaitStep(demo, BirdDemoStep.Mark, 16f, "示範二：走中間到印記");
        Check("示範二：石門打開，小鳥還捧著", gate.IsOpen && bird.IsHeld, $"石門開 {gate.IsOpen}，{bird.State}");
        yield return Shot("02_demo_mark");
        yield return WaitStep(demo, BirdDemoStep.Leaving, 12f, "示範二：帶到終點");
        Check("示範二：小鳥停在終點", bird.State == BirdState.Completed, bird.State.ToString());
        yield return WaitScene("Level002", 8f, "示範二：演完自動進 Level002");
    }

    /// <summary>第三關前的示範：吹散霧、霧飄回來再吹、手掌擦掉錯字、食指寫字，演完自動進 Level003。</summary>
    private IEnumerator ThirdDemo()
    {
        var fake = One<QuestFakeHands>();
        var demo = One<WriteDemo>();
        if (demo == null)
        {
            Check("示範三：場景有示範流程", false, "沒有 WriteDemo");
            yield break;
        }

        fake.FreezeBothHands = false;
        fake.ShowHands = false;
        yield return WaitStep(demo, WriteDemoStep.Blow, 8f, "示範三：開始吹氣");
        Check("示範三：一開始霧遮住牆，沒有開麥克風", demo.FogDensity >= 1f && One<QuestFogBlow>() == null, $"霧 {demo.FogDensity:0.00}，QuestFogBlow {One<QuestFogBlow>() != null}");
        yield return new WaitForSeconds(2f);
        yield return Shot("03_demo_blow");
        yield return WaitStep(demo, WriteDemoStep.FogReturns, 8f, "示範三：霧吹開一半");
        float blown = demo.FogDensity;
        yield return WaitStep(demo, WriteDemoStep.BlowAgain, 6f, "示範三：再吹一次");
        Check("示範三：停下來霧會飄回來", demo.FogDensity > blown + 0.05f, $"{blown:0.00} → {demo.FogDensity:0.00}");
        yield return WaitStep(demo, WriteDemoStep.Erase, 10f, "示範三：霧吹散，開始擦字");
        yield return WaitStep(demo, WriteDemoStep.Struggle, 12f, "示範三：被觸手抓住");
        Check("示範三：手真的被抓住", demo.IsGrabbed, "抓住 " + demo.IsGrabbed);
        yield return new WaitForSeconds(0.6f);
        yield return Shot("03_demo_tentacle");
        yield return WaitStep(demo, WriteDemoStep.EraseAgain, 8f, "示範三：甩手掙脫");
        Check("示範三：真的掙脫了", demo.ShowedEscape && !demo.IsGrabbed, $"掙脫 {demo.ShowedEscape}，還抓著 {demo.IsGrabbed}");
        yield return new WaitForSeconds(1.8f);
        yield return Shot("03_demo_erase");
        yield return WaitStep(demo, WriteDemoStep.Write, 10f, "示範三：擦完開始寫字");        Check("示範三：錯字真的擦掉了", demo.Erase.IsComplete, $"擦掉 {demo.Erase.Progress:0.00}");
        yield return new WaitForSeconds(5f);
        yield return Shot("03_demo_write");
        yield return WaitStep(demo, WriteDemoStep.Done, 16f, "示範三：寫完");
        Check("示範三：每一畫都寫完", demo.Writing.IsComplete, $"{demo.Writing.CompletedStrokes} / {demo.Writing.StrokeCount} 畫");
        yield return WaitScene("Level003", 12f, "示範三：演完自動進 Level003");
    }

    private IEnumerator WaitStep(WriteDemo demo, WriteDemoStep step, float timeout, string name)
    {
        float t = 0f;
        while (demo.Step != step && t < timeout) { t += Time.deltaTime; yield return null; }
        Check(name, demo.Step == step, $"{t:0.0} 秒，現在是 {demo.Step}");
    }

    private IEnumerator WaitStep(PuzzleDemo demo, PuzzleDemoStep step, float timeout, string name)
    {
        float t = 0f;
        while (demo.Step != step && t < timeout) { t += Time.deltaTime; yield return null; }
        Check(name, demo.Step == step, $"{t:0.0} 秒，現在是 {demo.Step}");
    }

    private IEnumerator WaitStep(BirdDemo demo, BirdDemoStep step, float timeout, string name)
    {
        float t = 0f;
        while (demo.Step != step && t < timeout) { t += Time.deltaTime; yield return null; }
        Check(name, demo.Step == step, $"{t:0.0} 秒，現在是 {demo.Step}");
    }
    private bool Sent(string command) => logs.Exists(l => l.StartsWith("[ArduinoLink] 送出 " + command));
    private string SentList() => string.Join(" ", logs.FindAll(l => l.StartsWith("[ArduinoLink] 送出")).ConvertAll(l => l.Substring(17)));

    /// <summary>主選單：Unity 自己開序列埠（或找到電腦中繼），收到 Arduino 回報，讀到 WIND_MS，送出 e、z。</summary>
    private IEnumerator ArduinoMenu()
    {
        float t = 0f;
        while (!(ArduinoLink.Connected && Sent("z")) && t < 8f) { t += Time.deltaTime; yield return null; }
        string how = ArduinoLink.SerialOpen ? "序列埠" : ArduinoLink.RelayFound ? "電腦中繼" : "沒接上";
        Check("Arduino：接上而且每 0.1 秒有回報", ArduinoLink.Connected, $"{how}，{t:0.0} 秒");
        Check("Arduino：主選單送 e（全部解除）和 z（換下一位玩家）", Sent("e") && Sent("z"), SentList());
        t = 0f;
        while (!logs.Exists(l => l.Contains("WIND_MS=")) && t < 3f) { t += Time.deltaTime; yield return null; }
        Check("Arduino：讀到拉繩設定（回 ? 的 SET:）", logs.Exists(l => l.Contains("WIND_MS=")), $"WIND_MS {ArduinoLink.WindMs}");
    }

    /// <summary>Level003 看到壁畫後：觸手抓住手 → 送 b，Arduino 回報 BIND:1；沒甩手 10 秒後 Arduino 逾時（TIMEOUT）放鬆，觸手放開。</summary>
    private IEnumerator ArduinoGrab()
    {
        var fake = One<QuestFakeHands>();
        var attack = One<ShadowAttackController>();
        fake.ShowHands = true;
        fake.FreezeBothHands = true;
        fake.Offset = Vector3.zero;
        float t = 0f;
        while (attack.State != AttackState.Holding && t < 20f) { t += Time.deltaTime; yield return null; }
        Check("Level003：觸手抓住一隻手", attack.State == AttackState.Holding, $"{t:0.0} 秒後 {attack.State}");
        if (attack.State != AttackState.Holding) yield break;
        float w = 0f;
        if (!ArduinoLink.CanBind)
        {
            yield return Shot("03_level003_grab");
            while (attack.State == AttackState.Holding && w < 8f) { w += Time.deltaTime; yield return null; }
            Check("不充氣：抓住時沒有送 b、沒有束縛，觸手自己放開", !Sent("b") && !ArduinoLink.Binding && attack.State != AttackState.Holding && w < 5f,
                $"{w:0.0} 秒後 {attack.State}，BIND {ArduinoLink.Binding}，送出：{SentList()}");
            yield break;
        }
        while (!ArduinoLink.Binding && w < 2f) { w += Time.deltaTime; yield return null; }
        Check("Arduino：抓住時送 b，Arduino 回報拉繩中（BIND:1）；氣泵鎖住才送", Sent("b") && ArduinoLink.Binding && (ArduinoLink.PumpLocked || !ArduinoLink.NoAir), $"氣泵鎖住 {ArduinoLink.PumpLocked}，{SentList()}，BIND {ArduinoLink.Binding}，{w:0.0} 秒");
        yield return Shot("03_level003_grab");
        w = 0f;
        while (attack.State == AttackState.Holding && w < 16f) { w += Time.deltaTime; yield return null; }
        bool timeout = logs.Exists(l => l.Contains("Arduino 事件 TIMEOUT") || l.Contains("Arduino 事件 ESCAPE"));
        yield return new WaitForSeconds(0.5f);
        Check("Arduino：沒甩手時 Arduino 逾時放鬆，觸手跟著放開", timeout && attack.State != AttackState.Holding && !ArduinoLink.Binding,
            $"{w:0.0} 秒，事件 {timeout}，{attack.State}，BIND {ArduinoLink.Binding}，拉繩全鬆 {ArduinoLink.Loose}");
    }

    /// <summary>進 Level002、Level003 的弧形轉場：頭盔架跟著運鏡轉，手放低不跳過，雙手舉到眼前跳過，回到這一關玩的位置。</summary>
    private IEnumerator ArcTransition(string level)
    {
        var fake = One<QuestFakeHands>();
        var arc = One<LevelArcTransition>();
        var cut = One<QuestCutscene>();
        if (arc == null || cut == null) { Check($"{level}：有弧形轉場", false, $"LevelArcTransition {arc != null}，QuestCutscene {cut != null}"); yield break; }
        fake.FreezeBothHands = true;
        fake.Offset = new Vector3(0f, -0.5f, 0f);
        yield return new WaitForSeconds(0.8f);
        Check($"{level}：弧形轉場在播，頭盔架跟著運鏡", arc.IsPlaying && cut.Following && cut.SkipHeld == 0f,
            $"播放 {arc.IsPlaying}，跟著 {cut.Following}，累計 {cut.SkipHeld:0.0} 秒");
        yield return Shot(level.ToLower() + "_arc");
        var rig = One<QuestRig>();
        rig.Align(Vector3.zero, Quaternion.identity); // 模擬頭盔戴上後的對位剛好落在運鏡中
        yield return null;
        yield return new WaitForEndOfFrame();
        Check($"{level}：運鏡中頭盔架大小維持 1", cut.Following && Mathf.Approximately(rig.transform.localScale.x, cut.followScale), $"大小 {rig.transform.localScale.x}");
        fake.Offset = Raised;
        // 運鏡結束那一刻頭轉向旁邊 30 度，關卡不能跟著歪
        var eye = Camera.main.transform;
        Quaternion straight = eye.localRotation;
        float waited = 0f;
        while (cut.Following && waited < 10f)
        {
            eye.localRotation = Quaternion.Euler(0f, 30f, 0f) * straight;
            waited += Time.deltaTime;
            yield return null;
        }
        eye.localRotation = straight;
        yield return new WaitForSeconds(1f);
        float off = Mathf.DeltaAngle(rig.transform.eulerAngles.y, 0f);
        Check($"{level}：運鏡結束時看旁邊，牆和手不會歪", Mathf.Abs(off) < 1f, $"頭盔架偏 {off:0.0} 度（頭當時偏 30 度）");
        var spot = rig.customSpot ? rig.headPosition : rig.settings.questHeadPosition;
        Check($"{level}：轉場結束回到這一關玩的位置", !arc.IsPlaying && !cut.Following && Vector3.Distance(Camera.main.transform.position, spot) < 0.05f,
            $"{waited:0.0} 秒，頭 {Camera.main.transform.position}，預定 {spot}，大小 {rig.transform.localScale.x}");
        fake.Offset = Vector3.zero;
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

        // 玩家不能移動燈：雙手捏住一起移動，燈留在原位，牆上也沒有「移動燈」的說明
        if (fake != null)
        {
            Vector3 lamp = projector.spot.transform.position, offset = fake.Offset;
            fake.PinchLeft = fake.PinchRight = true;
            for (float t = 0f; t < 1.2f; t += Time.deltaTime)
            {
                fake.Offset = offset + new Vector3(0.1f * Mathf.Clamp01(t - 0.6f), 0f, 0f);
                yield return null;
            }
            float moved = Vector3.Distance(projector.spot.transform.position, lamp);
            string wall = One<QuestHint>().text.text;
            fake.PinchLeft = fake.PinchRight = false;
            fake.Offset = offset;
            Check($"{level}：雙手捏住移動，燈不會動，牆上沒有說明", moved < 1e-4f && !wall.Contains("移動燈"), $"移動 {moved:0.0000}，牆上「{wall}」");
            yield return new WaitForSeconds(0.3f);
        }
    }

    /// <summary>右下角設定：在視野右下、轉頭不會跟著走、戳開後可以調麥克風靈敏度、字放得進按鈕、戳第二關就跳過去。</summary>
    private IEnumerator SceneMenu()
    {
        // 雙手還舉著，先關掉舉手開始，免得又自己進 Level001
        var raise = One<QuestRaiseHands>();
        if (raise != null) raise.enabled = false;
        yield return new WaitForSeconds(1f);
        var menu = One<QuestSceneMenu>();
        if (menu == null) { Check("右下角設定：選單存在", false, "沒有 QuestSceneMenu"); yield break; }
        // 頭盔視野比 Mac 視窗寬，所以量角度：x = 往右幾度、y = 往上幾度、z = 離眼睛幾公尺
        Vector3 Aim(int i)
        {
            var eye = Camera.main.transform;
            Vector3 d = menu.Button(i).position - eye.position;
            Vector3 flat = Vector3.ProjectOnPlane(d, Vector3.up);
            return new Vector3(Vector3.SignedAngle(Vector3.ProjectOnPlane(eye.forward, Vector3.up), flat, Vector3.up),
                Mathf.Atan2(d.y, flat.magnitude) * Mathf.Rad2Deg, d.magnitude / eye.lossyScale.x);
        }
        Vector3 v = Aim(0);
        Check("右下角設定：按鈕在右下方、不在正前方，手搆得到，寫「設定」", v.x > 35f && v.x < 50f && v.y < -25f && v.y > -40f && v.z < 0.6f && menu.Label(0).text == "設定",
            $"往右 {v.x:0} 度、往下 {-v.y:0} 度，距離 {v.z:0.00} 公尺，字「{menu.Label(0).text}」");

        // 轉頭 40 度、低頭 20 度，設定要留在原地（面板掛在頭盔架上，主選單運鏡會帶著架子一起走，所以量相對頭盔架的位置）
        var cam = Camera.main.transform;
        Quaternion keep = cam.localRotation;
        Vector3 before = menu.transform.localPosition;
        int placements = menu.Placements;
        for (float t = 0f; t < 0.6f; t += Time.unscaledDeltaTime)
        {
            cam.localRotation = keep * Quaternion.Euler(20f, 40f, 0f);
            yield return null;
        }
        float moved = Vector3.Distance(before, menu.transform.localPosition);
        Vector3 turned = Camera.main.WorldToViewportPoint(menu.Button(0).position);
        Check("右下角設定：轉頭不會跟著轉", moved < 1e-4f && menu.Placements == placements,
            $"移動 {moved * 100f:0.000} cm，轉頭後畫面位置 ({turned.x:0.00}, {turned.y:0.00})");
        cam.localRotation = keep;
        yield return null;

        // 真人戴著時頭一直有小晃動，主選單的運鏡會讓頭盔架每一格跟著補償；指尖分好幾格慢慢戳，也要按得到
        {
            var cut = One<QuestCutscene>();
            var space = cam.parent;
            Vector3 headKeep = cam.localPosition;
            Vector3 rigStart = space.position;
            int steady = menu.Placements, pressed = -1;
            float rigMoved = 0f;
            Vector3 from = space.InverseTransformPoint(menu.Button(0).TransformPoint(new Vector3(0f, 0f, -0.03f)));
            Vector3 to = space.InverseTransformPoint(menu.Button(0).TransformPoint(new Vector3(0f, 0f, 0.01f)));
            for (int f = 0; f <= 12; f++)
            {
                cam.localPosition = headKeep + new Vector3(0.002f * Mathf.Sin(f * 1.3f), 0.002f * Mathf.Cos(f * 0.9f), 0f);
                yield return new WaitForEndOfFrame();
                rigMoved = Mathf.Max(rigMoved, Vector3.Distance(rigStart, space.position));
                int got = menu.Poke(2, space.TransformPoint(Vector3.Lerp(from, to, f / 12f)));
                if (got >= 0) pressed = got;
            }
            cam.localPosition = headKeep;
            yield return null;
            Check("右下角設定：主選單運鏡中、頭有小晃動，慢慢戳也按得到", cut != null && cut.Following && rigMoved > 1e-4f && pressed == QuestSceneMenu.ToggleIndex && menu.Open && menu.Placements == steady,
                $"運鏡中 {(cut != null && cut.Following)}，頭盔架移動 {rigMoved * 1000f:0.0} mm，按到 {pressed}，重新擺放 {menu.Placements - steady} 次");
            if (menu.Open) menu.Press(QuestSceneMenu.ToggleIndex); // 收回去，後面從收起的狀態測
            yield return null;
        }

        // 指尖從按鈕前面 2 公分戳到後面 0.5 公分
        Vector3 Front(int i, float z) => menu.Button(i).TransformPoint(new Vector3(0f, 0f, z));
        int Tap(int i) { menu.Poke(2, Front(i, -0.02f)); return menu.Poke(2, Front(i, 0.005f)); }
        int hit = Tap(QuestSceneMenu.ToggleIndex);
        yield return null;
        float nearest = 180f, farthest = 0f;
        for (int i = 0; i < menu.Count; i++) { Vector3 a = Aim(i); nearest = Mathf.Min(nearest, a.x); farthest = Mathf.Max(farthest, a.z); }
        Check("右下角設定：展開後也不擋正前方，最遠的按鈕搆得到", nearest > 35f && farthest < 0.65f, $"最靠中間的按鈕往右 {nearest:0} 度，最遠 {farthest:0.00} 公尺");
        int scenes = menu.Count - QuestSceneMenu.FirstScene;
        Check("右下角設定：戳「設定」展開", hit == 0 && menu.Open && scenes == 8 && menu.Label(0).text == "收起", $"按到 {hit}，展開 {menu.Open}，場景 {scenes} 個");
        bool fit = true;
        string sizes = "";
        for (int i = 0; i < menu.Count; i++)
        {
            Bounds t = menu.Label(i).GetComponent<Renderer>().bounds, b = menu.Back(i).bounds;
            Vector3 tl = menu.Button(i).InverseTransformVector(t.size), bl = menu.Button(i).InverseTransformVector(b.size);
            fit &= Mathf.Abs(tl.x) < Mathf.Abs(bl.x) && Mathf.Abs(tl.y) < Mathf.Abs(bl.y);
            sizes += $"{menu.Label(i).text} {Mathf.Abs(tl.x) * 100f:0.0}/{Mathf.Abs(bl.x) * 100f:0.0}cm ";
        }
        Check("右下角設定：每個字都在按鈕裡", fit, sizes);

        // 麥克風靈敏度：＋ 一次變 6，－ 兩次變 4，會存起來
        int start = QuestMicSensitivity.Value;
        int plus = Tap(QuestSceneMenu.PlusIndex);
        int afterPlus = QuestMicSensitivity.Value;
        string plusLabel = menu.Label(QuestSceneMenu.ValueIndex).text;
        Tap(QuestSceneMenu.MinusIndex);
        Tap(QuestSceneMenu.MinusIndex);
        int afterMinus = QuestMicSensitivity.Value;
        Check("右下角設定：＋／－ 調麥克風靈敏度", start == 5 && plus == QuestSceneMenu.PlusIndex && afterPlus == 6 && plusLabel == "靈敏度 6" && afterMinus == 4
            && PlayerPrefs.GetInt("QuestMicSensitivity", -1) == 4 && menu.Label(QuestSceneMenu.ValueIndex).text == "靈敏度 4",
            $"{start} → ＋ {afterPlus}（{plusLabel}）→ －－ {afterMinus}（{menu.Label(QuestSceneMenu.ValueIndex).text}）");
        QuestMicSensitivity.Value = 8;
        float g8 = QuestMicSensitivity.GainScale, o8 = QuestMicSensitivity.OnsetShiftDb;
        QuestMicSensitivity.Value = 2;
        float g2 = QuestMicSensitivity.GainScale;
        QuestMicSensitivity.Value = QuestMicSensitivity.Default;
        Check("右下角設定：靈敏度越高吹氣越容易推動霧", g8 > 1.8f && o8 < 0f && g2 < 0.6f, $"8 格強度 x{g8:0.00}、門檻 {o8:0.0} dB；2 格強度 x{g2:0.00}");

        // 充氣開關：從不充氣開始，戳一下變會充氣，再戳回來
        ArduinoLink.NoAir = true;
        menu.SendMessage("ShowAir");
        Check("右下角設定：看得到 Arduino 連線狀態，按了沒反應", menu.Label(QuestSceneMenu.StatusIndex).text == ArduinoLink.StatusText
            && Tap(QuestSceneMenu.StatusIndex) != QuestSceneMenu.StatusIndex && menu.Open, $"「{menu.Label(QuestSceneMenu.StatusIndex).text}」，連上 {ArduinoLink.Connected}");
        string air0 = menu.Label(QuestSceneMenu.AirIndex).text;
        Tap(QuestSceneMenu.AirIndex);
        bool airOn = !ArduinoLink.NoAir && menu.Label(QuestSceneMenu.AirIndex).text == "會充氣";
        Tap(QuestSceneMenu.AirIndex);
        Check("右下角設定：充氣開關可以切換", air0 == "不充氣" && airOn && ArduinoLink.NoAir, $"{air0} → 會充氣 {airOn} → 不充氣 {ArduinoLink.NoAir}");
        ArduinoLink.NoAir = true;

        // 從旁邊滑過去不算按
        int second = QuestSceneMenu.FirstScene + 4; // 主選單、示範一、第一關、示範二、第二關
        menu.Poke(2, menu.Button(second).TransformPoint(new Vector3(0.2f, 0f, 0.01f)));
        int slide = menu.Poke(2, Front(second, 0.01f));
        Check("右下角設定：手從旁邊滑過去不會按到", slide == -1 && SceneManager.GetActiveScene().name == "00. MainMenu", $"按到 {slide}");
        yield return Shot("05_scene_menu");

        Tap(second);
        yield return WaitScene("Level002", 5f, "右下角設定：戳「第二關」跳到 Level002");
        Check("右下角設定：跳關後關卡順序接得上", LevelManager.Instance != null && LevelManager.Instance.CurrentLevelIndex == 3,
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
