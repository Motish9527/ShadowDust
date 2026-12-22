using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 示範三牆面上的霧板（第三關本身用 FogController 的整間房濃霧）：持續吹氣會散開，停止吹氣一段時間後慢慢恢復。
/// 霧氣只遮住視線，不影響擦除、書寫與觸手。
/// </summary>
public class DemoFogController : MonoBehaviour
{
    private static readonly int DensityId = Shader.PropertyToID("_Density");
    private static readonly int FlowId = Shader.PropertyToID("_Flow");

    [SerializeField, Tooltip("材質需使用 ShadowDust/Demo Fog")]
    private Renderer fogRenderer;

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

    [Header("Flow")]
    [SerializeField, Min(0f), Tooltip("平常霧氣流動的速度")]
    private float driftSpeed = 0.06f;
    [SerializeField, Min(0f), Tooltip("吹氣時增加的流動速度")]
    private float blowFlowSpeed = 0.6f;

    [Header("Events")]
    [SerializeField, Tooltip("霧氣完全散開時觸發")]
    private UnityEvent onCleared = new UnityEvent();
    [SerializeField, Tooltip("霧氣完全遮住壁畫時觸發；進入場景時不會觸發")]
    private UnityEvent onCovered = new UnityEvent();

    private MaterialPropertyBlock properties;
    private float externalBlow;
    private float timeSinceBlow;
    private float flow;
    private bool isDissipating;

    /// <summary>霧氣濃度，1 為完全遮住，0 為完全散開。</summary>
    public float Density { get; private set; } = 1f;

    /// <summary>目前的吹氣強度，0～1。</summary>
    public float BlowStrength { get; private set; }

    /// <summary>停止吹氣後，離開始恢復還有幾秒。</summary>
    public float TimeUntilRecovery => Mathf.Max(0f, holdDuration - timeSinceBlow);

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

    private void Start()
    {
        if (fogRenderer == null)
        {
            Debug.LogError("DemoFogController 沒有指定 Fog Renderer。", this);
            enabled = false;
            return;
        }

        ApplyToRenderer();
    }

    private void Update()
    {
        float key = Input.GetKey(blowKey) ? 1f : 0f;
        Step(Time.deltaTime, Mathf.Max(key, externalBlow));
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

        flow += (driftSpeed + blowFlowSpeed * blow) * deltaTime;
        ApplyToRenderer();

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

    private void ApplyToRenderer()
    {
        if (properties == null)
            properties = new MaterialPropertyBlock();

        fogRenderer.enabled = Density > 0f;
        properties.SetFloat(DensityId, Density);
        properties.SetFloat(FlowId, flow);
        fogRenderer.SetPropertyBlock(properties);
    }
}
