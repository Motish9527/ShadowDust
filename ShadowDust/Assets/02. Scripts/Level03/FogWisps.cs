using UnityEngine;

/// <summary>
/// 房間濃霧裡慢慢飄的霧團：內建的場景霧是靜止的，靠這些粒子讓霧看起來在流動。
/// 吹氣時（FogController.BlowStrength）把霧團往遠離鏡頭的方向推開，停下來慢慢停住；
/// 霧色跟著 FogController，霧越濃霧團越明顯，吹散時跟著淡到完全不見。只負責好看，遮住壁畫靠的是場景霧。
/// 粒子系統在執行時用程式建立，範圍相對這個物件（擺在牆面前，-z 朝玩家）。
/// </summary>
[RequireComponent(typeof(FogController))]
public class FogWisps : MonoBehaviour
{
    private static readonly int TintId = Shader.PropertyToID("_Tint");

    [SerializeField, Tooltip("材質用 ShadowDust/Fog Wisp")]
    private Material material;

    [Header("Area")]
    [SerializeField, Tooltip("霧團飄的範圍中心，相對這個物件；-z 是往玩家那邊")]
    private Vector3 areaCenter = new Vector3(0f, 0.5f, -5.5f);
    [SerializeField, Tooltip("霧團飄的範圍大小（公尺）；別碰到玩家的頭（PC 離牆約 18 公尺，頭盔約 12 公尺）")]
    private Vector3 areaSize = new Vector3(18f, 6f, 7f);

    [Header("Wisps")]
    [SerializeField, Range(1, 64), Tooltip("同時有幾團；頭盔上每團都是大片半透明，別放太多")]
    private int count = 22;
    [SerializeField, Tooltip("每團的大小（公尺）")]
    private Vector2 sizeRange = new Vector2(3f, 6f);
    [SerializeField, Tooltip("每團存在幾秒")]
    private Vector2 lifetimeRange = new Vector2(14f, 22f);
    [SerializeField, Min(0f), Tooltip("平常飄動的速度（公尺/秒）")]
    private float driftSpeed = 0.2f;

    [Header("Opacity")]
    [SerializeField, Range(0f, 1f), Tooltip("霧最濃時霧團的不透明度；霧越淡越透明，吹散時完全不見")]
    private float thickAlpha = 0.6f;

    [Header("Blow")]
    [SerializeField, Min(0f), Tooltip("全力吹氣時把霧團往外推的加速度（公尺/秒²）")]
    private float blowForce = 4f;
    [SerializeField, Min(0.01f), Tooltip("霧團速度收掉的時間常數（秒），越大被吹開後飄越久")]
    private float settle = 1.5f;

    private FogController fog;
    private ParticleSystem system;
    private ParticleSystemRenderer wispRenderer;
    private ParticleSystem.Particle[] particles;
    private MaterialPropertyBlock properties;

    private void Awake()
    {
        fog = GetComponent<FogController>();
        if (material == null)
        {
            Debug.LogError("FogWisps 沒有指定材質。", this);
            enabled = false;
            return;
        }

        Build();
    }

    // FogController 在 Update 算好濃度與吹氣，轉場在 LateUpdate 調暗霧色，這裡同一格跟上
    private void LateUpdate()
    {
        // 看不見的時候不畫，頭盔上省掉大片半透明；粒子照樣在跑，霧回來時已經飄滿
        float alpha = thickAlpha * fog.Density;
        wispRenderer.enabled = fog.Shown && alpha > 0f;
        if (!wispRenderer.enabled)
            return;

        Color tint = fog.CurrentColor;
        tint.a = alpha;
        properties ??= new MaterialPropertyBlock();
        properties.SetColor(TintId, tint);
        wispRenderer.SetPropertyBlock(properties);

        Push(Time.deltaTime, fog.BlowStrength);
    }

    private void OnDestroy()
    {
        if (system != null)
            Destroy(system.gameObject);
    }

    /// <summary>吹氣把霧團往遠離鏡頭的方向推（偏水平），不吹時速度慢慢收掉，剩下雜訊的飄動。</summary>
    private void Push(float deltaTime, float blow)
    {
        Camera camera = Camera.main;
        if (camera == null)
            return;

        particles ??= new ParticleSystem.Particle[count];
        int alive = system.GetParticles(particles);
        Vector3 eye = camera.transform.position;
        float keep = Mathf.Exp(-deltaTime / settle);

        for (int i = 0; i < alive; i++)
        {
            Vector3 away = particles[i].position - eye;
            away.y *= 0.3f;
            Vector3 velocity = particles[i].velocity * keep;
            if (blow > 0f)
                velocity += away.normalized * (blowForce * blow * deltaTime);
            particles[i].velocity = velocity;
        }

        system.SetParticles(particles, alive);
    }

    private void Build()
    {
        var holder = new GameObject("Fog Wisps（執行時產生）");
        holder.transform.SetPositionAndRotation(transform.position + transform.rotation * areaCenter, transform.rotation);
        holder.transform.SetParent(transform, true);

        system = holder.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); // 先停下來才能改 duration

        ParticleSystem.MainModule main = system.main;
        main.duration = 10f;
        main.loop = true;
        main.prewarm = true; // 一進場就已經飄滿
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetimeRange.x, lifetimeRange.y);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(sizeRange.x, sizeRange.y);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = Color.white;
        main.maxParticles = count;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;

        ParticleSystem.EmissionModule emission = system.emission;
        emission.rateOverTime = count / Mathf.Max(0.1f, (lifetimeRange.x + lifetimeRange.y) * 0.5f);

        ParticleSystem.ShapeModule shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = areaSize;

        ParticleSystem.NoiseModule noise = system.noise;
        noise.enabled = true;
        noise.strength = driftSpeed;
        noise.frequency = 0.15f;
        noise.scrollSpeed = 0.05f;
        noise.quality = ParticleSystemNoiseQuality.Low;

        ParticleSystem.RotationOverLifetimeModule rotation = system.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-0.12f, 0.12f);

        var fade = new Gradient();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
        ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
        color.enabled = true;
        color.color = fade;

        wispRenderer = holder.GetComponent<ParticleSystemRenderer>();
        wispRenderer.sharedMaterial = material;
        wispRenderer.renderMode = ParticleSystemRenderMode.Billboard;
        wispRenderer.alignment = ParticleSystemRenderSpace.Facing; // 頭盔轉頭時霧團不會跟著轉
        wispRenderer.sortMode = ParticleSystemSortMode.Distance;
        wispRenderer.maxParticleSize = 4f; // 靠近時別被縮小
        wispRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        wispRenderer.receiveShadows = false;
        wispRenderer.enabled = fog.Shown;

        system.Play();
    }
}
