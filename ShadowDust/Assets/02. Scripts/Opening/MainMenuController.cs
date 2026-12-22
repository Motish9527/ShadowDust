using System.Collections;
using UnityEngine;
using UnityEngine.Playables;

/// <summary>
/// 主選單：顯示標題與開始按鈕，按下後淡出選單並播放開場 Timeline；
/// 開場結束時由 Signal 呼叫 LoadFirstLevel 進入第一關，開場途中也可以按鍵跳過。
/// </summary>
public class MainMenuController : MonoBehaviour
{
    [SerializeField, Tooltip("開場演出；它的 Play On Awake 要關閉")]
    private PlayableDirector opening;

    [Header("Text")]
    [SerializeField, Tooltip("標題；留空則不顯示")]
    private string title = "SHADOW DUST";

    [SerializeField]
    private string startLabel = "開始遊戲";

    [Header("Skip")]
    [SerializeField, Tooltip("跳過開場的按鍵")]
    private KeyCode skipKey = KeyCode.Escape;

    [SerializeField, Tooltip("開場時右下角的提示；留空則不顯示")]
    private string skipHint = "按 Esc 跳過";

    [SerializeField, Min(0f), Tooltip("跳過時淡出到全黑的秒數")]
    private float skipFadeSeconds = 0.4f;

    [Header("Look")]
    [SerializeField, Min(0f), Tooltip("選單淡入與淡出的秒數")]
    private float fadeSeconds = 0.7f;

    [SerializeField, Range(0f, 1f), Tooltip("選單顯示時背景變暗的程度")]
    private float backgroundDim = 0.35f;

    [SerializeField]
    private Color textColor = new Color(0.95f, 0.8f, 0.5f);

    private GUIStyle titleStyle;
    private GUIStyle buttonStyle;
    private float alpha;
    private bool isStarting;
    private GUIStyle hintStyle;
    private float hintAlpha;
    private float blackout;
    private bool isOpeningPlaying;
    private bool isSkipping;
    private bool isLoading;

    /// <summary>已經按了開始（選單淡出、開場播放中或正在進第一關）。</summary>
    public bool IsStarting => isStarting;

    private void Start()
    {
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
    }

    private void Update()
    {
        if (isOpeningPlaying)
        {
            hintAlpha = Fade(hintAlpha, 1f, fadeSeconds);
            if (Input.GetKeyDown(skipKey))
                SkipOpening();
        }

        if (isStarting)
            return;

        alpha = Fade(alpha, 1f, fadeSeconds);

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
            StartGame();
    }

    /// <summary>收起選單並播放開場。</summary>
    public void StartGame()
    {
        if (isStarting)
            return;

        isStarting = true;
        StartCoroutine(PlayOpening());
    }

    /// <summary>跳過正在播放的開場：淡出到全黑後直接進入第一關。</summary>
    public void SkipOpening()
    {
        if (!isOpeningPlaying || isSkipping || isLoading)
            return;

        isSkipping = true;
        StartCoroutine(FadeOutAndLoad());
    }

    /// <summary>開場結束後進入第一關，由 OpeningFinished 訊號呼叫。</summary>
    public void LoadFirstLevel()
    {
        // 快播完時按跳過，訊號和跳過可能同時發生，只載入一次
        if (isLoading)
            return;

        isLoading = true;
        Cursor.visible = true;

        // 一律用常駐的 LevelManager；從關卡返回主選單時，場景裡的那一份會因重複而被刪除
        if (LevelManager.Instance != null)
            LevelManager.Instance.StartGame();
        else
            Debug.LogError("找不到 LevelManager，無法進入第一關。", this);
    }

    private IEnumerator PlayOpening()
    {
        Cursor.visible = false;

        while (alpha > 0f)
        {
            alpha = Fade(alpha, 0f, fadeSeconds);
            yield return null;
        }

        if (opening != null)
        {
            opening.Play();
            isOpeningPlaying = true;
        }
        else
        {
            LoadFirstLevel();
        }
    }

