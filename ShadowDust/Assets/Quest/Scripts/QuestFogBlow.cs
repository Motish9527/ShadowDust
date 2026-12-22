using System.IO;
using System.Text;
using ShadowDust.DustBox;
using ShadowDust.ShadowCubes;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

/// <summary>
/// Level003 等著吹散霧氣時，對著頭盔吹氣就會吹霧（Quest 3 的麥克風在頭盔前方底部，離嘴巴很近）。
/// 吹氣強度跟音量成正比：比環境噪音高 onsetDb 開始算，再高 rangeDb 到滿，中間是直線，沒有門檻開關。
/// 頻譜平坦度只用來把講話的強度壓低，不會整個擋掉，所以小口吹也會動。
/// 強度再經過起落平滑（attack／release）變成「氣息」，吹得越大霧散得越快，停下來氣息慢慢收掉。
/// 霧用 Quest 版著色器 ShadowDust/Wall Fog Quest：從頭對著牆的那一點先散開、正在吹時往外推開。
/// 麥克風沒有權限或開不起來時，退回舊做法：看到手就自己吹，關卡不會卡住。只在 Quest 場景裡用。
/// </summary>
public class QuestFogBlow : MonoBehaviour
{
    private static readonly int BlowPosId = Shader.PropertyToID("_BlowPos");
    private static readonly int RadiusId = Shader.PropertyToID("_Radius");
    private static readonly int GustId = Shader.PropertyToID("_Gust");
    private static readonly int PushId = Shader.PropertyToID("_Push");

    public Level03Controller level;
    public FogController fog;
    [Tooltip("霧的 Renderer（FogController 用的那個），材質要用 ShadowDust/Wall Fog Quest")]
    public Renderer fogRenderer;
    public HandGestureDetector hands;
    [Tooltip("吹氣偵測；沒有就直接用看到手自動吹")]
    public MicBlowDetector mic;
    [Tooltip("牆上的提示文字，等著吹氣時顯示 blowHelp")]
    public QuestHint hint;
    [TextArea] public string blowHelp = "對著頭盔下方吹氣\n把霧吹散";
    [Tooltip("進入要吹霧的階段後，等幾秒才開始吹，讓玩家先看到霧")]
    public float delay = 2f;
    [Tooltip("麥克風幾秒內還沒開起來，就改成看到手自動吹")]
    public float micTimeout = 8f;

    [Header("吹氣強度（直線）")]
    [Tooltip("比環境噪音高幾 dB 開始算吹氣")]
    public float onsetDb = 4f;
    [Tooltip("從開始算到滿強度之間差幾 dB；越大越線性、越不容易一吹就滿")]
    public float rangeDb = 36f;
    [Tooltip("強度乘上這個倍數再進霧，大於 1 更好吹")]
    public float gain = 1.3f;
    [Tooltip("頻譜平坦度低於 x 當作講話、高於 y 當作吹氣")]
    public Vector2 flatness = new Vector2(0.04f, 0.14f);
    [Tooltip("像講話的聲音保留多少強度（0 完全不算）")]
    [Range(0f, 1f)] public float speechKeep = 0.3f;
    [Tooltip("氣息變大的時間常數（秒）")]
    public float attack = 0.08f;
    [Tooltip("氣息收掉的時間常數（秒），越大停下來越慢收")]
    public float release = 0.45f;
    [Tooltip("氣息低於這個值就當作沒在吹，霧才會開始倒數恢復")]
    public float silence = 0.02f;

    [Header("霧的樣子")]
    [Tooltip("滿強度吹的時候，霧被往外推多遠（公尺）")]
    public float pushMax = 1.4f;
    [Tooltip("推開的時間常數（秒）")]
    public float pushRise = 0.5f;
    [Tooltip("停下來霧流回來的時間常數（秒）")]
    public float pushFall = 2.5f;
    [Tooltip("吹氣點跟著頭移動的時間常數（秒）")]
    public float aimSmoothing = 0.25f;

    [Header("測試")]
    [Tooltip("大於等於 0 時不讀麥克風，直接用這個值當吹氣強度（自動測試用）")]
    public float simulatedBlow = -1f;

    /// <summary>目前的吹霧方式，寫在 log 裡方便看頭盔上用的是哪一種。</summary>
    public string Mode { get; private set; } = "麥克風";
    public bool UsingFallback { get; private set; }
    /// <summary>麥克風換算出來、還沒平滑的強度 0～1。</summary>
    public float Level { get; private set; }
    /// <summary>平滑後送進霧的氣息 0～1。</summary>
    public float Breath { get; private set; }
    /// <summary>吹氣點（牆上的世界座標 xy）。</summary>
    public Vector2 BlowPoint { get; private set; }

    private Level03State lastState;
    private float stateTime;
    private float startTime;
    private float nextLog;
    private float push;
    private bool aimed;
    private bool muralCleared;
    private MaterialPropertyBlock block;
    private StreamWriter csv;
    private float csvTime;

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

    /// <summary>麥克風讀數換成 0～1 的強度：dB 直線對應，像講話的壓低但不歸零。門檻跟著右下角設定的靈敏度調。</summary>
    private float MicLevel()
    {
        if (mic == null || !mic.Running) return 0f;
        float above = mic.Db - mic.NoiseFloorDb - Mathf.Max(0.5f, onsetDb + QuestMicSensitivity.OnsetShiftDb);
        float level = Mathf.Clamp01(above / Mathf.Max(1f, rangeDb));
        float t = Mathf.Clamp01((mic.Flatness - flatness.x) / Mathf.Max(1e-3f, flatness.y - flatness.x));
        float blowLike = t * t * (3f - 2f * t);
        return level * Mathf.Lerp(speechKeep, 1f, blowLike);
    }

