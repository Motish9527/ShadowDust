using System.Collections;
using ShadowDust.ShadowCubes;
using UnityEngine;

/// <summary>
/// 每一關開始前的示範：全程自動播放，玩家只要看，演完（或跳過）就變暗進入下一關。
/// 這裡負責各關共用的部分：上方的「示範」標示、說明文字、淡入淡出、跳過、半透明的金色示範手；每關演什麼寫在子類別的 Play。
/// 示範的手借用鏡頭版的手模型（MediaPipeHandRig），關節點由示範自己給，Source 要留空。
/// 玩家自己的手在示範場景不顯示，免得分不出是誰在動。
/// 淡入淡出直接調燈光和文字，不用螢幕上的黑幕，頭盔裡也看得到。
/// </summary>
public abstract class LevelDemo : MonoBehaviour
{
    [Header("Label")]
    [SerializeField, Tooltip("上方固定的「示範」標示；輪到玩家時消失")]
    private TextMesh label;

    [SerializeField, Tooltip("標示的底色，寬度會跟著文字變")]
    private SpriteRenderer labelBadge;

    [SerializeField, Tooltip("標示左右留白")]
    private float labelPadding = 0.7f;

    [Header("Text")]
    [SerializeField, Tooltip("牆上的說明文字")]
    private TextMesh message;

    [SerializeField, TextArea, Tooltip("示範結束、輪到玩家時的文字")]
    private string leavingText = "換你了";

    [Header("Light")]
    [SerializeField, Tooltip("照出手影的燈；手的位置由它和影子連線決定")]
    private Light spotLight;

    [SerializeField, Tooltip("手離牆多遠")]
    private float handZ = -9f;

    [SerializeField, Tooltip("淡入淡出時一起變化的燈")]
    private Light[] lights = new Light[0];

    [SerializeField, Min(0.01f)]
    private float fadeSeconds = 1.2f;

    [Header("Finish")]
    [SerializeField, Tooltip("負責進入下一關；它的等待秒數設為 0，等待由這裡控制")]
    private LevelCompletion completion;

    [Header("Skip")]
    [SerializeField]
    private KeyCode skipKey = KeyCode.Escape;

    [SerializeField, Tooltip("右下角的提示；留空則不顯示")]
    private string skipHint = "按 Esc 跳過";

    private static readonly int FadeId = Shader.PropertyToID("_Fade");

    private float[] lightIntensities;
    private Color ambient;
    private float reflectionIntensity;
    private Color textColor;
    private Color labelColor;
    private Color badgeColor;
    private Renderer labelRenderer;
    private Renderer[][] handRenderers;
    private MaterialPropertyBlock handBlock;
    private GUIStyle hintStyle;
    private float brightness;
    private bool isLeaving;

    /// <summary>示範用的手。</summary>
    public abstract MediaPipeHandRig[] Hands { get; }

    public Font TextFont => message.font;

    /// <summary>整體亮度，0 為全暗；不受燈光影響的東西要自己乘上它。</summary>
    protected float Brightness => brightness;

    /// <summary>整段示範；結束後由這裡顯示「換你了」並離開。</summary>
    protected abstract IEnumerator Play();

    /// <summary>「換你了」出現時呼叫。</summary>
    protected abstract void OnLeaving();

    protected virtual void Awake()
    {
        lightIntensities = new float[lights.Length];
        for (int i = 0; i < lights.Length; i++)
            lightIntensities[i] = lights[i].intensity;
        ambient = RenderSettings.ambientLight;
        reflectionIntensity = RenderSettings.reflectionIntensity;
        textColor = message.color;
        labelColor = label.color;
        badgeColor = labelBadge.color;
        labelRenderer = label.GetComponent<Renderer>();
        handRenderers = System.Array.ConvertAll(Hands, hand => hand.GetComponentsInChildren<Renderer>(true));
        handBlock = new MaterialPropertyBlock();
        message.text = "";
        ApplyBrightness();
    }

    private IEnumerator Start()
    {
        yield return new WaitForSeconds(fadeSeconds + 0.8f);
        yield return Play();

        // 標示消失，表示示範結束、輪到玩家
        OnLeaving();
        Say(leavingText);
        label.gameObject.SetActive(false);
        labelBadge.gameObject.SetActive(false);
        yield return new WaitForSeconds(2f);
        isLeaving = true;
    }

    protected virtual void Update()
    {
        if (Input.GetKeyDown(skipKey))
            Skip();

        // 限制單幀時間，避免剛載入場景卡頓時直接跳到全亮
        float step = Mathf.Min(Time.unscaledDeltaTime, 0.05f) / fadeSeconds;
        brightness = Mathf.MoveTowards(brightness, isLeaving ? 0f : 1f, step);
        ApplyBrightness();

        // Complete 只會生效一次，之後由 LevelCompletion 換場景
        if (isLeaving && brightness <= 0f)
            completion.Complete();
    }

    /// <summary>不看完，直接變暗進入下一關。</summary>
    public void Skip()
    {
        isLeaving = true;
    }

    protected void Say(string text)
    {
        message.text = text;
    }

    protected void SetHandsVisible(bool visible)
    {
        foreach (Renderer[] parts in handRenderers)
            foreach (Renderer part in parts)
                part.enabled = visible;
    }

    /// <summary>影子要落在 onWall 時，手（離牆 handZ）要放的位置：在燈和 onWall 的連線上。</summary>
    protected Vector3 HandPositionFor(Vector3 onWall)
    {
        Vector3 light = spotLight.transform.position;
        return Vector3.LerpUnclamped(light, onWall, (handZ - light.z) / (onWall.z - light.z));
    }

    private void ApplyBrightness()
    {
        for (int i = 0; i < lights.Length; i++)
            lights[i].intensity = lightIntensities[i] * brightness;
        RenderSettings.ambientLight = ambient * brightness;
        RenderSettings.reflectionIntensity = reflectionIntensity * brightness;
        message.color = Fade(textColor);
        label.color = Fade(labelColor);
        labelBadge.color = Fade(badgeColor);
        labelBadge.size = new Vector2(labelRenderer.bounds.size.x + labelPadding, labelBadge.size.y);

        // 手自己會發光，不會跟著燈變暗，要另外淡出
        handBlock.SetFloat(FadeId, brightness);
        foreach (Renderer[] parts in handRenderers)
            foreach (Renderer part in parts)
                part.SetPropertyBlock(handBlock);
    }

    private Color Fade(Color color)
    {
        color.a *= brightness;
        return color;
    }

    private void OnGUI()
    {
        if (isLeaving || string.IsNullOrEmpty(skipHint))
            return;

        if (hintStyle == null)
        {
            hintStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight, font = message.font };
            hintStyle.normal.textColor = new Color(0.95f, 0.8f, 0.5f, 0.7f);
        }

        float height = Screen.height;
        hintStyle.fontSize = Mathf.RoundToInt(height * 0.026f);
        GUI.Label(new Rect(0f, height * 0.92f, Screen.width - height * 0.04f, height * 0.05f), skipHint, hintStyle);
    }
}
