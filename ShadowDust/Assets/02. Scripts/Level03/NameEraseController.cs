using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 用張開的手掌擦掉舊名字。擦除遮罩保存在這裡，不受霧氣與觸手攻擊影響；
/// 進度只計算有筆墨的地方，擦到空白處不會增加進度。
/// 舊名字底下可以放一層「留下的字」（例如 Tutankhaten 底下的 Tutankha）：擦過的地方會露出它，
/// 兩者重疊的筆墨不必擦，進度只算舊名字多出來的部分。
/// </summary>
[DefaultExecutionOrder(15)] // 等 ShadowAttackController 更新完手是否被抓住
public class NameEraseController : MonoBehaviour
{
    private const int GridSize = 128;

    private static readonly int MaskId = Shader.PropertyToID("_MaskTex");
    private static readonly int VisibilityId = Shader.PropertyToID("_Visibility");

    [Header("References")]
    [SerializeField] private HandGestureDetector hands;
    [SerializeField, Tooltip("要擦掉的字；材質需使用 ShadowDust/Erasable Text")]
    private Renderer wrongCharacter;
    [SerializeField, Tooltip("這個字的圖片，用來計算筆墨位置；匯入設定需勾選 Read/Write")]
    private Texture2D characterTexture;
    [SerializeField, Tooltip("可不指定。擦過的地方露出的字，跟舊名字疊在同一個位置、同樣大小；材質用 ShadowDust/Erasable Text 並勾選 Reveal")]
    private Renderer revealedName;
    [SerializeField, Tooltip("露出的字的圖片；跟舊名字重疊的筆墨不必擦。匯入設定需勾選 Read/Write")]
    private Texture2D revealedTexture;

    [Header("Erase")]
    [SerializeField, Tooltip("進入場景就可以擦除，方便單獨測試；接上關卡流程後關閉")]
    private bool beginOnStart;
    [SerializeField, Min(0.01f), Tooltip("手掌一次擦掉的範圍半徑")]
    private float brushRadius = 0.55f;
    [SerializeField, Range(0f, 1f), Tooltip("筆刷邊緣的柔和程度")]
    private float brushSoftness = 0.35f;
    [SerializeField, Range(0.1f, 1f), Tooltip("擦掉多少筆墨就算完成")]
    private float requiredRatio = 0.85f;
    [SerializeField, Min(0.01f), Tooltip("完成後，剩下的痕跡幾秒內淡出")]
    private float fadeDuration = 0.6f;

    [SerializeField, Tooltip("擦除完成時觸發")]
    private UnityEvent onErased = new UnityEvent();

    private readonly float[] ink = new float[GridSize * GridSize];
    private readonly byte[] mask = new byte[GridSize * GridSize];
    private readonly Stroke leftStroke = new Stroke();
    private readonly Stroke rightStroke = new Stroke();
    private Texture2D maskTexture;
    private MaterialPropertyBlock properties;
    private float totalInk;
    private float visibility = 1f;

    /// <summary>一隻手連續擦拭的上一個位置。</summary>
    private class Stroke
    {
        public bool IsActive;
        public Vector2 LastPosition;
    }

    public bool IsErasing { get; private set; }
    public bool IsComplete { get; private set; }

    /// <summary>已擦掉的筆墨比例，0～1。</summary>
    public float Progress { get; private set; }
    public float RequiredRatio => requiredRatio;

    /// <summary>開始接受擦除。</summary>
    public void BeginErasing()
    {
        if (!IsComplete)
            IsErasing = true;
    }

    private void Start()
    {
        if (hands == null || wrongCharacter == null || characterTexture == null || !characterTexture.isReadable
            || (revealedTexture != null && !revealedTexture.isReadable))
        {
            Debug.LogError("NameEraseController 沒有指定手勢、文字或圖片，或圖片沒有勾選 Read/Write。", this);
            enabled = false;
            return;
        }

        Initialize();
        if (beginOnStart)
            BeginErasing();
    }

    private void OnDestroy()
    {
        if (maskTexture != null)
            Destroy(maskTexture);
    }

    private void Initialize()
    {
        properties = new MaterialPropertyBlock();
        maskTexture = new Texture2D(GridSize, GridSize, TextureFormat.R8, false, true)
        {
            name = "Erase Mask",
            wrapMode = TextureWrapMode.Clamp
        };

        totalInk = 0f;
        for (int y = 0; y < GridSize; y++)
        {
            for (int x = 0; x < GridSize; x++)
            {
                float u = (x + 0.5f) / GridSize;
                float v = (y + 0.5f) / GridSize;
                float alpha = characterTexture.GetPixelBilinear(u, v).a;
                if (revealedTexture != null)
                    alpha = Mathf.Max(0f, alpha - revealedTexture.GetPixelBilinear(u, v).a);
                ink[y * GridSize + x] = alpha;
                totalInk += alpha;
            }
        }

        UploadMask();
    }

