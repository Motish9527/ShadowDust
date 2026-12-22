using UnityEngine;

/// <summary>
/// 用畫面表示吹氣，不收音：一團一團的白霧從玩家面前吹向牆面，越飛越大，碰到牆後往四周散開；牆上的霧從那一點被吹開。
/// 霧的濃度照第三關的 DemoFogController 計算，霧的材質用 ShadowDust/Demo Fog。
/// </summary>
[DefaultExecutionOrder(5)] // DemoFogController 在 Update 裡覆寫 PropertyBlock，這裡在 LateUpdate 補上
public class DemoBreath : MonoBehaviour
{
    private const int PointsPerWisp = 20;
    private const float PartInAir = 0.62f; // 一縷氣流的路程中，飛到牆之前佔多少

    [SerializeField] private DemoFogController fog;

    [SerializeField, Tooltip("霧的 Renderer，材質要用 ShadowDust/Demo Fog")]
    private Renderer fogRenderer;

    [SerializeField, Tooltip("氣流從哪裡吹出來（玩家嘴巴前方）")]
    private Transform mouth;

    [SerializeField, Tooltip("吹到牆上的哪裡")]
    private Transform blowSpot;

    [SerializeField, Tooltip("一縷氣流的樣板，執行時複製")]
    private LineRenderer wispTemplate;

    [SerializeField, Tooltip("一團團的白霧；位置由這裡設定，不用自己發射")]
    private ParticleSystem puffs;

    [Header("Air")]
    [SerializeField, Range(0, 60), Tooltip("幾縷細細的氣流，看得出方向")] private int wispCount = 9;

    [SerializeField, Range(8, 200), Tooltip("同時有幾團白霧")] private int puffCount = 80;

    [SerializeField, Range(0f, 1f)] private float puffAlpha = 0.2f;

    [SerializeField, Tooltip("白霧剛吹出來和散掉時的大小")] private Vector2 puffSize = new Vector2(0.35f, 2.2f);

    [SerializeField, Min(0.1f), Tooltip("一縷氣流從吹出到散掉要幾秒")]
    private float wispSeconds = 1.1f;

    [SerializeField, Min(0.1f), Tooltip("碰到牆後往外散開多遠")]
    private float spreadRadius = 3f;

    [SerializeField, Range(0f, 1f)] private float wispAlpha = 0.3f;

    [Header("Fog")]
    [SerializeField, Range(0f, 1f), Tooltip("全力吹的時候，送進 DemoFogController 的強度")]
    private float fogStrength = 0.4f;

    [SerializeField, Min(0f), Tooltip("全力吹的時候，霧被往外推多遠")]
    private float pushMax = 1.4f;

    private static readonly int BlowPosId = Shader.PropertyToID("_BlowPos");
    private static readonly int RadiusId = Shader.PropertyToID("_Radius");
    private static readonly int GustId = Shader.PropertyToID("_Gust");
    private static readonly int PushId = Shader.PropertyToID("_Push");
    private static readonly int LightColorId = Shader.PropertyToID("_LightColor");
    private static readonly int DarkColorId = Shader.PropertyToID("_DarkColor");

    /// <summary>一縷氣流或一團白霧；Line 是空的就是白霧。</summary>
    private class Wisp
    {
        public LineRenderer Line;
        public float Age = -1f; // 小於 0 表示沒在用
        public float Angle;
        public float Reach;
        public float Phase;
        public Vector3 Start;
    }

    private readonly Vector3[] points = new Vector3[PointsPerWisp];
    private Wisp[] wisps;
    private Wisp[] clouds;
    private ParticleSystem.Particle[] particles;
    private float cloudTimer;
    private MaterialPropertyBlock block;
    private float breath;
    private float push;
    private float spawnTimer;

    /// <summary>現在有沒有在吹。</summary>
    public bool IsBlowing { get; set; }

    /// <summary>整體亮度；氣流和霧不受燈光影響，淡入淡出時由示範流程設定。</summary>
    public float Brightness { get; set; }

    public float Density => fog.Density;

    /// <summary>霧全部散掉，不再飄回來。</summary>
    public void ClearFog()
    {
        fog.Dissipate();
    }

    private void Awake()
    {
        block = new MaterialPropertyBlock();
        wisps = new Wisp[wispCount];
        for (int i = 0; i < wisps.Length; i++)
        {
            LineRenderer line = Instantiate(wispTemplate, transform);
            line.gameObject.SetActive(true);
            line.useWorldSpace = true;
            line.enabled = false;
            wisps[i] = new Wisp { Line = line };
        }
        wispTemplate.gameObject.SetActive(false);

        clouds = new Wisp[puffCount];
        for (int i = 0; i < clouds.Length; i++)
            clouds[i] = new Wisp();
        particles = new ParticleSystem.Particle[puffCount];
    }

    private void Update()
    {
        breath = Mathf.MoveTowards(breath, IsBlowing ? 1f : 0f, Time.deltaTime / 0.35f);
        push = Mathf.Lerp(push, breath * pushMax, 1f - Mathf.Exp(-Time.deltaTime / (breath * pushMax > push ? 0.5f : 2.5f)));

        // 氣流先飛到牆邊，霧才開始散
        fog.SetExternalBlow(IsAirAtWall() ? breath * fogStrength : 0f);

        Advance(wisps, wispSeconds, ref spawnTimer);
        foreach (Wisp wisp in wisps)
        {
            wisp.Line.enabled = wisp.Age >= 0f;
            if (wisp.Age >= 0f)
                Draw(wisp);
        }

        Advance(clouds, wispSeconds * 1.35f, ref cloudTimer);
        DrawPuffs();
    }