    private IEnumerator FadeOutAndLoad()
    {
        while (blackout < 1f)
        {
            blackout = Fade(blackout, 1f, skipFadeSeconds);
            yield return null;
        }

        // 停掉開場，讓腳步聲和心跳聲一起結束
        if (opening != null)
            opening.Stop();

        LoadFirstLevel();
    }

    private static float Fade(float current, float target, float seconds)
    {
        // 限制單幀時間，避免剛載入場景卡頓時直接跳到全亮
        float step = Mathf.Min(Time.unscaledDeltaTime, 0.05f) / Mathf.Max(0.01f, seconds);
        return Mathf.MoveTowards(current, target, step);
    }

    private void OnGUI()
    {
        BuildStyles();

        if (isOpeningPlaying)
            DrawOpeningOverlay();

        if (alpha > 0f)
            DrawMenu();
    }

    private void DrawOpeningOverlay()
    {
        float width = Screen.width;
        float height = Screen.height;

        if (!string.IsNullOrEmpty(skipHint))
        {
            hintStyle.fontSize = Mathf.RoundToInt(height * 0.026f);
            Rect area = new Rect(0f, height * 0.92f, width - height * 0.04f, height * 0.05f);
            Label(area, skipHint, hintStyle, textColor, hintAlpha * 0.7f);
        }

        if (blackout > 0f)
            Fill(new Rect(0f, 0f, width, height), new Color(0f, 0f, 0f, blackout));
    }

    private void DrawMenu()
    {
        float width = Screen.width;
        float height = Screen.height;
        Fill(new Rect(0f, 0f, width, height), new Color(0f, 0f, 0f, backgroundDim * alpha));

        if (!string.IsNullOrEmpty(title))
        {
            titleStyle.fontSize = Mathf.RoundToInt(height * 0.11f);
            Label(new Rect(0f, height * 0.24f, width, height * 0.18f), title, titleStyle, textColor, alpha);
        }

        float buttonWidth = height * 0.36f;
        float buttonHeight = height * 0.095f;
        Rect button = new Rect((width - buttonWidth) * 0.5f, height * 0.6f, buttonWidth, buttonHeight);
        bool hover = !isStarting && button.Contains(Event.current.mousePosition);
        float border = Mathf.Max(1f, height * 0.003f);

        Fill(button, new Color(textColor.r, textColor.g, textColor.b, (hover ? 1f : 0.65f) * alpha));
        Fill(new Rect(button.x + border, button.y + border, button.width - border * 2f, button.height - border * 2f),
            hover ? new Color(0.32f, 0.2f, 0.08f, alpha) : new Color(0.1f, 0.07f, 0.04f, alpha));

        buttonStyle.fontSize = Mathf.RoundToInt(height * 0.045f);
        Label(button, startLabel, buttonStyle, hover ? Color.white : textColor, alpha);

        if (!isStarting && GUI.Button(button, GUIContent.none, GUIStyle.none))
            StartGame();
    }

    private void BuildStyles()
    {
        if (titleStyle != null)
            return;

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            wordWrap = false
        };
        titleStyle.normal.textColor = Color.white;
        titleStyle.hover.textColor = Color.white;
        buttonStyle = new GUIStyle(titleStyle);
        hintStyle = new GUIStyle(titleStyle) { alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Normal };
    }

    /// <summary>畫一行帶陰影的文字。</summary>
    private static void Label(Rect area, string text, GUIStyle style, Color color, float opacity)
    {
        Color previous = GUI.color;
        float offset = Mathf.Max(1f, style.fontSize * 0.05f);

        GUI.color = new Color(0f, 0f, 0f, 0.7f * opacity);
        GUI.Label(new Rect(area.x + offset, area.y + offset, area.width, area.height), text, style);
        GUI.color = new Color(color.r, color.g, color.b, opacity);
        GUI.Label(area, text, style);

        GUI.color = previous;
    }

    private static void Fill(Rect area, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(area, Texture2D.whiteTexture);
        GUI.color = previous;
    }
}