    private void Update()
    {
        Step(Time.deltaTime);
    }

    private void Step(float deltaTime)
    {
        if (IsComplete)
        {
            if (visibility > 0f)
            {
                visibility = Mathf.MoveTowards(visibility, 0f, deltaTime / fadeDuration);
                ApplyProperties();
            }
            return;
        }

        if (!IsErasing)
            return;

        bool changed = Wipe(hands.Left, leftStroke);
        changed |= Wipe(hands.Right, rightStroke);
        if (!changed)
            return;

        UploadMask();
        Progress = MeasureProgress();
        if (Progress >= requiredRatio)
            Complete();
    }

    private bool Wipe(HandGestureDetector.Hand hand, Stroke stroke)
    {
        if (!hand.CanAct || hand.Gesture != HandGesture.OpenPalm)
        {
            stroke.IsActive = false;
            return false;
        }

        Vector2 position = hand.PalmPosition;
        Vector2 from = stroke.IsActive ? stroke.LastPosition : position;
        stroke.IsActive = true;
        stroke.LastPosition = position;
        return PaintSegment(from, position);
    }

    /// <summary>沿著移動路徑擦除整段，手移動再快也不會漏掉中間。</summary>
    private bool PaintSegment(Vector2 from, Vector2 to)
    {
        Vector2 center = wrongCharacter.transform.position;
        Vector2 size = wrongCharacter.transform.lossyScale;
        Vector2 cell = size / GridSize;
        Vector2 corner = center - size * 0.5f;

        // 只檢查筆刷碰得到的格子
        int minX = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(from.x, to.x) - brushRadius - corner.x) / cell.x));
        int maxX = Mathf.Min(GridSize - 1, Mathf.CeilToInt((Mathf.Max(from.x, to.x) + brushRadius - corner.x) / cell.x));
        int minY = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(from.y, to.y) - brushRadius - corner.y) / cell.y));
        int maxY = Mathf.Min(GridSize - 1, Mathf.CeilToInt((Mathf.Max(from.y, to.y) + brushRadius - corner.y) / cell.y));

        Vector2 direction = to - from;
        float lengthSquared = direction.sqrMagnitude;
        float innerRadius = brushRadius * (1f - brushSoftness);
        bool changed = false;

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                var point = new Vector2(corner.x + (x + 0.5f) * cell.x, corner.y + (y + 0.5f) * cell.y);
                float along = lengthSquared > 0f ? Mathf.Clamp01(Vector2.Dot(point - from, direction) / lengthSquared) : 0f;
                float distance = Vector2.Distance(point, from + direction * along);
                if (distance >= brushRadius)
                    continue;

                float strength = distance <= innerRadius
                    ? 1f
                    : Mathf.InverseLerp(brushRadius, innerRadius, distance);
                byte value = (byte)(strength * 255f);
                int index = y * GridSize + x;
                if (value <= mask[index])
                    continue;

                mask[index] = value;
                changed = true;
            }
        }

        return changed;
    }

    private float MeasureProgress()
    {
        float erased = 0f;
        for (int i = 0; i < ink.Length; i++)
            erased += ink[i] * mask[i];

        return totalInk > 0f ? erased / (totalInk * 255f) : 1f;
    }

    private void Complete()
    {
        IsComplete = true;
        IsErasing = false;
        Debug.Log("Name Erased");
        onErased.Invoke();
    }

    private void UploadMask()
    {
        maskTexture.SetPixelData(mask, 0);
        maskTexture.Apply(false);
        ApplyProperties();
    }

    private void ApplyProperties()
    {
        ApplyProperties(wrongCharacter);
        if (revealedName != null)
            ApplyProperties(revealedName); // 同一張遮罩，材質的 Reveal 讓它只在擦過的地方顯示
    }

    private void ApplyProperties(Renderer target)
    {
        target.GetPropertyBlock(properties);
        properties.SetTexture(MaskId, maskTexture);
        properties.SetFloat(VisibilityId, visibility);
        target.SetPropertyBlock(properties);
    }

    private void OnDrawGizmosSelected()
    {
        if (wrongCharacter == null)
            return;

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireCube(wrongCharacter.transform.position, wrongCharacter.transform.lossyScale);
        Gizmos.DrawWireSphere(wrongCharacter.transform.position, brushRadius);
    }
}
