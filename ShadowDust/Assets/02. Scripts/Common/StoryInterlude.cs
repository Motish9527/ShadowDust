using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 關卡之間的劇情：畫面變黑，一頁一頁淡入文字，讀完後在黑幕後面載入下一關，再淡出黑幕。
/// 黑幕和文字放在鏡頭正前方、永遠畫在最上層，電腦版和頭盔裡都看得到（頭盔裡看不到 OnGUI）。
/// 由 LevelManager 在開始遊戲、每關結束時呼叫；文字寫在劇情文字檔裡，格式見檔案開頭的說明。
/// 全程自動播放，不需要按任何鍵（頭盔裡沒有鍵盤）；每頁停多久依字數計算。
/// 開發時在電腦上可以按 Esc 跳過整段，畫面上不顯示提示。
/// </summary>
public class StoryInterlude : MonoBehaviour
{
    private const float FadeSeconds = 1f;        // 黑幕淡入、淡出
    private const float PageFadeSeconds = 0.9f;  // 每頁文字淡入、淡出
    private const float PageGapSeconds = 0.35f;  // 兩頁之間全黑多久
    private const float BaseReadSeconds = 2f;    // 每頁至少停多久，再加上字數的時間
    private const float SecondsPerChar = 0.16f;
    private const float MaxReadSeconds = 10f;
    private const float TextDistance = 2f;       // 文字離鏡頭多遠（公尺）
    private const float LineHeight = 0.075f;     // 一行字多高（在 TextDistance 的距離上）
    private const int FontSize = 72;             // 字型貼圖的解析度，越大越清楚
    private static readonly Color TextColor = new Color(0.93f, 0.85f, 0.68f);

    private static StoryInterlude instance;
    private static readonly Dictionary<TextAsset, Dictionary<string, List<string>>> parsed =
        new Dictionary<TextAsset, Dictionary<string, List<string>>>();

    private Material curtainMaterial;
    private Material textMaterial;
    private Transform curtain;
    private TextMesh text;
    private Font font;
    private float curtainAlpha;
    private float textAlpha;

    /// <summary>正在播放劇情（包含淡入淡出與載入下一關）。</summary>
    public static bool IsPlaying { get; private set; }

    /// <summary>黑幕已經完全蓋住畫面；這時其他畫在螢幕上的黑幕或提示（OnGUI）應該讓開，不然會蓋住劇情文字。</summary>
    public static bool IsCovering => instance != null && IsPlaying && instance.curtainAlpha >= 1f;

    /// <summary>
    /// 播放 story 裡 [section] 那一段，播完在黑幕後面執行 then（通常是載入下一關）。
    /// 那一段不存在、是空的，或正在跑自動流程測試時，直接執行 then；上一段還在播時不理會這次呼叫。
    /// </summary>
    public static void Play(TextAsset story, Font font, string section, Action then)
    {
        if (IsPlaying)
        {
            Debug.LogWarning($"[劇情] 上一段還沒播完，略過 [{section}]");
            return;
        }

        List<string> pages = GetPages(story, section);
        if (pages == null || pages.Count == 0 || IsAutomatedTest())
        {
            then?.Invoke();
            return;
        }

        if (instance == null)
        {
            var go = new GameObject("Story Interlude");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<StoryInterlude>();
        }

        instance.StartCoroutine(instance.Run(font, pages, then));
    }

    /// <summary>Quest 的整段流程測試（-questflowtest）有時間限制，不播劇情。</summary>
    private static bool IsAutomatedTest()
    {
        foreach (string arg in Environment.GetCommandLineArgs())
        {
            if (arg == "-questflowtest")
                return true;
        }
        return false;
    }

    private IEnumerator Run(Font storyFont, List<string> pages, Action then)
    {
        IsPlaying = true;
        Build(storyFont);

        yield return FadeCurtain(1f);

        for (int i = 0; i < pages.Count; i++)
        {
            if (Skipped())
                break;

            SetText(pages[i]);
            yield return FadeText(1f);
            yield return Read(pages[i]);
            yield return FadeText(0f);
            if (i < pages.Count - 1)
                yield return WaitUnscaled(PageGapSeconds);
        }
        text.text = "";
        textAlpha = 0f;

        // 黑幕還蓋著時載入下一關，等新場景跑一下再掀開
        bool loaded = false;
        void OnLoaded(Scene scene, LoadSceneMode mode) => loaded = true;
        SceneManager.sceneLoaded += OnLoaded;
        then?.Invoke();
        float waited = 0f;
        while (!loaded && waited < 5f)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }
        SceneManager.sceneLoaded -= OnLoaded;
        yield return WaitUnscaled(0.3f);

