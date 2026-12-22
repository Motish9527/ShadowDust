using ShadowDust.ShadowCubes;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Hands;

/// <summary>
/// 充氣校準（沒有壓力感測器時，讓人來判斷鬆緊）。只在主選單、Arduino 有接上、允許充氣時可以用。
/// 操作員在電腦鍵盤上操作，玩家在頭盔裡看得到同樣的提示：
///   F5      開始校準（校準中再按一次是取消）
///   1. 氣囊放乾淨、接回去、戴到玩家手臂上 → N（送 z：Arduino 的充氣量歸零）
///   2. 按住 I，或玩家捏住右手拇指和食指 → 打氣；放開就停。可以分好幾次，沒有時間上限 → 剛好就按 N 存起來
///   3. 拔管把氣放掉、接回去 → N（送 z），完成
///   Backspace（沒在校準時）清除校準，回到沒校準（束縛時累積最多 10 秒）
/// 按住期間每 0.1 秒送一次 c，Arduino 0.3 秒沒收到就自己停泵，所以 Unity 當掉、USB 拔掉也會停。
/// 校準好的毫秒數存在 ArduinoLink.AirCalMs（送 K 給 Arduino）：之後束縛（b）期間一直打氣，這位玩家累積不超過這麼久。
/// 不需要放進場景：遊戲一開始就自動建立。
/// </summary>
public class ArduinoAirCalibration : MonoBehaviour
{
    const string MainMenuScene = "00. MainMenu";
    const KeyCode StartKey = KeyCode.F5, PumpKey = KeyCode.I, NextKey = KeyCode.N, ClearKey = KeyCode.Backspace;
    const float KeepAliveSeconds = 0.1f;
    // 拇指尖和食指尖的距離（公尺，頭盔追蹤空間，沒放大）：小於 PinchOn 算捏住，大於 PinchOff 才算放開
    const float PinchOn = 0.02f, PinchOff = 0.035f;

    enum Step { Off, Empty, Pump, Deflate }

    static ArduinoAirCalibration instance;

    /// <summary>正在校準（給其他程式看，例如不要在這時候開始遊戲）。</summary>
    public static bool Active => instance != null && instance.step != Step.Off;