    private void Update()
    {
        if (level.State != lastState)
        {
            lastState = level.State;
            stateTime = 0f;
            muralCleared = false;
        }
        stateTime += Time.deltaTime;
        float dt = Time.deltaTime;

        if (!UsingFallback && simulatedBlow < 0f && mic != null && !mic.Running && Time.time - startTime > micTimeout)
            UseFallback(mic.enabled ? $"麥克風開不起來：{mic.Status}" : "等不到麥克風權限");

        // 等著吹霧的階段才顯示提示；其他階段（看到壁畫之後、擦名字時）照樣可以吹，霧降到 0.6 看得到牆以後還能繼續吹散
        bool waitingForBlow = level.State == Level03State.Fogged || level.State == Level03State.QuestionHidden;
        // 看壁畫時霧吹散一次就不再聽吹氣：環境音常被算成小小的吹氣，會讓霧永遠等不到「停止吹氣」、長不回來，關卡就卡住
        if (level.State == Level03State.MuralRevealed && fog.Density <= 0f) muralCleared = true;
        bool active = level.State != Level03State.Completed && !(waitingForBlow && stateTime < delay) && !muralCleared;
        bool showHelp = waitingForBlow && stateTime >= delay;

        float target = 0f;
        if (active)
        {
            if (UsingFallback)
            {
                bool handSeen = hands == null || hands.Left.IsAvailable || hands.Right.IsAvailable;
                target = waitingForBlow && handSeen ? 1f : 0f; // 自動吹只在等吹霧的時候，不然霧永遠回不來
            }
            else
            {
                Level = simulatedBlow >= 0f ? simulatedBlow : MicLevel();
                target = Mathf.Clamp01(Level * gain * QuestMicSensitivity.GainScale);
            }
        }
        else Level = 0f;

        float tau = target > Breath ? attack : release;
        Breath += (target - Breath) * (1f - Mathf.Exp(-dt / Mathf.Max(1e-3f, tau)));
        if (target <= 0f && Breath < silence) Breath = 0f;
        fog.SetExternalBlow(Breath >= silence ? Breath : 0f);

        float pushTarget = Breath * pushMax;
        float pushTau = pushTarget > push ? pushRise : pushFall;
        push += (pushTarget - push) * (1f - Mathf.Exp(-dt / Mathf.Max(1e-3f, pushTau)));

        if (hint != null) hint.overrideText = showHelp && !UsingFallback ? blowHelp : "";

        WriteDebug(active, dt);
    }

    private void LateUpdate()
    {
        // FogController 在 Update 裡整塊覆寫 PropertyBlock，所以這裡在它之後補上 Quest 版的參數
        if (fogRenderer == null) return;
        Bounds b = fogRenderer.bounds;
        Vector2 center = new Vector2(b.center.x, b.center.y);
        Vector2 aim = center;
        var cam = Camera.main;
        if (cam != null)
        {
            Vector3 o = cam.transform.position, d = cam.transform.forward;
            if (Mathf.Abs(d.z) > 0.1f)
            {
                float t = (b.center.z - o.z) / d.z;
                if (t > 0f)
                {
                    Vector3 hit = o + d * t;
                    aim = new Vector2(Mathf.Clamp(hit.x, b.min.x, b.max.x), Mathf.Clamp(hit.y, b.min.y, b.max.y));
                }
            }
        }
        BlowPoint = aimed ? Vector2.Lerp(BlowPoint, aim, 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(1e-3f, aimSmoothing))) : aim;
        aimed = true;

        block ??= new MaterialPropertyBlock();
        fogRenderer.GetPropertyBlock(block);
        block.SetVector(BlowPosId, new Vector4(BlowPoint.x, BlowPoint.y, 0f, 0f));
        block.SetFloat(RadiusId, new Vector2(b.extents.x, b.extents.y).magnitude * 1.4f);
        block.SetFloat(GustId, Breath);
        block.SetFloat(PushId, push);
        fogRenderer.SetPropertyBlock(block);
    }

    /// <summary>頭盔上調參數用：等吹氣時每 0.2 秒記一行 log，並把每一格寫進 persistentDataPath/fogblow_*.csv。</summary>
    private void WriteDebug(bool active, float dt)
    {
        if (!active || mic == null || !mic.Running)
        {
            if (csv != null) { csv.Flush(); csv.Dispose(); csv = null; }
            return;
        }
        if (csv == null)
        {
            string path = Path.Combine(Application.persistentDataPath, $"fogblow_{System.DateTime.Now:yyyyMMdd_HHmmss}.csv");
            csv = new StreamWriter(path, false, new UTF8Encoding(false));
            csv.WriteLine("t,db,floor_db,flatness,level,breath,density,push");
            csvTime = 0f;
            Debug.Log($"[QuestFogBlow] 讀數寫到 {path}");
        }
        csvTime += dt;
        csv.WriteLine($"{csvTime:0.000},{mic.Db:0.0},{mic.NoiseFloorDb:0.0},{mic.Flatness:0.000},{Level:0.000},{Breath:0.000},{fog.Density:0.000},{push:0.00}");
        if (Time.time >= nextLog)
        {
            nextLog = Time.time + 0.2f;
            csv.Flush();
            Debug.Log($"[QuestFogBlow] 靈敏度 {QuestMicSensitivity.Value}，音量 {mic.Db:0} dB，環境 {mic.NoiseFloorDb:0} dB，平坦度 {mic.Flatness:0.00}，強度 {Level:0.00}，氣息 {Breath:0.00}，霧 {fog.Density:0.00}");
        }
    }

    private void OnDestroy()
    {
        if (csv != null) { csv.Flush(); csv.Dispose(); csv = null; }
    }
}
