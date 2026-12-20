using ShadowDust.DustBox;
using ShadowDust.ShadowCubes;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

/// <summary>
/// Level003 等著吹散霧氣時，對著頭盔吹氣就會吹霧（Quest 3 的麥克風在頭盔前方底部，離嘴巴很近）。
/// 吹氣判斷沿用 DustBox 的 MicBlowDetector：音量比環境噪音高、頻譜平才算，講話不算。
/// 麥克風沒有權限或開不起來時，退回舊做法：看到手就自己吹，關卡不會卡住。只在 Quest 場景裡用。
/// </summary>
public class QuestFogBlow : MonoBehaviour
{
    public Level03Controller level;
    public FogController fog;
    public HandGestureDetector hands;
    [Tooltip("吹氣偵測；沒有就直接用看到手自動吹")]
    public MicBlowDetector mic;
    [Tooltip("牆上的提示文字，等著吹氣時顯示 blowHelp")]
    public QuestHint hint;
    [TextArea] public string blowHelp = "對著頭盔下方吹氣\n把霧吹散";
    [Tooltip("進入要吹霧的階段後，等幾秒才開始吹，讓玩家先看到霧")]
    public float delay = 2f;
    [Tooltip("吹氣強度超過這個值才算在吹（偵測器平滑後不會剛好歸零）")]
    public float threshold = 0.15f;
    [Tooltip("麥克風幾秒內還沒開起來，就改成看到手自動吹")]
    public float micTimeout = 8f;

    [Header("測試")]
    [Tooltip("大於等於 0 時不讀麥克風，直接用這個值當吹氣強度（自動測試用）")]
    public float simulatedBlow = -1f;

    /// <summary>目前的吹霧方式，寫在 log 裡方便看頭盔上用的是哪一種。</summary>
    public string Mode { get; private set; } = "麥克風";
    public bool UsingFallback { get; private set; }

    private Level03State lastState;
    private float stateTime;
    private float startTime;
    private float nextLog;

    private void Awake()
    {
        // 等拿到權限才讓偵測器開麥克風，所以先關著，免得它的 Start 在沒權限時就開
        if (mic != null) mic.enabled = false;
    }

    private void Start()
    {
        startTime = Time.time;
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-questflowtest") >= 0)
        {
            Mode = "自動測試（不開麥克風）";
            if (simulatedBlow < 0f) simulatedBlow = 0f;
            Debug.Log($"[QuestFogBlow] {Mode}");
            return;
        }
        if (mic == null)
        {
            UseFallback("場景裡沒有吹氣偵測");
            return;
        }
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!Permission.HasUserAuthorizedPermission(Permission.Microphone))
        {
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ => EnableMic();
            callbacks.PermissionDenied += _ => UseFallback("麥克風權限被拒");
            Permission.RequestUserPermission(Permission.Microphone, callbacks);
            Debug.Log("[QuestFogBlow] 請求麥克風權限");
            return;
        }
#endif
        EnableMic();
    }

    private void EnableMic()
    {
        if (UsingFallback) return;
        mic.enabled = true; // 偵測器的 Start 會開麥克風
        Debug.Log("[QuestFogBlow] 開麥克風");
    }

    private void UseFallback(string why)
    {
        if (UsingFallback) return;
        UsingFallback = true;
        Mode = $"看到手自動吹（{why}）";
        if (mic != null) mic.enabled = false;
        Debug.LogWarning($"[QuestFogBlow] {Mode}");
    }

    private void Update()
    {
        if (level.State != lastState)
        {
            lastState = level.State;
            stateTime = 0f;
        }
        stateTime += Time.deltaTime;

        if (!UsingFallback && simulatedBlow < 0f && mic != null && !mic.Running && Time.time - startTime > micTimeout)
            UseFallback(mic.enabled ? $"麥克風開不起來：{mic.Status}" : "等不到麥克風權限");

        bool waitingForBlow = level.State == Level03State.Fogged || level.State == Level03State.QuestionHidden;
        bool active = waitingForBlow && stateTime >= delay;

        float blow = 0f;
        if (active)
        {
            if (UsingFallback)
            {
                bool handSeen = hands == null || hands.Left.IsAvailable || hands.Right.IsAvailable;
                blow = handSeen ? 1f : 0f;
            }
            else
            {
                float strength = simulatedBlow >= 0f ? simulatedBlow : mic != null ? mic.Strength : 0f;
                blow = strength >= threshold ? strength : 0f;
            }
        }
        fog.SetExternalBlow(blow);

        if (hint != null) hint.overrideText = active && !UsingFallback ? blowHelp : "";

        // 頭盔上調門檻用：等吹氣的時候每秒記一次麥克風讀數
        if (active && mic != null && mic.Running && Time.time >= nextLog)
        {
            nextLog = Time.time + 1f;
            Debug.Log($"[QuestFogBlow] 音量 {mic.Db:0} dB，環境 {mic.NoiseFloorDb:0} dB，平坦度 {mic.Flatness:0.00}，強度 {mic.Strength:0.00}，霧 {fog.Density:0.00}");
        }
    }
}
