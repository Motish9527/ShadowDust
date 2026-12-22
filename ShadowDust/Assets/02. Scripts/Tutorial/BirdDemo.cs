using System.Collections;
using ShadowDust.ShadowCubes;
using UnityEngine;

public enum BirdDemoStep
{
    Trapped,
    Cup,
    Carry,
    HitWall,
    Retry,
    Mark,
    Goal,
    Leaving
}

/// <summary>
/// 第二關前的示範：雙手靠攏捧起小鳥，先示範碰到牆小鳥會掉回去，再從通道中間走一次，碰印記開石門，帶到終點。
/// 示範的手透過 DemoHandTracker 當成玩家的手，捧起、碰牆、掉落都是第二關真正的判定（DualHandShadowInteractor、BirdController）。
/// </summary>
public class BirdDemo : LevelDemo
{
    [Header("Hands")]
    [SerializeField, Tooltip("示範的左手；它的 Source 要留空")]
    private MediaPipeHandRig leftHand;

    [SerializeField, Tooltip("示範的右手；它的 Source 要留空")]
    private MediaPipeHandRig rightHand;

    [SerializeField, Tooltip("把示範的手交給第二關的判定元件")]
    private DemoHandTracker tracker;

    [SerializeField, Min(0.01f), Tooltip("手腕到中指根部的長度")]
    private float handSize = 0.45f;

    [SerializeField, Tooltip("右手捧著時的角度；左手左右相反。(0,0,0) 是手背朝玩家、手指朝上")]
    private Vector3 cupAngles = new Vector3(0f, -55f, -32f);

    [SerializeField, Min(0f), Tooltip("捧著時，兩手掌心影子的距離")]
    private float closedGap = 1.35f;

    [SerializeField, Min(0f), Tooltip("張開時，兩手掌心影子的距離；要大到捧不住")]
    private float openGap = 4f;

    [SerializeField, Tooltip("小鳥在雙手中點上方多少；和 BirdController 的 Position Offset 一樣")]
    private Vector2 birdOffset = new Vector2(0f, 0.5f);

    [Header("Maze")]
    [SerializeField] private BirdController bird;
    [SerializeField] private BirdCheckpoint mark;
    [SerializeField] private Transform goal;

    [SerializeField, Tooltip("示範時故意碰到的牆，碰到時會閃紅光")]
    private Renderer dangerWall;

    [SerializeField, Tooltip("小鳥往哪裡飄才會碰到牆")]
    private Transform hitSpot;

    [SerializeField]
    private Color dangerColor = new Color(1f, 0.02f, 0.01f);

    [Header("Steps")]
    [SerializeField, TextArea]
    private string trappedText = "小鳥被困在迷宮裡……";

    [SerializeField, TextArea]
    private string cupText = "雙手靠攏，像捧水一樣\n把小鳥捧起來";

    [SerializeField, TextArea]
    private string carryText = "雙手不要分開，帶著小鳥走";

    [SerializeField, TextArea]
    private string hitWallText = "小心！碰到旁邊的牆\n小鳥就會掉回去";

    [SerializeField, TextArea]
    private string retryText = "慢慢走在通道中間\n不要碰到牆";

    [SerializeField, TextArea]
    private string markText = "碰到印記，石門就會打開";

    [SerializeField, TextArea]
    private string goalText = "把小鳥帶到綠色的終點";

    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private readonly Vector3[] leftJoints = new Vector3[DemoHandShapes.JointCount];
    private readonly Vector3[] rightJoints = new Vector3[DemoHandShapes.JointCount];
    private MaterialPropertyBlock wallBlock;
    private Color wallColor;
    private float danger;
    private Vector2 target; // 手要把小鳥帶到哪裡
    private float gap;
    private bool handsVisible;

    public BirdDemoStep Step { get; private set; }

    /// <summary>示範中小鳥真的因為碰到牆掉過。</summary>
    public bool ShowedWallHit { get; private set; }

    public override MediaPipeHandRig[] Hands => new[] { leftHand, rightHand };

    private static Vector2 BelowScreen => new Vector2(0f, -9f);

    protected override void Awake()
    {
        base.Awake();
        wallBlock = new MaterialPropertyBlock();
        wallColor = dangerWall.sharedMaterial.color;
        gap = openGap;
    }

    protected override void Update()
    {
        base.Update();

        // 警告的時候一直閃紅光，之後慢慢退掉
        bool warning = Step == BirdDemoStep.HitWall;
        danger = Mathf.MoveTowards(danger, warning ? 1f : 0f, Time.deltaTime / (warning ? 0.05f : 0.8f));
        float pulse = Mathf.Lerp(0.6f, 1f, Mathf.PingPong(Time.time * 3f, 1f));
        wallBlock.SetColor(ColorId, Color.Lerp(wallColor, dangerColor, danger * pulse));
        dangerWall.SetPropertyBlock(wallBlock);
    }

