using UnityEngine;

/// <summary>
/// 名字寫完時發光：等完整名字淡入後，金光一口氣亮起，停一下，再降到柔和的光並持續呼吸。
/// 放在疊在名字上的發光平面（材質用 ShadowDust/Text Glow），由 StrokeWritingController 的 On Completed 呼叫 Play。
/// </summary>
[RequireComponent(typeof(Renderer))]
public class NameCompleteGlow : MonoBehaviour
{
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");

    [SerializeField, Min(0f), Tooltip("呼叫 Play 後等幾秒才亮；配合完整名字淡入的時間")]
    private float delay = 0.8f;
    [SerializeField, Min(0.01f), Tooltip("亮起要幾秒")]
    private float riseSeconds = 0.35f;
    [SerializeField, Min(0f), Tooltip("最亮時的亮度")]
    private float peakIntensity = 2.2f;
    [SerializeField, Min(0f), Tooltip("最亮維持幾秒")]
    private float holdSeconds = 0.3f;
    [SerializeField, Min(0.01f), Tooltip("從最亮降到持續的光要幾秒")]
    private float settleSeconds = 1.2f;
    [SerializeField, Min(0f), Tooltip("之後一直保持的亮度")]
    private float steadyIntensity = 0.9f;
    [SerializeField, Range(0f, 1f), Tooltip("持續發光時呼吸的幅度")]
    private float pulseAmount = 0.2f;
    [SerializeField, Min(0f), Tooltip("呼吸的速度")]
    private float pulseSpeed = 2.2f;

    private Renderer glow;
    private MaterialPropertyBlock properties;
    private float time = -1f; // 小於 0 表示還沒開始

    public bool IsPlaying => time >= 0f;

    private void Awake()
    {
        glow = GetComponent<Renderer>();
        properties = new MaterialPropertyBlock();
        SetIntensity(0f);
    }

    /// <summary>開始發光；已經在亮就不重來。</summary>
    public void Play()
    {
        if (!IsPlaying)
            time = 0f;
    }

    private void Update()
    {
        if (!IsPlaying)
            return;

        time += Time.deltaTime;
        SetIntensity(Evaluate(time - delay));
    }

    private float Evaluate(float t)
    {
        if (t <= 0f)
            return 0f;

        if (t < riseSeconds)
            return peakIntensity * Mathf.SmoothStep(0f, 1f, t / riseSeconds);
        t -= riseSeconds;

        if (t < holdSeconds)
            return peakIntensity;
        t -= holdSeconds;

        // 呼吸從降下來時就開始淡入，接上時才不會跳一下
        float settle = Mathf.Clamp01(t / settleSeconds);
        float steady = steadyIntensity * (1f + pulseAmount * settle * Mathf.Sin(t * pulseSpeed));
        return Mathf.Lerp(peakIntensity, steady, Mathf.SmoothStep(0f, 1f, settle));
    }

    private void SetIntensity(float intensity)
    {
        glow.GetPropertyBlock(properties);
        properties.SetFloat(IntensityId, intensity);
        glow.SetPropertyBlock(properties);
    }
}
