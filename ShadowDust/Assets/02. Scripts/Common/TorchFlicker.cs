using UnityEngine;

/// <summary>
/// 火把燈光閃爍：用平滑雜訊改變亮度，偶爾突然變暗，並讓光源輕微晃動。
/// 每支火把的節奏都不同。
/// </summary>
[RequireComponent(typeof(Light))]
public class TorchFlicker : MonoBehaviour
{
    [SerializeField, Min(0f), Tooltip("平均亮度")]
    private float baseIntensity = 1.3f;

    [SerializeField, Range(0f, 1f), Tooltip("閃爍幅度：0 = 不閃")]
    private float flickerAmount = 0.3f;

    [SerializeField, Min(0f), Tooltip("閃爍速度")]
    private float flickerSpeed = 5f;

    [SerializeField, Range(0f, 1f), Tooltip("偶爾火勢變弱時的變暗程度：0 = 不會")]
    private float dipAmount = 0.35f;

    [SerializeField, Min(0f), Tooltip("光源晃動距離（公尺），影子會跟著晃")]
    private float moveAmount = 0.03f;

    private Light torchLight;
    private Vector3 basePosition;
    private float seed;

    private void Awake()
    {
        torchLight = GetComponent<Light>();
        basePosition = transform.localPosition;
        seed = Random.value * 1000f;
    }

    private void OnDisable()
    {
        torchLight.intensity = baseIntensity;
        transform.localPosition = basePosition;
    }

    private void Update()
    {
        float t = Time.time * flickerSpeed;

        // 慢速起伏 + 快速抖動
        float flicker = Noise(t, 0f) * 0.65f + Noise(t * 2.7f, 10f) * 0.35f;

        // 雜訊高過門檻時火勢短暫變弱
        float dip = Mathf.InverseLerp(0.35f, 0.8f, Noise(Time.time * 0.9f, 20f));

        torchLight.intensity = Mathf.Max(0f, baseIntensity * (1f + flicker * flickerAmount) * (1f - dip * dipAmount));

        transform.localPosition = basePosition + moveAmount * new Vector3(
            Noise(t * 0.7f, 30f),
            Noise(t * 0.7f, 40f),
            Noise(t * 0.7f, 50f));
    }

    /// <summary>約 -1 到 1 之間的平滑雜訊。</summary>
    private float Noise(float t, float channel)
    {
        return Mathf.PerlinNoise(seed + t, channel + 0.5f) * 2f - 1f;
    }
}
