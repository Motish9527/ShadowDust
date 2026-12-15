using UnityEngine;

public enum BirdState
{
    Idle,     // 停在原地，等玩家捧起
    Carried,  // 跟著雙手移動
    Unstable, // 快捧不住了，容錯時間內恢復就沒事
    Failed,   // 掉落，正在飛回復原點
    Completed // 到達終點，不再受雙手控制
}

/// <summary>
/// 小鳥的狀態與移動：雙手影子靠攏並接近時被捧起，之後平滑跟隨雙手中點，只在壁畫平面上移動。
/// 雙手分開、傾斜或追蹤中斷超過容錯時間，或碰到迷宮牆壁就失敗，小鳥飛回復原點等待重新捧起。
/// 迷宮牆壁使用 2D 碰撞體（Collider2D），不會和手影、房間的 3D 碰撞體互相影響。
/// </summary>
[DefaultExecutionOrder(15)] // 等 DualHandShadowInteractor 算完這一幀的位置再移動
public class BirdController : MonoBehaviour
{
    [SerializeField] private DualHandShadowInteractor hands;

    [Header("Grab")]
    [SerializeField, Min(0f), Tooltip("雙手中點離小鳥多近才能捧起，避免從遠處瞬移")]
    private float grabDistance = 1.2f;

    [Header("Follow")]
    [SerializeField, Tooltip("小鳥相對於雙手中點的位置")]
    private Vector2 positionOffset = new Vector2(0f, 0.5f);
    [SerializeField, Min(0.01f), Tooltip("越大越平滑，但跟得越慢")]
    private float followSmoothTime = 0.08f;
    [SerializeField, Min(0.1f), Tooltip("跟隨的最高速度，避免追蹤跳動時小鳥瞬間飛走")]
    private float maxFollowSpeed = 15f;
    [SerializeField, Tooltip("小鳥可以移動的壁畫範圍（x、y 為左下角）")]
    private Rect moveArea = new Rect(-7.6f, -4f, 15.2f, 8f);

    [Header("Maze Collision")]
    [SerializeField, Min(0.01f), Tooltip("碰撞判定的半徑；比外觀小一點，玩起來比較寬容")]
    private float collisionRadius = 0.3f;

    [Header("Balance")]
    [SerializeField, Min(0f), Tooltip("雙手分開太遠或高低差太大時，幾秒內恢復不算失敗")]
    private float unstableGracePeriod = 0.5f;
    [SerializeField, Min(0f), Tooltip("手部追蹤中斷時，幾秒內恢復不算失敗")]
    private float trackingLossGracePeriod = 0.5f;

    [Header("Recovery")]
    [SerializeField, Tooltip("開始時小鳥所在的位置；啟動印記後，失敗會改回到最近的印記")]
    private Transform respawnPoint;
    [SerializeField, Min(0.01f), Tooltip("失敗後飛回復原點要幾秒")]
    private float returnDuration = 0.6f;

    [Header("Goal")]
    [SerializeField, Min(0.01f), Tooltip("到達終點後，飛到定點的平滑時間")]
    private float settleSmoothTime = 0.25f;

    private readonly RaycastHit2D[] wallHits = new RaycastHit2D[8];
    private Vector2 velocity;
    private float stateTime;
    private Vector2 failPosition;
    private Vector2 goalPosition;
    private bool waitForHandsOpen; // 失敗後要先放開雙手，才能再次捧起
    private ContactFilter2D wallFilter;

    public BirdState State { get; private set; } = BirdState.Idle;
    public float GrabDistance => grabDistance;

    /// <summary>小鳥正被雙手捧著，包含暫時不穩的時候。</summary>
    public bool IsHeld => State == BirdState.Carried || State == BirdState.Unstable;

    /// <summary>不穩定狀態的原因；其他狀態下為 None。</summary>
    public HoldProblem Problem { get; private set; }

    /// <summary>最近一次失敗是不是因為碰到牆壁。</summary>
    public bool HitWall { get; private set; }

    /// <summary>不穩定時，離失敗還有幾秒。</summary>
    public float GraceTimeLeft => Mathf.Max(0f, GracePeriod - stateTime);

    private float GracePeriod => Problem == HoldProblem.TrackingLost ? trackingLossGracePeriod : unstableGracePeriod;

    /// <summary>小鳥離雙手托住位置的距離。</summary>
    public float DistanceToHands => Vector2.Distance(transform.position, HoldPoint);

    private Vector2 HoldPoint => (Vector2)hands.Midpoint + positionOffset;