    /// <summary>往前推進，並在吹氣時平均地補上新的。</summary>
    private void Advance(Wisp[] items, float seconds, ref float timer)
    {
        if (items.Length == 0)
            return;

        timer = IsBlowing ? timer + Time.deltaTime * breath : 0f;
        float interval = seconds / items.Length;
        foreach (Wisp item in items)
        {
            if (item.Age >= 0f)
            {
                item.Age += Time.deltaTime / seconds;
                if (item.Age >= 1f)
                    item.Age = -1f;
            }
            else if (timer >= interval)
            {
                timer -= interval;
                Launch(item);
            }
        }
    }

    private void DrawPuffs()
    {
        int count = 0;
        foreach (Wisp cloud in clouds)
        {
            if (cloud.Age < 0f)
                continue;

            float t = Mathf.Lerp(cloud.Age, 1f - (1f - cloud.Age) * (1f - cloud.Age), 0.6f); // 一開始快，碰到牆後慢下來
            float fade = Mathf.Clamp01(cloud.Age / 0.12f) * Mathf.Clamp01((1f - cloud.Age) / 0.5f);
            var color = new Color(0.93f, 0.96f, 1f, puffAlpha * fade * Brightness);
            particles[count++] = new ParticleSystem.Particle
            {
                position = PointOnPath(cloud, t),
                startSize = Mathf.Lerp(puffSize.x, puffSize.y, t),
                startColor = color,
                rotation = cloud.Phase * 36f + cloud.Age * 50f,
                startLifetime = 10f,
                remainingLifetime = 5f
            };
        }

        puffs.SetParticles(particles, count);
    }
    private bool IsAirAtWall()
    {
        foreach (Wisp cloud in clouds)
        {
            if (cloud.Age >= PartInAir * 0.6f)
                return true;
        }

        return false;
    }

    private void Launch(Wisp wisp)
    {
        wisp.Age = 0f;
        wisp.Angle = Random.Range(0f, Mathf.PI * 2f);
        wisp.Reach = Random.Range(0.55f, 1f) * spreadRadius;
        wisp.Phase = Random.Range(0f, 10f);
        wisp.Start = mouth.position + (Vector3)(Random.insideUnitCircle * 0.12f);
    }

    private void Draw(Wisp wisp)
    {
        // 頭先走，尾巴慢慢跟上
        float head = Mathf.Min(1f, wisp.Age * 1.35f);
        float tail = Mathf.Max(0f, head - 0.38f + Mathf.Max(0f, wisp.Age - 0.74f));
        for (int i = 0; i < PointsPerWisp; i++)
            points[i] = PointOnPath(wisp, Mathf.Lerp(tail, head, i / (PointsPerWisp - 1f)));

        wisp.Line.positionCount = PointsPerWisp;
        wisp.Line.SetPositions(points);

        float alpha = wispAlpha * Mathf.Sin(Mathf.PI * Mathf.Clamp01(wisp.Age * 0.95f + 0.05f)) * Brightness;
        var clear = new Color(1f, 1f, 1f, 0f);
        var solid = new Color(1f, 1f, 1f, alpha);
        wisp.Line.startColor = clear;
        wisp.Line.endColor = solid;
    }

    private Vector3 PointOnPath(Wisp wisp, float t)
    {
        var outward = new Vector3(Mathf.Cos(wisp.Angle), Mathf.Sin(wisp.Angle), 0f);
        Vector3 hit = blowSpot.position + outward * 0.35f;
        Vector3 wave = new Vector3(Mathf.Sin(t * 9f + wisp.Phase), Mathf.Cos(t * 8f + wisp.Phase), 0f);

        if (t < PartInAir)
        {
            float along = t / PartInAir;
            return Vector3.Lerp(wisp.Start, hit, along) + outward * (0.25f * along * along) + wave * (0.07f * along);
        }

        float spread = (t - PartInAir) / (1f - PartInAir);
        var swirl = new Vector3(-outward.y, outward.x, 0f);
        return hit + outward * (0.25f + wisp.Reach * spread) + swirl * (0.5f * spread * spread) + wave * 0.07f;
    }

    private void LateUpdate()
    {
        Bounds bounds = fogRenderer.bounds;
        Material material = fogRenderer.sharedMaterial;
        Color tint = new Color(Brightness, Brightness, Brightness, 1f);

        fogRenderer.GetPropertyBlock(block);
        block.SetVector(BlowPosId, blowSpot.position);
        block.SetFloat(RadiusId, new Vector2(bounds.extents.x, bounds.extents.y).magnitude * 1.4f);
        block.SetFloat(GustId, breath);
        block.SetFloat(PushId, push);
        block.SetColor(LightColorId, material.GetColor(LightColorId) * tint);
        block.SetColor(DarkColorId, material.GetColor(DarkColorId) * tint);
        fogRenderer.SetPropertyBlock(block);
    }
}
