using UnityEngine;

/// <summary>
/// 讓還沒拼上的碎片微微發亮，方便從壁畫背景中認出來；吸附後淡出，和壁畫融為一體。
/// 碎片正面的材質需開啟 Emission，並以壁畫貼圖當 Emission Map。
/// </summary>
[RequireComponent(typeof(PuzzleCube))]
public class PuzzlePieceGlow : MonoBehaviour
{
    [SerializeField, Tooltip("碎片正面的 Renderer")]
    private Renderer frontRenderer;

    [SerializeField, Range(0f, 1f), Tooltip("最暗時的亮度")]
    private float minGlow = 0.15f;

    [SerializeField, Range(0f, 1f), Tooltip("最亮時的亮度")]
    private float maxGlow = 0.45f;

    [SerializeField, Min(0.1f), Tooltip("一次明暗循環的秒數")]
    private float pulseSeconds = 2.2f;

    [SerializeField, Min(0.01f), Tooltip("吸附後淡出的秒數")]
    private float fadeSeconds = 0.8f;

    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    private PuzzleCube piece;
    private MaterialPropertyBlock block;
    private float strength = 1f;

    private void Awake()
    {
        piece = GetComponent<PuzzleCube>();
        block = new MaterialPropertyBlock();
    }

    private void Update()
    {
        if (frontRenderer == null)
            return;

        if (piece.isSnapped)
            strength = Mathf.MoveTowards(strength, 0f, Time.deltaTime / fadeSeconds);

        float wave = 0.5f - 0.5f * Mathf.Cos(Time.time * Mathf.PI * 2f / pulseSeconds);
        float glow = Mathf.Lerp(minGlow, maxGlow, wave) * strength;
        block.SetColor(EmissionColorId, new Color(glow, glow, glow));
        frontRenderer.SetPropertyBlock(block);

        if (strength <= 0f)
            enabled = false;
    }
}