    private void Start()
    {
        if (hands == null || respawnPoint == null)
        {
            Debug.LogError("BirdController 沒有指定 DualHandShadowInteractor 或 Respawn Point。", this);
            enabled = false;
            return;
        }

        wallFilter = new ContactFilter2D { useTriggers = false }; // 只算實體牆壁，不算感應區
        MoveTo(respawnPoint.position);
    }

    /// <summary>更換失敗後的復原點。</summary>
    public void SetRespawnPoint(Transform point)
    {
        respawnPoint = point;
    }

    /// <summary>到達終點：小鳥飛到定點停下，之後不再能被捧起或失敗。</summary>
    public void Complete(Vector2 restPosition)
    {
        Problem = HoldProblem.None;
        goalPosition = restPosition;
        ChangeState(BirdState.Completed);
    }

    private void Update()
    {
        Step(Time.deltaTime);
    }

    private void Step(float deltaTime)
    {
        stateTime += deltaTime;

        switch (State)
        {
            case BirdState.Idle:
                UpdateIdle();
                break;
            case BirdState.Carried:
                if (hands.HoldProblem != HoldProblem.None)
                    BecomeUnstable();
                break;
            case BirdState.Unstable:
                UpdateUnstable();
                break;
            case BirdState.Failed:
                UpdateFailed();
                break;
            case BirdState.Completed:
                if (deltaTime > 0f)
                    MoveTo(Vector2.SmoothDamp(
                        transform.position, goalPosition, ref velocity, settleSmoothTime, maxFollowSpeed, deltaTime));
                break;
        }

        if (!IsHeld)
            return;

        if (!hands.BothAvailable)
        {
            velocity = Vector2.zero; // 追蹤中斷時雙手位置是舊的，小鳥停在原地
        }
        else if (deltaTime > 0f)
        {
            Vector2 next = Vector2.SmoothDamp(
                transform.position, HoldPoint, ref velocity, followSmoothTime, maxFollowSpeed, deltaTime);
            MoveUntilWall(next);
        }
    }

    /// <summary>檢查整段移動路徑，而不是只看終點，所以移動再快也不會穿牆。</summary>
    private void MoveUntilWall(Vector2 next)
    {
        Vector2 current = transform.position;
        Vector2 step = ClampToArea(next) - current;

        int hitCount = Physics2D.CircleCast(
            current, collisionRadius, step.normalized, wallFilter, wallHits, step.magnitude);

        if (hitCount == 0)
        {
            MoveTo(next);
            return;
        }

        float distance = step.magnitude;
        for (int i = 0; i < hitCount; i++)
            distance = Mathf.Min(distance, wallHits[i].distance);

        MoveTo(current + step.normalized * distance);
        Fail("HitWall", true);
    }

    private void UpdateIdle()
    {
        bool handsReady = hands.CanGrab && DistanceToHands <= grabDistance;

        if (!handsReady)
            waitForHandsOpen = false;
        else if (!waitForHandsOpen)
        {
            velocity = Vector2.zero;
            ChangeState(BirdState.Carried);
        }
    }

    private void BecomeUnstable()
    {
        Problem = hands.HoldProblem;
        ChangeState(BirdState.Unstable, Problem.ToString());
    }

    private void UpdateUnstable()
    {
        HoldProblem current = hands.HoldProblem;
        if (current == HoldProblem.None)
        {
            Problem = HoldProblem.None;
            ChangeState(BirdState.Carried, "Recovered");
            return;
        }

        Problem = current;
        if (stateTime >= GracePeriod)
            Fail(Problem.ToString(), false);
    }

    private void Fail(string reason, bool hitWall)
    {
        Problem = HoldProblem.None;
        HitWall = hitWall;
        failPosition = transform.position;
        waitForHandsOpen = true;
        ChangeState(BirdState.Failed, reason);
    }

    private void UpdateFailed()
    {
        float progress = Mathf.Clamp01(stateTime / returnDuration);
        MoveTo(Vector2.Lerp(failPosition, respawnPoint.position, Mathf.SmoothStep(0f, 1f, progress)));

        if (progress >= 1f)
            ChangeState(BirdState.Idle);
    }

    private void MoveTo(Vector2 position)
    {
        Vector2 clamped = ClampToArea(position);
        transform.position = new Vector3(clamped.x, clamped.y, hands.PlaneZ);
    }

    private Vector2 ClampToArea(Vector2 position)
    {
        return new Vector2(
            Mathf.Clamp(position.x, moveArea.xMin, moveArea.xMax),
            Mathf.Clamp(position.y, moveArea.yMin, moveArea.yMax));
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, collisionRadius);
    }

    private void ChangeState(BirdState newState, string reason = "")
    {
        State = newState;
        stateTime = 0f;
        Debug.Log("Bird " + newState + (reason.Length > 0 ? " - " + reason : ""));
    }
}
