using UnityEngine;
using ShadowDust.ShadowCubes;

public enum HandSide
{
    Left,
    Right
}

public enum HandGesture
{
    None,
    OpenPalm, // 四指伸直，用來擦除
    Point     // 只有食指伸直，用來書寫
}

/// <summary>
/// 分別取得左右手掌心與食指指尖在壁畫上的投影位置，並判斷手勢。
/// 兩手完全獨立，不會用一隻手推算另一隻；短暫漏抓時會保留最後的位置與手勢。
/// </summary>
[DefaultExecutionOrder(10)] // 等 MediaPipeHandSource 更新完這一幀的手再計算
public class HandGestureDetector : MonoBehaviour
{
    private const int FingerCount = 4; // 食指、中指、無名指、小指；拇指不列入判斷
    private const int IndexTip = 8;    // MediaPipe Landmark 8

    /// <summary>單隻手的狀態。IsAvailable 為 false 時，位置是最後一次有效的值。</summary>
    public class Hand
    {
        public HandSide Side { get; }
        public bool IsTracked { get; internal set; }   // 這一幀真的有追蹤到
        public bool IsAvailable { get; internal set; } // 追蹤到，或只是短暫漏抓
        public float LostTime { get; internal set; } = float.PositiveInfinity; // 多久沒追蹤到（秒）
        public Vector3 PalmPosition { get; internal set; }
        public Vector3 FingertipPosition { get; internal set; }
        public HandGesture Gesture { get; internal set; }

        /// <summary>被觸手抓住；由 ShadowAttackController 設定。</summary>
        public bool IsRestrained { get; internal set; }

        /// <summary>可以用來擦除或書寫。</summary>
        public bool CanAct => IsAvailable && !IsRestrained;

        internal Vector2 RawPalm;
        internal HandGesture Candidate;
        internal float CandidateTime;
        internal readonly float[] Straightness = new float[FingerCount];
        internal readonly OneEuroFilter PalmFilter = new OneEuroFilter();
        internal readonly OneEuroFilter FingertipFilter = new OneEuroFilter();

        internal Hand(HandSide side)
        {
            Side = side;
        }

        /// <summary>手指伸直的程度，1 為完全伸直。0 食指、1 中指、2 無名指、3 小指。</summary>
        public float GetStraightness(int finger)
        {
            return Straightness[finger];
        }
    }

    /// <summary>這一幀實際看到的一隻手。</summary>
    private struct Observation
    {
        public TrackedHand Source;
        public Vector2 Palm;
        public Vector2 Fingertip;
    }

    [Header("References")]
    [SerializeField] private MediaPipeHandSource handSource;
    [SerializeField] private Light spotLight;

    [Header("Projection")]
    [SerializeField, Tooltip("壁畫平面的 z")]
    private float projectionPlaneZ = -0.2f;

    [Header("Gesture（手指伸直程度，1 為完全伸直）")]
    [SerializeField, Range(0f, 1f), Tooltip("大於這個值算伸直")]
    private float extendedThreshold = 0.85f;
    [SerializeField, Range(0f, 1f), Tooltip("小於這個值算彎曲")]
    private float curledThreshold = 0.75f;
    [SerializeField, Range(0f, 0.3f), Tooltip("手勢成立後，門檻放寬多少，避免在邊緣反覆切換")]
    private float releaseMargin = 0.08f;
    [SerializeField, Min(0f), Tooltip("新手勢要維持幾秒才算數")]
    private float confirmTime = 0.1f;

    [Header("Tracking")]
    [SerializeField, Min(0f), Tooltip("漏抓在幾秒內，保留最後的位置與手勢")]
    private float lossTolerance = 0.2f;
    [SerializeField, Min(0f), Tooltip("左右標籤與位置不一致時，幾秒後才改信標籤")]
    private float labelTrustTime = 0.5f;

    [Header("Smoothing")]
    [SerializeField, Min(0.1f), Tooltip("手幾乎不動時的平滑程度，越小越穩，但越慢")]
    private float smoothingMinCutoff = 1.5f;
    [SerializeField, Min(0f), Tooltip("手移動時放鬆平滑的程度，越大越跟手，但越容易抖")]
    private float smoothingSpeedResponse = 1f;

    private readonly Hand left = new Hand(HandSide.Left);
    private readonly Hand right = new Hand(HandSide.Right);
    private float mismatchTime;

    public Hand Left => left;
    public Hand Right => right;
    public float PlaneZ => projectionPlaneZ;

    public Hand GetHand(HandSide side)
    {
        return side == HandSide.Left ? left : right;
    }

    private void Start()
    {
        if (handSource == null || spotLight == null)
        {
            Debug.LogError("HandGestureDetector 沒有指定 Hand Source 或 Spot Light。", this);
            enabled = false;
        }
    }

    private void Update()
    {
        Step(Time.deltaTime);
    }

    private void Step(float deltaTime)
    {
        bool hasLeft = TryObserve(true, out Observation seenLeft);
        bool hasRight = TryObserve(false, out Observation seenRight);

        if (ShouldSwap(hasLeft, seenLeft, hasRight, seenRight, deltaTime))
        {
            (hasLeft, hasRight) = (hasRight, hasLeft);
            (seenLeft, seenRight) = (seenRight, seenLeft);
        }

        UpdateHand(left, hasLeft, seenLeft, deltaTime);
        UpdateHand(right, hasRight, seenRight, deltaTime);
    }

