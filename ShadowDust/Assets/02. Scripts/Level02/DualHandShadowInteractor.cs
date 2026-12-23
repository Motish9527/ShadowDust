using UnityEngine;
using ShadowDust.ShadowCubes;

/// <summary>雙手捧不住的原因。</summary>
public enum HoldProblem
{
    None,
    TrackingLost, // 少了一隻手或兩隻手
    HandsApart,   // 兩手分開太遠
    HandsUneven   // 兩手高低差太大
}

/// <summary>
/// 取得左右手掌心投影到壁畫平面的位置，並計算兩手影子的距離與高度差。
/// 距離以「手影長度的倍數」表示，因為影子大小會隨手離鏡頭的遠近改變。
/// 短暫少一隻手時，用看得到的那隻手和原本的間距推算另一隻，避免小鳥停住又猛衝。
/// </summary>
[DefaultExecutionOrder(10)] // 等手部來源更新完這一幀的手再計算
public class DualHandShadowInteractor : MonoBehaviour
{
    /// <summary>單隻手的影子。IsAvailable 為 false 時，位置與長度是最後一次有效的值。</summary>
    public class HandShadow
    {
        public bool IsTracked;   // 這一幀真的有追蹤到
        public bool IsAvailable; // 追蹤到，或是用另一隻手推算出來的
        public Vector3 Position; // 平滑後的位置
        public float Length;     // 手腕到中指根部的影子長度

        internal Vector2 RawPosition;
        internal readonly OneEuroFilter Filter = new OneEuroFilter();
    }

    /// <summary>這一幀實際看到的一隻手。</summary>
    private struct Observation
    {
        public bool IsLeft;
        public Vector2 Position;
        public float Length;
    }

    private const float LengthSmoothTime = 0.2f;

    [Header("References")]
    [SerializeField, Tooltip("鏡頭版放 MediaPipeHandSource，Quest 版放 QuestHandSource")] private HandTracker handSource;
    [SerializeField] private Light spotLight;

    [Header("Projection")]
    [SerializeField, Tooltip("壁畫平面的 z，小鳥會在這個平面上移動")]
    private float projectionPlaneZ = -0.2f;

    [Header("Hand Thresholds（手影長度的倍數）")]
    [SerializeField, Min(0f), Tooltip("兩手距離小於這個值才能捧起")]
    private float grabHandDistance = 1.8f;
    [SerializeField, Min(0f), Tooltip("捧起後，兩手距離超過這個值就捧不住")]
    private float maxHandDistance = 2.4f;
    [SerializeField, Min(0f), Tooltip("兩手高度差小於這個值才能捧起")]
    private float grabHeightDifference = 0.6f;
    [SerializeField, Min(0f), Tooltip("捧起後，兩手高度差超過這個值就捧不住")]
    private float maxHeightDifference = 1f;

    [Header("Single Hand Estimate")]
    [SerializeField, Min(0f), Tooltip("少一隻手時，最多幾秒可以用另一隻手推算；超過就當作追蹤中斷")]
    private float singleHandGracePeriod = 1f;

    [Header("Smoothing")]
    [SerializeField, Min(0.1f), Tooltip("手幾乎不動時的平滑程度，越小越穩，但越慢")]
    private float smoothingMinCutoff = 1.2f;
    [SerializeField, Min(0f), Tooltip("手移動時放鬆平滑的程度，越大越跟手，但越容易抖")]
    private float smoothingSpeedResponse = 0.8f;

    [Header("Debug Visualization")]
    // 改過名字：場景裡存的舊值（showCursors = 開）不會再套用，預設不顯示掌心的球，只看得到手影
    [SerializeField, Tooltip("除錯用：在兩隻手影的掌心位置顯示小球")] private bool showDebugCursors = false;
    [SerializeField] private Transform leftCursor;
    [SerializeField] private Transform rightCursor;

    private readonly HandShadow left = new HandShadow();
    private readonly HandShadow right = new HandShadow();
    private readonly Observation[] observations = new Observation[2];
    private Vector2 leftToRight;                           // 最近一次雙手都看到時，左手到右手的間距
    private float timeSinceBoth = float.PositiveInfinity; // 距離上次雙手都看到幾秒

    public HandShadow Left => left;
    public HandShadow Right => right;
    /// <summary>兩隻手都真的追蹤到。</summary>
    public bool BothTracked => left.IsTracked && right.IsTracked;

    /// <summary>兩隻手的位置都可用，其中一隻可能是推算的。</summary>
    public bool BothAvailable => left.IsAvailable && right.IsAvailable;

    /// <summary>兩手影子的距離，以手影長度的倍數表示。</summary>
    public float DistanceRatio => ToRatio(Vector2.Distance(left.Position, right.Position));

    /// <summary>兩手影子的高度差，以手影長度的倍數表示。</summary>
    public float HeightDifferenceRatio => ToRatio(Mathf.Abs(left.Position.y - right.Position.y));

    public float PlaneZ => projectionPlaneZ;

    /// <summary>兩手影子的中點。</summary>
    public Vector3 Midpoint => (left.Position + right.Position) * 0.5f;

