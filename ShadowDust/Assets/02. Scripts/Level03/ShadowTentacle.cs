using UnityEngine;

public enum TentacleState
{
    Hidden,
    Emerging,   // 從地板冒出一小段，作為攻擊預警
    Extending,  // 伸向手影
    Holding,    // 纏住手影並跟著移動
    Retracting  // 縮回地板
}

/// <summary>
/// 一條黑影觸手：從地板長出，沿曲線伸向目標並纏繞。只負責外觀與動作，
/// 什麼時候攻擊、抓哪隻手由 ShadowAttackController 決定。
/// </summary>
[RequireComponent(typeof(LineRenderer))]
[DefaultExecutionOrder(14)] // 等 ShadowAttackController 更新完目標位置
public class ShadowTentacle : MonoBehaviour
{
    private const int BodyPoints = 32;
    private const int CoilPoints = 24;

    private static readonly int PulseId = Shader.PropertyToID("_Pulse");
    private static readonly int RippleId = Shader.PropertyToID("_Ripple");

    [SerializeField, Tooltip("觸手根部的黑影；可留空")]
    private Renderer puddle;
    [SerializeField, Tooltip("預警冒泡與掙脫時噴出的碎滴；可留空")]
    private ParticleSystem droplets;

    [Header("Motion")]
    [SerializeField, Min(0.01f), Tooltip("從地板伸到手影要幾秒")]
    private float extendDuration = 0.45f;
    [SerializeField, Min(0.01f), Tooltip("從手影縮回地板要幾秒")]
    private float retractDuration = 0.5f;
    [SerializeField, Min(0.01f), Tooltip("抓到後，纏繞起來要幾秒")]
    private float coilDuration = 0.25f;
    [SerializeField, Range(0f, 0.5f), Tooltip("預警時先冒出多長（整條的比例）")]
    private float emergeReach = 0.22f;

    [Header("Shape")]
    [SerializeField, Min(0f), Tooltip("纏繞手影的半徑")]
    private float coilRadius = 0.6f;
    [SerializeField, Min(0f), Tooltip("纏繞幾圈")]
    private float coilTurns = 1.4f;
    [SerializeField, Min(0f), Tooltip("左右擺動的幅度")]
    private float swayAmount = 0.3f;
    [SerializeField, Min(0f), Tooltip("左右擺動的速度")]
    private float swaySpeed = 4f;
    [SerializeField, Min(0f), Tooltip("根部黑影的直徑")]
    private float puddleSize = 2.4f;

    [Header("Liquid")]
    [SerializeField, Min(0f), Tooltip("抓住時收緊的幅度（半徑的比例）")]
    private float squeezeAmount = 0.12f;
    [SerializeField, Min(0f), Tooltip("抓住時每秒收緊幾次")]
    private float squeezeRate = 1.5f;
    [SerializeField, Min(0f), Tooltip("預警時每秒冒出幾顆碎滴")]
    private float bubbleRate = 28f;
    [SerializeField, Min(0), Tooltip("掙脫時噴出幾顆碎滴")]
    private int breakDroplets = 45;

    private readonly Vector3[] points = new Vector3[BodyPoints + CoilPoints];
    private LineRenderer line;
    private MaterialPropertyBlock properties;
    private float pendingBubbles;
    private Vector3 basePosition;
    private Vector3 target;
    private float emergeDuration;
    private float reach; // 目前伸出多少，0 在地板、1 到達目標
    private float coil;  // 目前纏繞多少，0～1
    private float time;

    public TentacleState State { get; private set; } = TentacleState.Hidden;

    private void Awake()
    {
        Initialize();
    }

    private void Initialize()
    {
        line = GetComponent<LineRenderer>();
        line.useWorldSpace = true;
        properties = new MaterialPropertyBlock();
        Redraw();
    }

    /// <summary>從地板冒出來，開始預警。</summary>
    public void Emerge(Vector3 floorPosition, Vector3 targetPosition, float duration)
    {
        basePosition = floorPosition;
        target = targetPosition;
        emergeDuration = Mathf.Max(0.01f, duration);
        reach = 0f;
        coil = 0f;
        State = TentacleState.Emerging;
    }

    /// <summary>伸向目標；到達後自動變成 Holding。</summary>
    public void Extend()
    {
        State = TentacleState.Extending;
    }

    public void Retract()
    {
        if (State != TentacleState.Hidden)
            State = TentacleState.Retracting;
    }

    /// <summary>被掙斷：噴出碎滴後縮回。</summary>
    public void Break()
    {
        if (droplets != null)
        {
            // 從纏繞處往下，離手影越近噴得越多
            for (int i = 0; i < breakDroplets; i++)
            {
                int index = Mathf.FloorToInt(Mathf.Lerp(line.positionCount - 1, BodyPoints / 2, Random.value * Random.value));
                Vector2 spray = Random.insideUnitCircle * 3.5f;
                EmitDroplet(points[index], new Vector3(spray.x, spray.y + 1.5f, 0f), Random.Range(0.06f, 0.2f));
            }
        }

        Retract();
    }