    Step step;
    bool saved;            // Deflate：這次有存起來（false 是取消的，氣囊裡可能還有氣）
    bool holding;          // 正在按住打氣
    bool needRelease;      // Arduino 拒絕打氣，或剛進這一步時還按著：要先放開再按
    bool pinching;
    float pressedAt;
    float nextKeepAlive;
    int usedAtPress;
    string notice = "";
    float noticeUntil;
    MainMenuController menu;
    QuestHandSource hands;
    TextMesh vrText;
    GUIStyle style;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        var go = new GameObject("Arduino Air Calibration");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ArduinoAirCalibration>();
    }

    void Awake()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        ArduinoLink.EventReceived += OnArduinoEvent;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        ArduinoLink.EventReceived -= OnArduinoEvent;
        Release();
        if (instance == this) instance = null;
    }

    void OnApplicationFocus(bool focused)
    {
        if (!focused) Release(); // 視窗切走時鍵盤放開的訊號收不到，直接停
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        menu = FindAnyObjectByType<MainMenuController>();
        hands = FindAnyObjectByType<QuestHandSource>();
        if (scene.name != MainMenuScene) Cancel("離開主選單");
    }

    bool InMainMenu => SceneManager.GetActiveScene().name == MainMenuScene && (menu == null || !menu.IsStarting);

    /// <summary>不能校準的原因；可以時是 null。</summary>
    string Unavailable()
    {
        if (!InMainMenu) return "只能在主選單校準";
        if (!ArduinoLink.Connected) return "Arduino 沒接上";
        if (!ArduinoLink.CalSupported) return "板子上的程式太舊，重燒 shadow_rope 才能校準";
        if (ArduinoLink.NoAir) return "設定是「不充氣」";
        if (ArduinoLink.Binding) return "Arduino 正在束縛";
        return null;
    }

    void Update()
    {
        // 放氣那一步不用 Arduino 也能做（拔管是人做的），只有離開主選單才結束；其他步驟條件不對就停
        if (step == Step.Deflate ? !InMainMenu : step != Step.Off && Unavailable() != null)
            Cancel(Unavailable() ?? "離開主選單");

        if (step == Step.Off)
        {
            if (InMainMenu && Input.GetKeyDown(StartKey))
            {
                if (Unavailable() is string reason) Notice("不能校準：" + reason);
                else Begin();
            }
            else if (InMainMenu && Input.GetKeyDown(ClearKey) && ArduinoLink.AirCalMs > 0)
            {
                ArduinoLink.AirCalMs = 0;
                Notice("已清除充氣校準：回到束縛時累積最多 10 秒");
            }
            UpdateVrText();
            return;
        }

        if (Input.GetKeyDown(StartKey) && step != Step.Deflate) // 放氣那一步不能跳過，要按 N 確認放完
        {
            Cancel("操作員取消");
            UpdateVrText();
            return;
        }

        switch (step)
        {
            case Step.Empty:
                if (Input.GetKeyDown(NextKey))
                {
                    ArduinoLink.Send('z'); // 氣囊是空的：Arduino 的充氣量和校準累積都歸零
                    step = Step.Pump;
                    needRelease = true;    // 剛才按著的鍵或捏著的手不算
                    Debug.Log("[ArduinoAirCalibration] 氣囊是空的，開始打氣");
                }
                break;

            case Step.Pump:
                UpdatePump();
                if (!holding && Input.GetKeyDown(NextKey))
                {
                    if (ArduinoLink.CalUsedMs <= 0)
                    {
                        Notice("還沒打氣：按住 I（或捏住右手）打氣");
                        break;
                    }
                    ArduinoLink.AirCalMs = ArduinoLink.CalUsedMs;
                    saved = true;
                    step = Step.Deflate;
                    Debug.Log($"[ArduinoAirCalibration] 存起來：這位玩家充氣 {ArduinoLink.AirCalMs} 毫秒");
                }
                break;

            case Step.Deflate:
                if (Input.GetKeyDown(NextKey))
                {
                    ArduinoLink.Send('z'); // 氣已經放掉：充氣量歸零，遊戲裡才會照校準的時間打
                    step = Step.Off;
                    Notice(saved ? $"充氣校準完成：{ArduinoLink.AirCalMs / 1000f:0.0} 秒" : "已取消校準，沒有存");
                    Debug.Log("[ArduinoAirCalibration] 氣囊已放氣，校準結束");
                }
                break;
        }
        UpdateVrText();
    }

    void Begin()
    {
        step = Step.Empty;
        saved = false;
        Debug.Log("[ArduinoAirCalibration] 開始充氣校準");
    }

    /// <summary>中途停止：先停泵。已經打了氣就要求先放氣，不然下一個玩家的氣囊是鼓的。</summary>
    void Cancel(string why)
    {
        if (step == Step.Off) return;
        Release();
        bool airInside = step == Step.Pump && ArduinoLink.CalUsedMs > 0 || step == Step.Deflate;
        Debug.Log($"[ArduinoAirCalibration] 停止校準：{why}");
        if (airInside && step != Step.Deflate && InMainMenu)
        {
            step = Step.Deflate; // 還在主選單：照樣要放氣，saved 維持原樣
            Notice($"停止校準（{why}）：氣囊裡有氣，先放掉");
            return;
        }
        step = Step.Off;
        Notice($"停止校準（{why}）" + (airInside ? "：氣囊裡可能還有氣，記得放掉" : ""));
    }

    void UpdatePump()
    {
        bool want = Input.GetKey(PumpKey) || Pinching();
        if (!want) needRelease = false;
        if (needRelease) want = false;

        if (want && !holding)
        {
            holding = true;
            pressedAt = Time.unscaledTime;
            usedAtPress = ArduinoLink.CalUsedMs;
            nextKeepAlive = 0f;
            Debug.Log($"[ArduinoAirCalibration] 按住打氣（已累積 {usedAtPress} 毫秒）");
        }
        else if (!want && holding)
        {
            Release();
        }

        if (holding && Time.unscaledTime >= nextKeepAlive)
        {
            nextKeepAlive = Time.unscaledTime + KeepAliveSeconds;
            ArduinoLink.SendText("c", quiet: true);
        }
    }

    /// <summary>放開：馬上送 o 停泵（不等 Arduino 0.3 秒逾時）。</summary>
    void Release()
    {
        if (!holding) return;
        holding = false;
        ArduinoLink.Send('o');
        Debug.Log("[ArduinoAirCalibration] 放開，停止打氣");
    }

    void OnArduinoEvent(string name)
    {
        if (step != Step.Pump) return;
        if (name == "AIRLOCK" || name == "AIRWAIT")
        {
            Release();
            needRelease = true;
            Notice(name == "AIRLOCK" ? "Arduino 拒絕打氣（氣泵鎖住或出錯），輸入 z 再試" : "Arduino 還在歸零或放氣，等一下再按");
        }
    }

    /// <summary>右手拇指尖和食指尖捏在一起（頭盔的手部追蹤；沒有頭盔時永遠是 false）。</summary>
    bool Pinching()
    {
        var hand = hands != null ? hands.GetHand(false) : null;
        if (hand == null) { pinching = false; return false; }
        float d = Vector3.Distance(hand[XRHandJointID.ThumbTip].position, hand[XRHandJointID.IndexTip].position);
        if (pinching ? d > PinchOff : d < PinchOn) pinching = !pinching;
        return pinching;
    }

    /// <summary>估計目前累積打了多久：按住時用 Unity 這邊的時間往上加，放開後用 Arduino 回報的實際值。</summary>
    float UsedSeconds()
    {
        int ms = ArduinoLink.CalUsedMs;
        if (holding && ArduinoLink.Pumping)
            ms = Mathf.Max(ms, usedAtPress + Mathf.RoundToInt((Time.unscaledTime - pressedAt) * 1000f));
        return ms / 1000f;
    }

    void Notice(string text)
    {
        notice = text;
        noticeUntil = Time.unscaledTime + 6f;
        Debug.Log("[ArduinoAirCalibration] " + text);
    }

    /// <summary>給操作員看的完整說明（電腦螢幕）。</summary>
    string OperatorText()
    {
        switch (step)
        {
            case Step.Empty:
                return "充氣校準 1/3\n氣囊放乾淨、接回去，戴到玩家手臂上。好了按 N\n（F5 取消）";
            case Step.Pump:
                string state = holding ? (ArduinoLink.Pumping ? "打氣中…放開就停" : "等 Arduino 開始打氣…") : "按住 I（或玩家捏住右手拇指和食指）打氣，剛好就放開";
                return $"充氣校準 2/3　已打 {UsedSeconds():0.0} 秒\n{state}\n可以分好幾次打。鬆緊剛好就按 N 存起來（F5 取消）";
            case Step.Deflate:
                return (saved ? $"充氣校準 3/3　已存 {ArduinoLink.AirCalMs / 1000f:0.0} 秒\n" : "充氣校準：沒有存\n")
                       + "拔管把氣放掉、接回去，放完按 N";
        }
        if (!InMainMenu) return null;
        string current = ArduinoLink.AirCalMs > 0 ? $"已校準 {ArduinoLink.AirCalMs / 1000f:0.0} 秒（Backspace 清除）" : "沒校準（束縛時累積最多 10 秒）";
        string why = Unavailable();
        return why == null ? $"充氣：{current}　按 F5 校準" : $"充氣：{current}　（{why}）";
    }

    /// <summary>給玩家看的簡短說明（頭盔裡）。</summary>
    string PlayerText()
    {
        switch (step)
        {
            case Step.Empty: return "充氣校準\n請工作人員幫你戴好氣囊";
            case Step.Pump:
                return $"捏住右手拇指和食指打氣\n覺得剛好就放開　{UsedSeconds():0.0} 秒";
            case Step.Deflate: return "校準好了\n請工作人員幫你放氣";
        }
        return null;
    }

    void UpdateVrText()
    {
        string text = PlayerText();
        var cam = Camera.main;
        if (text == null || cam == null || hands == null)
        {
            if (vrText != null) vrText.gameObject.SetActive(false);
            return;
        }
        if (vrText == null)
        {
            var go = new GameObject("Air Calibration Text");
            DontDestroyOnLoad(go);
            vrText = go.AddComponent<TextMesh>();
            vrText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            go.GetComponent<MeshRenderer>().sharedMaterial = vrText.font.material;
            vrText.anchor = TextAnchor.MiddleCenter;
            vrText.alignment = TextAlignment.Center;
            vrText.fontSize = 64;
            vrText.characterSize = 0.025f;
            vrText.color = new Color(0.95f, 0.8f, 0.5f);
        }
        vrText.gameObject.SetActive(true);
        if (vrText.text != text) vrText.text = text;
        // 在視線前方偏下（主選單舉手的提示在正中間），慢慢跟著頭轉
        var t = cam.transform;
        Vector3 forward = Vector3.ProjectOnPlane(t.forward, Vector3.up);
        if (forward.sqrMagnitude < 1e-4f) forward = Vector3.ProjectOnPlane(t.up, Vector3.up);
        forward.Normalize();
        Vector3 target = t.position + forward * 2.5f + Vector3.down * 0.7f;
        var tr = vrText.transform;
        float k = 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime);
        tr.position = Vector3.Lerp(tr.position, target, tr.position == Vector3.zero ? 1f : k);
        tr.rotation = Quaternion.Slerp(tr.rotation, Quaternion.LookRotation(forward, Vector3.up), k);
    }

    void OnGUI()
    {
        string text = OperatorText();
        bool showNotice = Time.unscaledTime < noticeUntil && notice.Length > 0;
        if (text == null && !showNotice) return;
        if (showNotice) text = text == null ? notice : text + "\n" + notice;

        if (style == null)
        {
            style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, wordWrap = true, richText = false };
            style.normal.textColor = Color.white;
            style.padding = new RectOffset(12, 12, 8, 8);
        }
        style.fontSize = Mathf.Max(14, Mathf.RoundToInt(Screen.height * (step == Step.Off ? 0.022f : 0.03f)));
        float width = Mathf.Min(Screen.width - 20f, Screen.height * (step == Step.Off ? 1.1f : 1.3f));
        float height = style.CalcHeight(new GUIContent(text), width);
        var area = new Rect(10f, 10f, width, height);
        var previous = GUI.color;
        GUI.color = step == Step.Off ? new Color(1f, 1f, 1f, 0.75f) : Color.white;
        GUI.Box(area, text, style);
        GUI.color = previous;
    }
}