    /// <summary>雙手靠攏且高度相近，可以捧起東西。</summary>
    public bool CanGrab => BothTracked
                           && DistanceRatio <= grabHandDistance
                           && HeightDifferenceRatio <= grabHeightDifference;

    /// <summary>已經捧起後是否還捧得住；條件比捧起時寬，避免在門檻附近反覆掉落。</summary>
    public HoldProblem HoldProblem
    {
        get
        {
            if (!BothAvailable) return HoldProblem.TrackingLost;
            if (DistanceRatio > maxHandDistance) return HoldProblem.HandsApart;
            if (HeightDifferenceRatio > maxHeightDifference) return HoldProblem.HandsUneven;
            return HoldProblem.None;
        }
    }

    private void Start()
    {
        if (handSource == null || spotLight == null)
        {
            Debug.LogError("DualHandShadowInteractor 沒有指定 Hand Source 或 Spot Light。", this);
            enabled = false;
        }
    }

    private void Update()
    {
        Step(Time.deltaTime);
    }

    private void Step(float deltaTime)
    {
        int count = 0;
        if (TryObserve(true, out Observation seenLeft)) observations[count++] = seenLeft;
        if (TryObserve(false, out Observation seenRight)) observations[count++] = seenRight;

        timeSinceBoth = count == 2 ? 0f : timeSinceBoth + deltaTime;

        if (count == 2)
            ApplyBoth(observations[0], observations[1], deltaTime);
        else if (count == 1)
            ApplySingle(observations[0], deltaTime);
        else
        {
            MarkMissing(left);
            MarkMissing(right);
        }

        UpdateCursor(left, leftCursor);
        UpdateCursor(right, rightCursor);
    }

    private bool TryObserve(bool isLeft, out Observation observation)
    {
        observation = default;
        IHandPose hand = handSource.GetPose(isLeft);

        if (hand == null || !ShadowProjection.TryProject(
                spotLight.transform.position, hand.Palm, projectionPlaneZ,
                out Vector3 position, out float magnification))
            return false;

        observation.IsLeft = isLeft;
        observation.Position = position;
        observation.Length = Vector3.Distance(hand.Wrist, hand.MiddleKnuckle()) * magnification;
        return true;
    }

    private void ApplyBoth(Observation leftSeen, Observation rightSeen, float deltaTime)
    {
        // 左右標籤可能會跳，剛才還看得到雙手時，以距離近的為準
        if (BothAvailable)
        {
            float keep = Vector2.Distance(leftSeen.Position, left.RawPosition)
                         + Vector2.Distance(rightSeen.Position, right.RawPosition);
            float swap = Vector2.Distance(rightSeen.Position, left.RawPosition)
                         + Vector2.Distance(leftSeen.Position, right.RawPosition);
            if (swap < keep)
                (leftSeen, rightSeen) = (rightSeen, leftSeen);
        }

        leftToRight = rightSeen.Position - leftSeen.Position;
        Apply(left, leftSeen.Position, leftSeen.Length, true, deltaTime);
        Apply(right, rightSeen.Position, rightSeen.Length, true, deltaTime);
    }

    private void ApplySingle(Observation seen, float deltaTime)
    {
        bool canEstimate = timeSinceBoth <= singleHandGracePeriod;

        // 標籤不可靠，所以用上一刻的位置判斷看到的是哪一隻
        bool isLeft = canEstimate
            ? Vector2.Distance(seen.Position, left.RawPosition) <= Vector2.Distance(seen.Position, right.RawPosition)
            : seen.IsLeft;

        HandShadow visible = isLeft ? left : right;
        HandShadow hidden = isLeft ? right : left;

        Apply(visible, seen.Position, seen.Length, true, deltaTime);

        if (canEstimate)
            Apply(hidden, seen.Position + (isLeft ? leftToRight : -leftToRight), hidden.Length, false, deltaTime);
        else
            MarkMissing(hidden);
    }

    private void Apply(HandShadow shadow, Vector2 position, float length, bool isTracked, float deltaTime)
    {
        if (shadow.IsAvailable)
        {
            shadow.Filter.Step(position, deltaTime, smoothingMinCutoff, smoothingSpeedResponse);
            shadow.Length = Mathf.Lerp(length, shadow.Length, Mathf.Exp(-deltaTime / LengthSmoothTime));
        }
        else
        {
            shadow.Filter.Reset(position);
            shadow.Length = length;
        }

        shadow.IsTracked = isTracked;
        shadow.IsAvailable = true;
        shadow.RawPosition = position;
        shadow.Position = new Vector3(shadow.Filter.Value.x, shadow.Filter.Value.y, projectionPlaneZ);
    }

    private static void MarkMissing(HandShadow shadow)
    {
        shadow.IsTracked = false;
        shadow.IsAvailable = false;
    }

    private void UpdateCursor(HandShadow shadow, Transform cursor)
    {
        if (cursor == null)
            return;

        cursor.gameObject.SetActive(showDebugCursors && shadow.IsAvailable);
        if (shadow.IsAvailable)
            cursor.position = shadow.Position;
    }

    private float ToRatio(float worldLength)
    {
        float handLength = (left.Length + right.Length) * 0.5f;
        return handLength > 0.0001f ? worldLength / handLength : 0f;
    }
}