    /// <summary>更新目標位置，讓觸手跟著手影移動。</summary>
    public void Follow(Vector3 targetPosition)
    {
        target = targetPosition;
    }

    private void Update()
    {
        Step(Time.deltaTime);
    }

    private void Step(float deltaTime)
    {
        time += deltaTime;

        switch (State)
        {
            case TentacleState.Emerging:
                reach = Mathf.MoveTowards(reach, emergeReach, emergeReach * deltaTime / emergeDuration);
                EmitBubbles(deltaTime);
                break;
            case TentacleState.Extending:
                reach = Mathf.MoveTowards(reach, 1f, deltaTime / extendDuration);
                if (reach >= 1f)
                    State = TentacleState.Holding;
                break;
            case TentacleState.Holding:
                coil = Mathf.MoveTowards(coil, 1f, deltaTime / coilDuration);
                break;
            case TentacleState.Retracting:
                coil = 0f;
                reach = Mathf.MoveTowards(reach, 0f, deltaTime / retractDuration);
                if (reach <= 0f)
                    State = TentacleState.Hidden;
                break;
        }

        Redraw();
    }

    private void EmitBubbles(float deltaTime)
    {
        if (droplets == null)
            return;

        for (pendingBubbles += bubbleRate * deltaTime; pendingBubbles >= 1f; pendingBubbles -= 1f)
        {
            Vector2 offset = Random.insideUnitCircle * puddleSize * 0.3f;
            Vector3 position = basePosition + new Vector3(offset.x, 0f, offset.y * 0.5f);
            var velocity = new Vector3(Random.Range(-0.5f, 0.5f), Random.Range(1.2f, 3.2f), 0f);
            EmitDroplet(position, velocity, Random.Range(0.06f, 0.16f));
        }
    }

    private void EmitDroplet(Vector3 position, Vector3 velocity, float size)
    {
        var droplet = new ParticleSystem.EmitParams
        {
            position = position,
            velocity = velocity,
            startSize = size
        };
        droplets.Emit(droplet, 1);
    }

    private void SetLiquid(Renderer target, int property, float value)
    {
        target.GetPropertyBlock(properties);
        properties.SetFloat(property, value);
        target.SetPropertyBlock(properties);
    }

    private void Redraw()
    {
        bool isVisible = State != TentacleState.Hidden;
        line.enabled = isVisible;
        if (puddle != null)
            puddle.gameObject.SetActive(isVisible);

        if (!isVisible)
            return;

        // 從目標右側由下往上接近，才能順著方向纏繞
        // 抓住後一下一下地收緊：快速縮小，再慢慢鬆開
        float squeeze = Mathf.Pow(1f - Mathf.Repeat(time * squeezeRate, 1f), 2f) * squeezeAmount * coil;
        float gripRadius = coilRadius * (1f - squeeze);
        Vector3 end = target + Vector3.right * gripRadius;
        float height = Mathf.Max(1f, end.y - basePosition.y);
        Vector3 control1 = basePosition + Vector3.up * height * 0.5f;
        Vector3 control2 = end + Vector3.down * height * 0.4f;

        for (int i = 0; i < BodyPoints; i++)
        {
            float t = reach * i / (BodyPoints - 1);
            Vector3 point = Bezier(basePosition, control1, control2, end, t);
            // 根部與尾端不擺動，中段擺動最大；剛冒出來時尾端也會擺，像在找目標
            point.x += Mathf.Sin(time * swaySpeed + t * 7f) * swayAmount * Mathf.Sin(Mathf.PI * t);
            points[i] = point;
        }

        for (int i = 0; i < CoilPoints; i++)
        {
            float progress = coil * (i + 1) / CoilPoints;
            float angle = progress * coilTurns * Mathf.PI * 2f;
            float radius = gripRadius * (1f - 0.35f * progress);
            points[BodyPoints + i] = target + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius;
        }

        line.positionCount = coil > 0f ? points.Length : BodyPoints;
        line.SetPositions(points);
        SetLiquid(line, PulseId, coil);

        if (puddle != null)
        {
            float size = puddleSize * Mathf.Clamp01(reach / Mathf.Max(0.01f, emergeReach));
            puddle.transform.position = basePosition;
            puddle.transform.localScale = new Vector3(size, size * 0.6f, 1f);
            SetLiquid(puddle, RippleId, State == TentacleState.Emerging ? 1f : 0.25f);
        }
    }

    private static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float s = 1f - t;
        return s * s * s * a + 3f * s * s * t * b + 3f * s * t * t * c + t * t * t * d;
    }
}