    private bool TryObserve(bool isLeft, out Observation observation)
    {
        observation = default;
        TrackedHand hand = handSource.GetHand(isLeft);

        if (hand == null
            || !TryProject(hand.Palm, out Vector2 palm)
            || !TryProject(hand.joints[IndexTip], out Vector2 fingertip))
            return false;

        observation.Source = hand;
        observation.Palm = palm;
        observation.Fingertip = fingertip;
        return true;
    }

    private bool TryProject(Vector3 point, out Vector2 shadow)
    {
        bool projected = ShadowProjection.TryProject(
            spotLight.transform.position, point, projectionPlaneZ, out Vector3 position, out _);
        shadow = position;
        return projected;
    }

    /// <summary>左右標籤偶爾會瞬間跳錯，所以以上一刻的位置為準；持續不一致才改信標籤。</summary>
    private bool ShouldSwap(
        bool hasLeft, Observation seenLeft, bool hasRight, Observation seenRight, float deltaTime)
    {
        bool mismatch = false;

        if (left.IsAvailable && right.IsAvailable && (hasLeft || hasRight))
        {
            float keep = 0f;
            float swap = 0f;
            if (hasLeft)
            {
                keep += Vector2.Distance(seenLeft.Palm, left.RawPalm);
                swap += Vector2.Distance(seenLeft.Palm, right.RawPalm);
            }
            if (hasRight)
            {
                keep += Vector2.Distance(seenRight.Palm, right.RawPalm);
                swap += Vector2.Distance(seenRight.Palm, left.RawPalm);
            }
            mismatch = swap < keep;
        }
        else if (hasLeft != hasRight && left.IsAvailable != right.IsAvailable)
        {
            // 只有一隻手時，同一隻手的標籤突然換邊
            mismatch = hasLeft != left.IsAvailable;
        }

        mismatchTime = mismatch ? mismatchTime + deltaTime : 0f;
        return mismatch && mismatchTime < labelTrustTime;
    }

    private void UpdateHand(Hand hand, bool isSeen, Observation seen, float deltaTime)
    {
        hand.IsTracked = isSeen;

        if (!isSeen)
        {
            hand.LostTime += deltaTime;
            if (hand.LostTime > lossTolerance)
            {
                hand.IsAvailable = false;
                hand.Gesture = hand.Candidate = HandGesture.None;
            }
            return;
        }

        if (hand.IsAvailable)
        {
            hand.PalmFilter.Step(seen.Palm, deltaTime, smoothingMinCutoff, smoothingSpeedResponse);
            hand.FingertipFilter.Step(seen.Fingertip, deltaTime, smoothingMinCutoff, smoothingSpeedResponse);
        }
        else
        {
            hand.PalmFilter.Reset(seen.Palm);
            hand.FingertipFilter.Reset(seen.Fingertip);
        }

        hand.IsAvailable = true;
        hand.LostTime = 0f;
        hand.RawPalm = seen.Palm;
        hand.PalmPosition = ToWall(hand.PalmFilter.Value);
        hand.FingertipPosition = ToWall(hand.FingertipFilter.Value);

        for (int finger = 0; finger < FingerCount; finger++)
            hand.Straightness[finger] = MeasureStraightness(seen.Source.joints, 5 + finger * 4);

        UpdateGesture(hand, deltaTime);
    }

    private Vector3 ToWall(Vector2 position)
    {
        return new Vector3(position.x, position.y, projectionPlaneZ);
    }

    /// <summary>指根到指尖的直線距離，除以三節指骨的總長；不受手的大小與遠近影響。</summary>
    private static float MeasureStraightness(Vector3[] joints, int knuckle)
    {
        float boneLength = 0f;
        for (int i = knuckle; i < knuckle + 3; i++)
            boneLength += Vector3.Distance(joints[i], joints[i + 1]);

        return boneLength > 0.0001f
            ? Vector3.Distance(joints[knuckle], joints[knuckle + 3]) / boneLength
            : 0f;
    }

    private void UpdateGesture(Hand hand, float deltaTime)
    {
        HandGesture seen = Classify(hand);

        if (seen == hand.Gesture)
        {
            hand.Candidate = seen;
            hand.CandidateTime = 0f;
            return;
        }

        if (seen != hand.Candidate)
        {
            hand.Candidate = seen;
            hand.CandidateTime = 0f;
        }

        hand.CandidateTime += deltaTime;
        if (hand.CandidateTime >= confirmTime)
            hand.Gesture = seen;
    }

    private HandGesture Classify(Hand hand)
    {
        // 先看目前的手勢在放寬的門檻下是否還成立
        if (hand.Gesture != HandGesture.None && Matches(hand, hand.Gesture, releaseMargin))
            return hand.Gesture;
        if (Matches(hand, HandGesture.OpenPalm, 0f))
            return HandGesture.OpenPalm;
        if (Matches(hand, HandGesture.Point, 0f))
            return HandGesture.Point;
        return HandGesture.None;
    }

    private bool Matches(Hand hand, HandGesture gesture, float margin)
    {
        if (hand.Straightness[0] < extendedThreshold - margin)
            return false;

        for (int finger = 1; finger < FingerCount; finger++)
        {
            float straightness = hand.Straightness[finger];
            bool matches = gesture == HandGesture.OpenPalm
                ? straightness >= extendedThreshold - margin
                : straightness <= curledThreshold + margin;
            if (!matches)
                return false;
        }

        return true;
    }
}
