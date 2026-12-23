using UnityEngine;

/// <summary>
/// 壁畫流出的黑液：沿著牆面往下流，到地板後匯成一片黑影。
/// 只負責外觀，流到地板後由 Level03Controller 啟動觸手攻擊。
/// </summary>
public class CorruptionController : MonoBehaviour
{
    private enum Phase { Hidden, Flowing, Formed, Receding }

    private const int PointsPerDrip = 16;

    [SerializeField, Tooltip("每條黑液一個 LineRenderer，從物件所在位置往下流")]
    private LineRenderer[] drips = new LineRenderer[0];
    [SerializeField, Tooltip("地板上的黑影（Quad）")]
    private Transform pool;
    [SerializeField, Tooltip("壁畫下緣滲出黑液的地方（Quad）；可留空")]
    private Transform seep;

    [Header("Timing")]
    [SerializeField, Min(0.01f), Tooltip("最慢的一條流到地板要幾秒")]
    private float flowDuration = 2.5f;
    [SerializeField, Min(0.01f), Tooltip("流到地板後，黑影擴散要幾秒")]
    private float poolDuration = 1.2f;
    [SerializeField, Min(0.01f), Tooltip("結局時消散要幾秒")]
    private float recedeDuration = 1.5f;

    [Header("Look")]
    [SerializeField, Tooltip("顯示從壁畫往下流的黑液線和壁畫下緣的滲出；關掉時只剩地板黑影，時間流程不變")]
    private bool showDrips = false;

    [Header("Shape")]
    [SerializeField, Tooltip("地板表面的高度")]
    private float floorY = -4.5f;
    [SerializeField, Min(0f), Tooltip("黑液左右彎曲的幅度")]
    private float wobble = 0.08f;

    private readonly Vector3[] points = new Vector3[PointsPerDrip];
    private Phase phase = Phase.Hidden;
    private Vector3 poolScale;
    private Vector3 seepScale;
    private float[] dripWidths;
    private float flow;   // 0～1，流下的進度
    private float spread; // 0～1，地板黑影擴散的進度
    private float amount = 1f; // 消散時由 1 降到 0

    /// <summary>黑液已流到地板並形成黑影。</summary>
    public bool IsFormed => phase == Phase.Formed;

    /// <summary>開始流出黑液。</summary>
    public void Begin()
    {
        if (phase == Phase.Hidden)
            phase = Phase.Flowing;
    }

    /// <summary>黑影消散。</summary>
    public void Recede()
    {
        if (phase != Phase.Hidden)
            phase = Phase.Receding;
    }

    private void Awake()
    {
        Initialize();
    }

    private void Initialize()
    {
        poolScale = pool.localScale;
        if (seep != null)
            seepScale = seep.localScale;
        dripWidths = new float[drips.Length];
        for (int i = 0; i < drips.Length; i++)
            dripWidths[i] = drips[i].widthMultiplier;

        Redraw();
    }

    private void Update()
    {
        Step(Time.deltaTime);
    }

    private void Step(float deltaTime)
    {
        switch (phase)
        {
            case Phase.Flowing:
                if (flow < 1f)
                {
                    flow = Mathf.MoveTowards(flow, 1f, deltaTime / flowDuration);
                }
                else
                {
                    spread = Mathf.MoveTowards(spread, 1f, deltaTime / poolDuration);
                    if (spread >= 1f)
                        phase = Phase.Formed;
                }
                Redraw();
                break;
            case Phase.Receding:
                amount = Mathf.MoveTowards(amount, 0f, deltaTime / recedeDuration);
                if (amount <= 0f)
                    phase = Phase.Hidden;
                Redraw();
                break;
        }
    }

    private void Redraw()
    {
        for (int i = 0; i < drips.Length; i++)
            DrawDrip(i);

        pool.gameObject.SetActive(phase != Phase.Hidden && spread > 0f);
        pool.localScale = poolScale * (Mathf.SmoothStep(0f, 1f, spread) * amount);

        if (seep != null)
        {
            // 比黑液早一點滲出來，先往兩側擴散再變厚
            float soak = Mathf.Clamp01(flow * 2.5f);
            seep.gameObject.SetActive(showDrips && phase != Phase.Hidden && soak > 0f);
            seep.localScale = new Vector3(seepScale.x * Mathf.Sqrt(soak), seepScale.y * soak * amount, seepScale.z);
        }
    }

    private void DrawDrip(int index)
    {
        LineRenderer drip = drips[index];

        // 每條的速度不同，最慢的剛好用完 flowDuration
        float speed = 1f + 0.8f * Mathf.Repeat(index * 0.618f, 1f);
        float progress = Mathf.Clamp01(flow * speed);
        progress *= progress; // 一開始慢慢滲出，之後越流越快

        drip.enabled = showDrips && phase != Phase.Hidden && progress > 0f;
        if (!drip.enabled)
            return;

        Vector3 top = drip.transform.position;
        float length = (top.y - floorY) * progress;
        for (int i = 0; i < PointsPerDrip; i++)
        {
            float down = length * i / (PointsPerDrip - 1);
            float bend = Mathf.Sin(down * 2.3f + index * 1.7f) * wobble;
            points[i] = new Vector3(top.x + bend, top.y - down, top.z);
        }

        drip.useWorldSpace = true;
        drip.positionCount = PointsPerDrip;
        drip.SetPositions(points);
        drip.widthMultiplier = dripWidths[index] * amount;
    }
}
