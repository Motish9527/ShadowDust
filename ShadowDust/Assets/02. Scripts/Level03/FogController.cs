using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 整間墓室的濃霧（Unity 內建的場景霧，Exp2）：進到 Level003 時伸手不見五指，持續吹氣會散開，
/// 停止吹氣一段時間後慢慢恢復；完全吹散就一點霧都不留。霧只遮住視線，不影響擦除、書寫與觸手。
/// 開始擦字後由 Level03Controller 呼叫 Dissipate，霧散光、不再回來（濃霧會連手一起蓋掉，擦字時看不到）。
/// 這個物件擺在牆面前：霧的濃淡照「從鏡頭到牆的距離」換算，PC（離牆約 18 公尺）和頭盔（約 12 公尺）用同一組設定。
/// 場景的 Lighting 設定也要開著 Fog（Exponential Squared），打包時才不會把霧的著色器變體拿掉。
/// 自訂著色器要加 multi_compile_fog 才會被霧蓋住；提示文字、選單、游標刻意不加，在霧裡照樣看得到。
/// </summary>
public class FogController : MonoBehaviour
{
    // Exp2 霧：物體剩下的顏色比例 = exp(-(距離 × 濃度)²)；剩 5% 就算看不到
    private static readonly float HiddenFactor = Mathf.Sqrt(-Mathf.Log(0.05f));

    [Header("Look")]
    [SerializeField, Tooltip("霧的顏色；不受燈光影響，轉場變暗時由 LevelArcTransition 壓暗")]
    private Color fogColor = new Color(0.85f, 0.85f, 0.83f);
    [SerializeField, Min(0.05f), Tooltip("霧最濃時能看多遠（公尺），再遠就完全看不到；比手還近就是伸手不見五指")]
    private float coveredVisibility = 1.5f;
    [SerializeField, Range(0.05f, 0.95f), Tooltip("霧剛好淡到 Level03Controller 判定看見牆時，牆面透出幾成")]
    private float revealClarity = 0.35f;

    [Header("Timing")]
    [SerializeField, Min(0.01f), Tooltip("全力吹氣幾秒可以完全吹散")]
    private float clearDuration = 2f;
    [SerializeField, Min(0f), Tooltip("停止吹氣後，幾秒內霧氣不會恢復")]
    private float holdDuration = 7f;
    [SerializeField, Min(0.01f), Tooltip("從完全散開到完全恢復要幾秒")]
    private float recoverDuration = 4f;

    [Header("Blow Input")]
    [SerializeField, Tooltip("測試用：按住模擬持續吹氣")]
    private KeyCode blowKey = KeyCode.F;

    [Header("Events")]
    [SerializeField, Tooltip("霧氣完全散開時觸發")]
    private UnityEvent onCleared = new UnityEvent();
    [SerializeField, Tooltip("霧氣完全遮住壁畫時觸發；進入場景時不會觸發")]
    private UnityEvent onCovered = new UnityEvent();

    private float externalBlow;
    private float timeSinceBlow;
    private bool isDissipating;
    private Camera tintedCamera;
    private Color cameraBackground;

    /// <summary>霧氣濃度，1 為完全遮住，0 為完全吹散（沒有霧）。</summary>
    public float Density { get; private set; } = 1f;

    /// <summary>目前的吹氣強度，0～1。</summary>
    public float BlowStrength { get; private set; }

    /// <summary>已經呼叫過 Dissipate：霧自己散光，不再回來。</summary>
    public bool IsDissipating => isDissipating;

    /// <summary>停止吹氣後，離開始恢復還有幾秒。</summary>
    public float TimeUntilRecovery => Mathf.Max(0f, holdDuration - timeSinceBlow);

    /// <summary>濃度降到多少算看見牆；由 Level03Controller 照它的判定設定，霧在這時剛好讓牆透出 revealClarity。</summary>
    public float RevealDensity { get; set; } = 0.6f;

    /// <summary>霧是否已經進到房間；開場轉場換布景之前關著，看得到上一關。</summary>
    public bool Shown { get; set; } = true;

    /// <summary>霧色亮度，1 為原色；轉場熄燈時調暗。</summary>
    public float Brightness { get; set; } = 1f;

