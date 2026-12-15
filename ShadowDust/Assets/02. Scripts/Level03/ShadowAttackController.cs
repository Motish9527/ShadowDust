using UnityEngine;

public enum AttackState
{
    Inactive, // 沒有啟動攻擊
    Waiting,  // 等待下一次攻擊
    Warning,  // 觸手冒出地板預警
    Reaching, // 觸手伸向手影
    Holding   // 抓住一隻手
}

/// <summary>
/// 觸手攻擊：每隔一段時間隨機抓住一隻追蹤中的手，玩家掙脫後重新計時。
/// 獨立於關卡流程，關卡只需呼叫 BeginAttacks() 與 StopAttacks()。
/// </summary>
[DefaultExecutionOrder(12)] // 等 HandGestureDetector 算完這一幀的手
public class ShadowAttackController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private HandGestureDetector hands;
    [SerializeField] private ShadowTentacle tentacle;
    [SerializeField] private HardwareBridge hardware;

    [Header("Timing")]
    [SerializeField, Tooltip("進入場景就開始攻擊，方便單獨測試；接上關卡流程後關閉")]
    private bool beginOnStart;
    [SerializeField, Min(0f), Tooltip("兩次攻擊間隔幾秒，從開始或上次放手算起")]
    private float attackInterval = 8f;
    [SerializeField, Min(0f), Tooltip("攻擊前預警幾秒")]
    private float warningDuration = 1f;
    [SerializeField, Min(0f), Tooltip("手消失超過幾秒就取消攻擊或解除束縛")]
    private float trackingLossGracePeriod = 0.5f;

    [Header("Escape")]
    [SerializeField, Tooltip("測試用的掙脫按鍵")]
    private KeyCode escapeKey = KeyCode.Space;

    [Header("Tentacle Base")]
    [SerializeField, Tooltip("地板表面的高度")]
    private float floorY = -4.47f;
    [SerializeField, Tooltip("根部的 z，越小離牆越遠")]
    private float floorZ = -1f;
    [SerializeField, Min(0f), Tooltip("根部離房間中央最遠多少（左右對稱）")]
    private float maxBaseX = 7f;
    [SerializeField, Min(0f), Tooltip("根部離手影正下方最多偏移多少")]
    private float baseRandomOffset = 1.5f;

    private HandGestureDetector.Hand target;
    private float stateTime;

    public AttackState State { get; private set; } = AttackState.Inactive;

    /// <summary>離下一次攻擊還有幾秒。</summary>
    public float TimeUntilAttack => Mathf.Max(0f, attackInterval - stateTime);

    /// <summary>開始週期性攻擊。</summary>
    public void BeginAttacks()
    {
        if (State == AttackState.Inactive)
            ChangeState(AttackState.Waiting);
    }

    /// <summary>停止攻擊並解除所有束縛。</summary>
    public void StopAttacks()
    {
        FreeTarget();
        tentacle.Retract();
        ChangeState(AttackState.Inactive);
        hardware.ReleaseAll();
    }

    /// <summary>掙脫目前的束縛；沒有被抓住時不作用。之後可由硬體端呼叫。</summary>
    public void Escape()
    {
        if (State != AttackState.Holding)
            return;

        tentacle.Break();
        EndAttack();
        hardware.EscapeSuccess();
    }

    private void Start()
    {
        if (hands == null || tentacle == null || hardware == null)
        {
            Debug.LogError("ShadowAttackController 沒有指定 HandGestureDetector、ShadowTentacle 或 HardwareBridge。", this);
            enabled = false;
            return;
        }

        if (beginOnStart)
            BeginAttacks();
    }

    private void OnDisable()
    {
        if (target != null)
            EndAttack();
    }

    private void Update()
    {
        if (Input.GetKeyDown(escapeKey))
            Escape();

        Step(Time.deltaTime);
    }

    private void Step(float deltaTime)
    {
        stateTime += deltaTime;

        if (State == AttackState.Waiting)
        {
            if (stateTime >= attackInterval && tentacle.State == TentacleState.Hidden)
                TryBeginWarning();
            return;
        }

        if (State == AttackState.Inactive)
            return;

        if (target.LostTime > trackingLossGracePeriod)
        {
            EndAttack();
            return;
        }

        tentacle.Follow(target.PalmPosition);

        if (State == AttackState.Warning && stateTime >= warningDuration)
        {
            tentacle.Extend();
            ChangeState(AttackState.Reaching);
        }
        else if (State == AttackState.Reaching && tentacle.State == TentacleState.Holding)
        {
            target.IsRestrained = true;
            ChangeState(AttackState.Holding);
            hardware.Grab(target.Side);
        }
    }

    private void TryBeginWarning()
    {
        target = PickTarget();
        if (target == null)
            return; // 沒有看到手，等手出現再攻擊

        float x = target.PalmPosition.x + Random.Range(-baseRandomOffset, baseRandomOffset);
        var root = new Vector3(Mathf.Clamp(x, -maxBaseX, maxBaseX), floorY, floorZ);
        tentacle.Emerge(root, target.PalmPosition, warningDuration);
        ChangeState(AttackState.Warning);
    }

    private HandGestureDetector.Hand PickTarget()
    {
        bool hasLeft = hands.Left.IsTracked;
        bool hasRight = hands.Right.IsTracked;

        if (hasLeft && hasRight)
            return Random.value < 0.5f ? hands.Left : hands.Right;
        if (hasLeft)
            return hands.Left;
        return hasRight ? hands.Right : null;
    }

    /// <summary>結束這次攻擊，重新開始計時。</summary>
    private void EndAttack()
    {
        FreeTarget();
        tentacle.Retract();
        ChangeState(AttackState.Waiting);
    }

    private void FreeTarget()
    {
        if (target == null)
            return;

        target.IsRestrained = false;
        if (hardware != null)
            hardware.Release(target.Side);
        target = null;
    }

    private void ChangeState(AttackState newState)
    {
        State = newState;
        stateTime = 0f;
        Debug.Log("Shadow Attack " + newState + (target != null ? " - " + target.Side : ""));
    }
}