    protected override IEnumerator Play()
    {
        Vector2 start = bird.transform.position;

        Say(BirdDemoStep.Trapped, trappedText);
        yield return new WaitForSeconds(2f);

        Say(BirdDemoStep.Cup, cupText);
        target = start + BelowScreen;
        SetVisible(true);
        yield return Move(start, openGap, 1.8f);
        yield return new WaitForSeconds(0.6f);
        yield return Move(start, closedGap, 1.2f);
        yield return WaitForBird(BirdState.Carried);
        yield return new WaitForSeconds(1f);

        // 往上飄，碰到上面的牆
        Say(BirdDemoStep.Carry, carryText);
        yield return Move(new Vector2(hitSpot.position.x, start.y), closedGap, 1.8f);
        yield return Move(hitSpot.position, closedGap, 1.2f, true);
        yield return WaitForBird(BirdState.Failed);
        ShowedWallHit = bird.State == BirdState.Failed && bird.HitWall;
        Say(BirdDemoStep.HitWall, hitWallText);
        yield return Move(target, openGap, 0.6f);
        yield return new WaitForSeconds(2f);

        // 放開後重新捧起，這次走中間
        Say(BirdDemoStep.Retry, retryText);
        yield return Move(start, openGap, 1.2f);
        yield return Move(start, closedGap, 0.8f);
        yield return WaitForBird(BirdState.Carried);
        yield return new WaitForSeconds(0.5f);
        yield return Move(mark.transform.position, closedGap, 4f);
        while (!mark.Contains(bird.transform.position))
            yield return null;

        Say(BirdDemoStep.Mark, markText);
        mark.Activate();
        yield return new WaitForSeconds(1.8f);

        Say(BirdDemoStep.Goal, goalText);
        yield return Move(goal.position, closedGap, 2.4f);
        yield return new WaitForSeconds(0.4f);
        bird.Complete(goal.position);
        yield return Move(target, openGap, 0.8f);
        yield return Move(target + BelowScreen, openGap, 1.4f);
        SetVisible(false);
    }

    protected override void OnLeaving()
    {
        Step = BirdDemoStep.Leaving;
    }

    private void Say(BirdDemoStep step, string text)
    {
        Step = step;
        Say(text);
    }

    /// <summary>移動雙手並改變間距；untilFailed 時小鳥一掉就停下。</summary>
    private IEnumerator Move(Vector2 to, float toGap, float seconds, bool untilFailed = false)
    {
        Vector2 from = target;
        float fromGap = gap;
        for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
        {
            if (untilFailed && bird.State == BirdState.Failed)
                yield break;

            float amount = Mathf.SmoothStep(0f, 1f, t);
            target = Vector2.Lerp(from, to, amount);
            gap = Mathf.Lerp(fromGap, toGap, amount);
            yield return null;
        }

        target = to;
        gap = toGap;
    }

    private IEnumerator WaitForBird(BirdState state)
    {
        const float Timeout = 2f;
        for (float t = 0f; bird.State != state && t < Timeout; t += Time.deltaTime)
            yield return null;

        if (bird.State != state)
            Debug.LogError($"示範的小鳥應該要變成 {state}，現在是 {bird.State}；檢查手的間距和迷宮的位置。", this);
    }

    private void SetVisible(bool visible)
    {
        handsVisible = visible;
        if (visible)
        {
            PoseHands();
        }
        else
        {
            tracker.SetHand(true, null);
            tracker.SetHand(false, null);
        }

        SetHandsVisible(visible);
    }

    private void LateUpdate()
    {
        if (handsVisible)
            PoseHands();
    }

    private void PoseHands()
    {
        Vector2 middle = target - birdOffset;
        PoseHand(leftHand, true, middle + Vector2.left * (gap * 0.5f), leftJoints);
        PoseHand(rightHand, false, middle + Vector2.right * (gap * 0.5f), rightJoints);
    }

    /// <summary>讓掌心的影子落在 palm。</summary>
    private void PoseHand(MediaPipeHandRig hand, bool isLeft, Vector2 palm, Vector3[] joints)
    {
        Vector3 angles = isLeft ? new Vector3(cupAngles.x, -cupAngles.y, -cupAngles.z) : cupAngles;
        Vector3 onWall = new Vector3(palm.x, palm.y, bird.transform.position.z);
        DemoHandShapes.Place(
            DemoHandShapes.Open, DemoHandShapes.Palm(DemoHandShapes.Open), isLeft,
            HandPositionFor(onWall), Quaternion.Euler(angles), handSize, joints);

        hand.Pose(joints);
        tracker.SetHand(isLeft, joints);
    }
}
