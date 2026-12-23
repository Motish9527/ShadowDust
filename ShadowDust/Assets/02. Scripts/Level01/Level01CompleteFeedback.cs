using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Level001 拼圖全部拼完時：每片碎片的邊緣沿著形狀亮一圈金光再淡掉，接著收緊拉繩（Arduino 的 l），
/// 拉住一下後放鬆（r），換關前回到全鬆，Level002 的抽動才不會被擋掉。
/// 光是碎片形狀往外放大的一圈（Resources 裡的 PuzzleEdgeMask、PuzzleEdgeGlow），不改碎片本身的材質。
/// 不需要放進場景：進 Level001 時自動加到 Level01Controller 上；要調數字，Play 時在 Inspector 改。
/// </summary>
public class Level01CompleteFeedback : MonoBehaviour
{
    const string SceneName = "Level001";

    [Header("邊緣發光")]
    public Color glowColor = new Color(1f, 0.78f, 0.36f);
    [Min(0f), Tooltip("最亮時的亮度")]
    public float peakIntensity = 2f;
    [Min(0f), Tooltip("光圈寬度：碎片短邊的幾成")]
    public float widthFraction = 0.12f;
    [Min(0.01f), Tooltip("亮起要幾秒")]
    public float riseSeconds = 0.2f;
    [Min(0f), Tooltip("最亮維持幾秒")]
    public float holdSeconds = 0.3f;
    [Min(0.01f), Tooltip("淡掉要幾秒")]
    public float fadeSeconds = 0.9f;

