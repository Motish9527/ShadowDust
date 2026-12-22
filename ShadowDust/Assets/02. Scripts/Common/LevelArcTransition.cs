using UnityEngine;

/// <summary>
/// 關卡之間的弧線轉場：從上一關的牆面沿圓弧轉到這一關的牆面。
/// 兩關是同一間墓室，但場景的方向不同，所以開頭先擺成上一關的樣子；
/// 轉到牆角時火把熄滅，趁暗換成這一關的布景，再重新點亮。
/// </summary>
public class LevelArcTransition : LevelCutscene
{
    [Header("Arc")]
    [SerializeField, Tooltip("弧線的圓心（房間中心），由 Timeline 從 -90 度轉到 0 度")]
    private Transform pivot;

    [SerializeField, Range(-90f, 0f), Tooltip("轉到幾度時換布景；鏡頭要在牆角，兩側被換掉的牆才都在畫面外")]
    private float swapAngle = -45f;

    [SerializeField, Tooltip("整體亮度隨時間（秒）的變化，1 為正常亮度")]
    private AnimationCurve brightness = AnimationCurve.Constant(0f, 5f, 1f);

    [SerializeField, Range(0f, 1f), Tooltip("最暗時保留多少環境光")]
    private float darkestAmbient = 0.2f;

    [Header("Set")]
    [SerializeField, Tooltip("上一關的火把、牆面與機關，換布景時關閉")]
    private GameObject[] previousSet = new GameObject[0];

    [SerializeField, Tooltip("這一關的火把、牆面與機關，換布景時才開啟")]
    private GameObject[] currentSet = new GameObject[0];

    [SerializeField, Tooltip("照著牆面的燈；換布景前照上一關的牆，之後照這一關的牆")]
    private Light[] wallLights = new Light[0];

    [SerializeField, Tooltip("不受燈光影響的霧（ShadowDust/Wall Fog），讓它跟著變暗；沒有就留空")]
    private Renderer fog;

    [SerializeField]
    private ReflectionProbe reflectionProbe;

    private const float FlameOutBrightness = 0.5f;
    private static readonly int LightColorId = Shader.PropertyToID("_LightColor");
    private static readonly int DarkColorId = Shader.PropertyToID("_DarkColor");

    private Color ambient;
    private float[] wallLightIntensities;
    private Pose[] wallLightPoses;
    private Light[] torchLights;
    private ParticleSystem[] flames;
    private MaterialPropertyBlock fogProperties;
    private bool isSwapped;

    protected override void OnCutsceneBegin()
    {
        ambient = RenderSettings.ambientLight;
        wallLightIntensities = new float[wallLights.Length];
        wallLightPoses = new Pose[wallLights.Length];

        Quaternion toPrevious = Quaternion.Euler(0f, -90f, 0f);
        for (int i = 0; i < wallLights.Length; i++)
        {
            Transform light = wallLights[i].transform;
            wallLightIntensities[i] = wallLights[i].intensity;
            wallLightPoses[i] = new Pose(light.position, light.rotation);
            light.SetPositionAndRotation(
                pivot.position + toPrevious * (light.position - pivot.position),
                toPrevious * light.rotation);
        }

        SetActive(previousSet, true);
        SetActive(currentSet, false);
        FindTorches(previousSet);
    }

    protected override void OnCutsceneEnd()
    {
        Swap();

        RenderSettings.ambientLight = ambient;
        for (int i = 0; i < wallLights.Length; i++)
            wallLights[i].intensity = wallLightIntensities[i];
        SetFlames(true);

        // 反射探針只在載入時拍一次，當時還是上一關的布景
        if (reflectionProbe != null)
            reflectionProbe.RenderProbe();
    }

    // 火把的亮度由 TorchFlicker 在 Update 設定，之後再乘上整體亮度
    private void LateUpdate()
    {
        if (!IsPlaying)
            return;

        if (!isSwapped && Mathf.DeltaAngle(0f, pivot.localEulerAngles.y) >= swapAngle)
            Swap();

        float level = Mathf.Clamp01(brightness.Evaluate(CutsceneTime));
        RenderSettings.ambientLight = ambient * Mathf.Lerp(darkestAmbient, 1f, level);

        for (int i = 0; i < wallLights.Length; i++)
            wallLights[i].intensity = wallLightIntensities[i] * level;
        foreach (Light torch in torchLights)
            torch.intensity *= level;

        SetFlames(level >= FlameOutBrightness);
        TintFog(Mathf.Lerp(darkestAmbient * darkestAmbient, 1f, level)); // 霧比牆面亮，要壓得更暗
    }

    // FogController 每幀會重設 PropertyBlock，所以要在它之後加上顏色；轉場結束後自然恢復原色
    private void TintFog(float amount)
    {
        if (fog == null || !isSwapped)
            return;

        fogProperties ??= new MaterialPropertyBlock();
        fog.GetPropertyBlock(fogProperties);
        Material material = fog.sharedMaterial;
        fogProperties.SetColor(LightColorId, material.GetColor(LightColorId) * new Color(amount, amount, amount, 1f));
        fogProperties.SetColor(DarkColorId, material.GetColor(DarkColorId) * new Color(amount, amount, amount, 1f));
        fog.SetPropertyBlock(fogProperties);
    }

    private void Swap()
    {
        if (isSwapped)
            return;

        isSwapped = true;
        SetActive(previousSet, false);
        SetActive(currentSet, true);
        FindTorches(currentSet);

        for (int i = 0; i < wallLights.Length; i++)
            wallLights[i].transform.SetPositionAndRotation(wallLightPoses[i].position, wallLightPoses[i].rotation);
    }

    private void FindTorches(GameObject[] set)
    {
        var lights = new System.Collections.Generic.List<Light>();
        var particles = new System.Collections.Generic.List<ParticleSystem>();
        foreach (GameObject item in set)
        {
            foreach (TorchFlicker torch in item.GetComponentsInChildren<TorchFlicker>(true))
                lights.Add(torch.GetComponent<Light>());
            particles.AddRange(item.GetComponentsInChildren<ParticleSystem>(true));
        }

        torchLights = lights.ToArray();
        flames = particles.ToArray();
    }

    private void SetFlames(bool burning)
    {
        foreach (ParticleSystem flame in flames)
        {
            ParticleSystem.EmissionModule emission = flame.emission;
            emission.enabled = burning;
        }
    }

    private static void SetActive(GameObject[] set, bool active)
    {
        foreach (GameObject item in set)
            item.SetActive(active);
    }
}