        yield return FadeCurtain(0f);
        IsPlaying = false;
    }

    /// <summary>每一頁停留的時間跟字數有關，時間到自動翻頁。</summary>
    private IEnumerator Read(string page)
    {
        int chars = 0;
        foreach (char c in page)
        {
            if (!char.IsWhiteSpace(c))
                chars++;
        }
        float seconds = Mathf.Min(MaxReadSeconds, BaseReadSeconds + chars * SecondsPerChar);

        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            if (Skipped())
                yield break;
            yield return null;
        }
    }

    private bool skipped;

    private bool Skipped()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
            skipped = true;
        return skipped;
    }

    private IEnumerator FadeCurtain(float target)
    {
        while (!Mathf.Approximately(curtainAlpha, target))
        {
            curtainAlpha = Mathf.MoveTowards(curtainAlpha, target, Step(FadeSeconds));
            yield return null;
        }
    }

    private IEnumerator FadeText(float target)
    {
        while (!Mathf.Approximately(textAlpha, target))
        {
            // 按 Esc 時文字直接收掉，不用等它慢慢淡出
            textAlpha = skipped ? target : Mathf.MoveTowards(textAlpha, target, Step(PageFadeSeconds));
            yield return null;
        }
    }

    private static IEnumerator WaitUnscaled(float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
            yield return null;
    }

    private static float Step(float seconds)
    {
        // 限制單幀時間，載入場景卡頓時不會一下子跳到底
        return Mathf.Min(Time.unscaledDeltaTime, 0.05f) / seconds;
    }

    // ---------------- 畫面 ----------------

    private void Build(Font storyFont)
    {
        skipped = false;
        if (curtain != null)
            return;

        font = storyFont != null ? storyFont : Font.CreateDynamicFontFromOSFont("Arial", FontSize);

        curtainMaterial = new Material(Shader.Find("ShadowDust/Overlay Color"));
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(quad.GetComponent<Collider>());
        quad.name = "Curtain";
        quad.transform.SetParent(transform, false);
        quad.GetComponent<MeshRenderer>().sharedMaterial = curtainMaterial;
        curtain = quad.transform;

        textMaterial = new Material(Shader.Find("ShadowDust/Overlay Text"));
        var textObject = new GameObject("Text");
        textObject.transform.SetParent(transform, false);
        textObject.transform.localPosition = new Vector3(0f, 0f, TextDistance);
        text = textObject.AddComponent<TextMesh>();
        text.font = font;
        text.fontSize = FontSize;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.lineSpacing = 1.5f;
        // TextMesh 的字高約為 fontSize × characterSize × 0.1
        text.characterSize = LineHeight / (FontSize * 0.1f);
        textObject.GetComponent<MeshRenderer>().sharedMaterial = textMaterial;

        Font.textureRebuilt += OnFontTextureRebuilt;
    }

    private void OnDestroy()
    {
        Font.textureRebuilt -= OnFontTextureRebuilt;
        if (instance == this)
        {
            instance = null;
            IsPlaying = false;
        }
    }

    private void OnFontTextureRebuilt(Font rebuilt)
    {
        if (rebuilt == font && textMaterial != null)
            textMaterial.mainTexture = font.material.mainTexture;
    }

    private void SetText(string page)
    {
        WarnMissingCharacters(page);
        font.RequestCharactersInTexture(page, FontSize);
        text.text = page;
        textMaterial.mainTexture = font.material.mainTexture;
    }

    private readonly HashSet<char> warned = new HashSet<char>();

    /// <summary>字型裡沒有的字會變成空白；改劇情時加了罕見字，Console 會提醒。</summary>
    private void WarnMissingCharacters(string page)
    {
        var missing = new StringBuilder();
        foreach (char c in page)
        {
            if (!char.IsWhiteSpace(c) && !font.HasCharacter(c) && warned.Add(c))
                missing.Append(c);
        }
        if (missing.Length > 0)
            Debug.LogWarning($"[劇情] 字型 {font.name} 沒有這些字，會顯示成空白：{missing}");
    }

    private void LateUpdate()
    {
        if (curtain == null)
            return;

        bool visible = curtainAlpha > 0f;
        curtain.gameObject.SetActive(visible);
        text.gameObject.SetActive(visible && textAlpha > 0f);
        if (!visible)
            return;

        // 跟著鏡頭（頭盔裡就是頭）：換場景時鏡頭會換一個，每幀重新找
        Camera cam = Camera.main;
        if (cam != null)
        {
            transform.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
            float near = Mathf.Max(0.05f, cam.nearClipPlane);
            float distance = near * 1.5f;
            curtain.localPosition = new Vector3(0f, 0f, distance);
            curtain.localScale = Vector3.one * distance * 20f; // 遠大於視野，轉頭也不會露出邊
            text.transform.localPosition = new Vector3(0f, 0f, Mathf.Max(TextDistance, near * 2f));
        }

        curtainMaterial.color = new Color(0f, 0f, 0f, curtainAlpha);
        text.color = new Color(TextColor.r, TextColor.g, TextColor.b, textAlpha);
    }


    // ---------------- 劇情文字檔 ----------------

    private static List<string> GetPages(TextAsset story, string section)
    {
        if (story == null)
            return null;

        if (!parsed.TryGetValue(story, out var sections))
        {
            sections = Parse(story.text);
            parsed[story] = sections;
        }
        return sections.TryGetValue(section, out var pages) ? pages : null;
    }

    /// <summary>
    /// [段落名稱] 開始一段；空行換下一頁；# 開頭的行是註解。每頁裡的換行照原樣顯示。
    /// </summary>
    private static Dictionary<string, List<string>> Parse(string source)
    {
        var sections = new Dictionary<string, List<string>>();
        List<string> pages = null;
        var page = new StringBuilder();

        void EndPage()
        {
            if (pages != null && page.Length > 0)
                pages.Add(page.ToString());
            page.Clear();
        }

        foreach (string raw in source.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("#"))
                continue;

            if (line.StartsWith("[") && line.EndsWith("]"))
            {
                EndPage();
                pages = new List<string>();
                sections[line.Substring(1, line.Length - 2).Trim()] = pages;
                continue;
            }

            if (line.Length == 0)
            {
                EndPage();
                continue;
            }

            if (page.Length > 0)
                page.Append('\n');
            page.Append(line);
        }
        EndPage();
        return sections;
    }
}