    /// <summary>現在的霧色（含亮度），飄在空中的霧團也用這個顏色。</summary>
    public Color CurrentColor => new Color(fogColor.r * Brightness, fogColor.g * Brightness, fogColor.b * Brightness, 1f);

    public UnityEvent OnCleared => onCleared;
    public UnityEvent OnCovered => onCovered;

    /// <summary>
    /// 外部吹氣輸入（麥克風或感測器），0～1。數值會一直維持到下次呼叫，所以停止吹氣時要傳入 0。
    /// </summary>
    public void SetExternalBlow(float strength)
    {
        externalBlow = Mathf.Clamp01(strength);
    }

    /// <summary>讓霧氣自行散開，而且不再恢復。</summary>
    public void Dissipate()
    {
        isDissipating = true;
    }

    private void Update()
    {
        float key = Input.GetKey(blowKey) ? 1f : 0f;
        Step(Time.deltaTime, Mathf.Max(key, externalBlow));
    }

    // 轉場在 Update 裡移動鏡頭、在 LateUpdate 調暗，霧放到最後才算
    private void LateUpdate()
    {
        ApplyToScene();
    }

    // 不在這裡關掉 RenderSettings.fog：結束 Play 時也會呼叫，關掉的霧要是被存回場景，打包時霧的著色器變體會被拿掉
    private void OnDisable()
    {
        RestoreCamera();
    }

    private void Step(float deltaTime, float blow)
    {
        BlowStrength = blow;
        float previous = Density;

        if (isDissipating)
            blow = 1f;

        if (blow > 0f)
        {
            timeSinceBlow = 0f;
            Density = Mathf.MoveTowards(Density, 0f, blow * deltaTime / clearDuration);
        }
        else
        {
            timeSinceBlow += deltaTime;
            if (timeSinceBlow >= holdDuration)
                Density = Mathf.MoveTowards(Density, 1f, deltaTime / recoverDuration);
        }

        if (Density <= 0f && previous > 0f)
        {
            Debug.Log("Fog Cleared");
            onCleared.Invoke();
        }
        else if (Density >= 1f && previous < 1f)
        {
            Debug.Log("Fog Covered");
            onCovered.Invoke();
        }
    }

    private void ApplyToScene()
    {
        Camera camera = Camera.main;
        if (camera != tintedCamera)
            RestoreCamera();

        if (!Shown || Density <= 0f)
        {
            RenderSettings.fog = false;
            RestoreCamera();
            return;
        }

        float wallDistance = camera != null
            ? Mathf.Max(1f, Mathf.Abs(Vector3.Dot(camera.transform.position - transform.position, transform.forward)))
            : 15f;

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = FogDensity(wallDistance);
        RenderSettings.fogColor = CurrentColor;

        // 霧到無限遠就是霧色，房間沒蓋到的地方（背景）也要是霧色，不然濃霧裡會露出暗洞
        if (camera != null && camera.clearFlags == CameraClearFlags.SolidColor)
        {
            if (tintedCamera == null)
            {
                tintedCamera = camera;
                cameraBackground = camera.backgroundColor;
            }
            camera.backgroundColor = CurrentColor;
        }
    }

    /// <summary>
    /// 濃度 1 → RevealDensity：能見距離從 coveredVisibility 拉遠到牆面透出 revealClarity（對數內插，霧退得比較均勻）；
    /// RevealDensity → 0：直線淡到完全沒有霧。
    /// Exp2 霧：牆面剩下的比例 = exp(-(距離 × 濃度)²)，所以濃度 = √(-ln 比例) / 距離。
    /// </summary>
    private float FogDensity(float wallDistance)
    {
        float covered = HiddenFactor / coveredVisibility;
        float reveal = Mathf.Sqrt(-Mathf.Log(revealClarity)) / wallDistance;
        float split = Mathf.Clamp(RevealDensity, 0.01f, 0.99f);

        return Density >= split
            ? LogLerp(reveal, covered, (Density - split) / (1f - split))
            : reveal * (Density / split);
    }

    private static float LogLerp(float a, float b, float t)
    {
        return a * Mathf.Pow(b / a, Mathf.Clamp01(t));
    }

    private void RestoreCamera()
    {
        if (tintedCamera != null)
            tintedCamera.backgroundColor = cameraBackground;
        tintedCamera = null;
    }
}