    [Header("拉繩（Arduino）")]
    [Tooltip("拼完時要不要收緊拉繩")]
    public bool tighten = true;
    [Min(0f), Tooltip("拼完後幾秒收緊（l）")]
    public float tightenDelay = 0.9f;
    [Min(0f), Tooltip("收緊後拉住幾秒才放鬆（r）；換關前要放完")]
    public float tightSeconds = 1.5f;

    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int CenterId = Shader.PropertyToID("_Center");
    static readonly int ScaleId = Shader.PropertyToID("_Scale");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    Level01Controller controller;
    bool started;
    bool tightened;
    readonly List<(Renderer renderer, MaterialPropertyBlock block)> glows = new List<(Renderer, MaterialPropertyBlock)>();
    readonly List<GameObject> created = new List<GameObject>();
    Material maskMaterial, glowMaterial;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        SceneManager.sceneLoaded += (scene, mode) => AttachTo(scene);
        AttachTo(SceneManager.GetActiveScene()); // 直接按 Play 開 Level001 時，第一個場景已經載入了
    }

    static void AttachTo(Scene scene)
    {
        if (scene.name != SceneName) return;
        foreach (var root in scene.GetRootGameObjects())
        {
            var level = root.GetComponentInChildren<Level01Controller>(true);
            if (level == null) continue;
            if (level.GetComponent<Level01CompleteFeedback>() == null) level.gameObject.AddComponent<Level01CompleteFeedback>();
            return;
        }
    }

    void Awake()
    {
        controller = GetComponent<Level01Controller>();
    }

    void Update()
    {
        if (started || !controller.IsComplete) return;
        started = true;
        StartCoroutine(Play());
    }

    IEnumerator Play()
    {
        Debug.Log("[Level01CompleteFeedback] 拼圖全部拼完：碎片邊緣發光" + (tighten ? $"，{tightenDelay:0.0} 秒後收緊拉繩" : ""));
        BuildGlows();
        float start = Time.time;
        float total = riseSeconds + holdSeconds + fadeSeconds;
        float tightenAt = start + tightenDelay, releaseAt = tightenAt + tightSeconds;

        while (Time.time - start < total || tighten && !tightened && Time.time < tightenAt || tightened && Time.time < releaseAt)
        {
            float t = Time.time - start;
            float k = t < riseSeconds ? Mathf.SmoothStep(0f, 1f, t / riseSeconds)
                    : t < riseSeconds + holdSeconds ? 1f
                    : 1f - Mathf.SmoothStep(0f, 1f, (t - riseSeconds - holdSeconds) / fadeSeconds);
            SetIntensity(peakIntensity * Mathf.Clamp01(k));

            if (tighten && !tightened && Time.time >= tightenAt)
            {
                tightened = true;
                ArduinoLink.Send('l');
            }
            yield return null;
        }
        SetIntensity(0f);
        Release();
        foreach (var go in created) if (go != null) go.SetActive(false);
    }

    /// <summary>放鬆拉繩（只在這裡收緊過才送）。換關、離開場景時也會呼叫，所以不會帶著緊繩進下一關。</summary>
    void Release()
    {
        if (!tightened) return;
        tightened = false;
        ArduinoLink.Send('r');
    }

    void OnDestroy()
    {
        Release();
        if (maskMaterial != null) Destroy(maskMaterial);
        if (glowMaterial != null) Destroy(glowMaterial);
    }

    void SetIntensity(float value)
    {
        foreach (var (renderer, block) in glows)
        {
            if (renderer == null) continue;
            block.SetFloat(IntensityId, value);
            renderer.SetPropertyBlock(block);
        }
    }

    /// <summary>每片碎片的每個網格各加兩個子物件：寫遮罩的、畫光的，用同一個網格。</summary>
    void BuildGlows()
    {
        var maskShader = Resources.Load<Shader>("PuzzleEdgeMask");
        var glowShader = Resources.Load<Shader>("PuzzleEdgeGlow");
        if (maskShader == null || glowShader == null)
        {
            Debug.LogWarning("[Level01CompleteFeedback] 找不到 Resources 裡的 PuzzleEdgeMask／PuzzleEdgeGlow，不發光");
            return;
        }
        maskMaterial = new Material(maskShader) { name = "Puzzle Edge Mask" };
        glowMaterial = new Material(glowShader) { name = "Puzzle Edge Glow" };
        glowMaterial.SetColor(ColorId, glowColor);

        foreach (var piece in FindObjectsByType<PuzzleCube>())
        {
            if (piece.gameObject.scene != gameObject.scene) continue;
            foreach (var filter in piece.GetComponentsInChildren<MeshFilter>())
            {
                var source = filter.GetComponent<MeshRenderer>();
                if (filter.sharedMesh == null || source == null || !source.enabled) continue;
                AddGlow(filter);
            }
        }
        Debug.Log($"[Level01CompleteFeedback] 加了 {glows.Count} 個邊緣光");
    }

    void AddGlow(MeshFilter filter)
    {
        Mesh mesh = filter.sharedMesh;
        Bounds b = mesh.bounds; // 物件座標；網格不可讀也拿得到
        Vector3 ext = b.extents;
        // 最薄的那一軸是碎片的厚度，不放大；另外兩軸放大成同樣寬的一圈（短邊的 widthFraction）
        int depth = ext.x <= ext.y && ext.x <= ext.z ? 0 : ext.y <= ext.z ? 1 : 2;
        float shortSide = float.MaxValue;
        for (int i = 0; i < 3; i++) if (i != depth) shortSide = Mathf.Min(shortSide, ext[i]);
        float width = Mathf.Max(1e-4f, shortSide * widthFraction);
        Vector3 scale = Vector3.one;
        for (int i = 0; i < 3; i++) if (i != depth && ext[i] > 1e-6f) scale[i] = (ext[i] + width) / ext[i];

        var materials = new Material[Mathf.Max(1, mesh.subMeshCount)];
        var masks = new Material[materials.Length];
        for (int i = 0; i < materials.Length; i++) { materials[i] = glowMaterial; masks[i] = maskMaterial; }

        Make(filter, "Edge Mask", masks);
        var glow = Make(filter, "Edge Glow", materials);
        var block = new MaterialPropertyBlock();
        block.SetVector(CenterId, b.center);
        block.SetVector(ScaleId, scale);
        block.SetFloat(IntensityId, 0f);
        glow.SetPropertyBlock(block);
        glows.Add((glow, block));
    }

    Renderer Make(MeshFilter source, string name, Material[] materials)
    {
        var go = new GameObject(name);
        go.transform.SetParent(source.transform, false);
        go.layer = source.gameObject.layer;
        go.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterials = materials;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        created.Add(go);
        return r;
    }
}
