using ShadowDust.ShadowCubes;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// 右下角的「設定」：用食指尖往前戳展開，裡面可以調麥克風靈敏度（－／＋），也可以戳要去的場景跳過去，幾秒沒動自己收起來。
/// 擺放和戳的方式在 QuestPokePanel：進場景時放在視野右下角，之後固定在房間裡，不跟著頭轉。
/// 只在 Quest 場景（QuestScenes 產生）裡用。
/// </summary>
public class QuestSceneMenu : QuestPokePanel
{
    public enum Kind { MainMenu, Level, Ending }

    [System.Serializable]
    public struct Entry
    {
        public string label;
        public string scene;
        public Kind kind;
        public int levelIndex;
    }

    public Entry[] entries;

    // 按鈕編號：0 設定開關、1 －、2 靈敏度數字、3 ＋、4 拉力－、5 拉力數字、6 拉力＋、7 充氣開關、8 Arduino 狀態（只顯示）、9.. 場景
    public const int MinusIndex = 1, ValueIndex = 2, PlusIndex = 3;
    public const int TensionMinusIndex = 4, TensionValueIndex = 5, TensionPlusIndex = 6, AirIndex = 7, StatusIndex = 8, FirstScene = 9;

    static readonly Color MeterColor = new Color(1f, 0.7f, 0.25f, 0.95f);

    private Transform meter;
    private QuestFogBlow blow;
    private bool loading;

    private void Awake()
    {
        Allocate(FirstScene + entries.Length);
        float side = 0.024f, middle = 0.066f, half = (middle + side) * 0.5f + 0.003f;
        Make(ToggleIndex, "設定", Vector2.zero, buttonSize);
        Make(MinusIndex, "－", new Vector2(-half, Row), new Vector2(side, buttonSize.y));
        Make(ValueIndex, "", new Vector2(0f, Row), new Vector2(middle, buttonSize.y), "靈敏度");
        Make(PlusIndex, "＋", new Vector2(half, Row), new Vector2(side, buttonSize.y));
        // 拉繩的初始拉力（Arduino）：－ 放鬆一點、＋ 收緊一點
        Make(TensionMinusIndex, "－", new Vector2(-half, 2 * Row), new Vector2(side, buttonSize.y), "拉力－");
        Make(TensionValueIndex, "", new Vector2(0f, 2 * Row), new Vector2(middle, buttonSize.y), "拉力");
        Make(TensionPlusIndex, "＋", new Vector2(half, 2 * Row), new Vector2(side, buttonSize.y), "拉力＋");
        Make(AirIndex, "", new Vector2(0f, 3 * Row), buttonSize, "充氣開關");
        Make(StatusIndex, "", new Vector2(0f, 4 * Row), buttonSize, "Arduino 狀態");
        labels[StatusIndex].characterSize *= 0.65f; // 「Arduino 未連線」比其他字長，縮小才放得進按鈕
        string current = SceneManager.GetActiveScene().name;
        // 示範排在對應關卡的右邊（往外側），不然 8 個場景直直疊上去，最上面的手搆不到
        int row = 5;
        for (int k = 0; k < entries.Length; k++)
        {
            bool demo = entries[k].scene.StartsWith("Tutorial");
            string label = entries[k].scene == current ? "● " + entries[k].label : entries[k].label;
            Make(FirstScene + k, label, new Vector2(demo ? buttonSize.x + 0.006f : 0f, row * Row), buttonSize);
            if (!demo) row++; // 示範後面接的就是它的關卡，同一排
        }

        // 靈敏度數字下面的音量條：吹氣時看得到現在吹多大
        var bar = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(bar.GetComponent<Collider>());
        bar.name = "音量";
        meter = bar.transform;
        meter.SetParent(buttons[ValueIndex], false);
        var mr = bar.GetComponent<MeshRenderer>();
        mr.sharedMaterial = panelMaterial;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        var block = new MaterialPropertyBlock();
        block.SetColor("_Color", MeterColor);
        mr.SetPropertyBlock(block);
        meter.gameObject.SetActive(false);

        blow = FindAnyObjectByType<QuestFogBlow>();
        ShowValue();
        ShowTension();
        ShowStatus();
        ShowAir();
        SetOpen(false);
    }

    protected override bool IsPressable(int i) => i != ValueIndex && i != TensionValueIndex && i != StatusIndex;
    protected override bool Blocked => loading;
    protected override bool IsCurrent(int i) => i >= FirstScene && entries[i - FirstScene].scene == SceneManager.GetActiveScene().name;
    protected override void WhileOpen()
    {
        UpdateMeter();
        ShowTension();
        ShowStatus();
    }

    /// <summary>1／3 = 靈敏度減／加，4／6 = 拉力鬆／緊，7 = 充氣開關，9.. = 跳到 entries[i - 9]。</summary>
    protected override void OnPress(int i)
    {
        if (i == MinusIndex || i == PlusIndex)
        {
            QuestMicSensitivity.Value += i == PlusIndex ? 1 : -1;
            Debug.Log($"[QuestSceneMenu] 麥克風靈敏度 {QuestMicSensitivity.Value}");
            ShowValue();
            return;
        }
        if (i == TensionMinusIndex || i == TensionPlusIndex)
        {
            if (i == TensionPlusIndex) ArduinoTension.Tighten();
            else ArduinoTension.Loosen();
            ShowTension();
            return;
        }
        if (i == AirIndex)
        {
            ArduinoLink.NoAir = !ArduinoLink.NoAir;
            ShowAir();
            return;
        }
        if (i >= FirstScene)
            Go(entries[i - FirstScene]);
    }

    private void ShowValue() => labels[ValueIndex].text = $"靈敏度 {QuestMicSensitivity.Value}";

    private void ShowAir() => labels[AirIndex].text = ArduinoLink.NoAir ? "不充氣" : "會充氣";

    /// <summary>Arduino 有沒有接上：已連上（綠）、電腦有回應但 Arduino 沒訊號（黃）、完全沒連上（紅）。面板開著時一直更新。</summary>
    private void ShowStatus()
    {
        var label = labels[StatusIndex];
        string text = ArduinoLink.StatusText;
        if (label.text != text) label.text = text;
        label.color = ArduinoLink.Connected ? new Color(0.45f, 1f, 0.55f) : ArduinoLink.RelayFound || ArduinoLink.SerialOpen ? new Color(1f, 0.8f, 0.3f) : new Color(1f, 0.5f, 0.45f);
    }

    /// <summary>拉力：累計微調秒數（正 = 比開機時緊）；Arduino 沒接上或正在拉時顯示原因。</summary>
    private void ShowTension()
    {
        string text;
        if (!ArduinoLink.Connected) text = "拉力 未接";
        else if (!ArduinoLink.Loose || ArduinoLink.Binding) text = "拉力 拉住中";
        else text = $"拉力 {ArduinoTension.TotalMs / 1000f:+0.0;-0.0;0.0}";
        if (labels[TensionValueIndex].text != text) labels[TensionValueIndex].text = text;
    }

    private void UpdateMeter()
    {
        bool show = blow != null && !blow.UsingFallback && blow.mic != null && blow.mic.Running;
        meter.gameObject.SetActive(show);
        if (!show) return;
        float w = sizes[ValueIndex].x - 0.006f;
        float v = Mathf.Clamp01(blow.Breath);
        meter.localScale = new Vector3(Mathf.Max(0.0005f, w * v), 0.003f, 1f);
        meter.localPosition = new Vector3(-w * 0.5f + w * v * 0.5f, -sizes[ValueIndex].y * 0.5f + 0.003f, -0.001f);
    }

    private void Go(Entry e)
    {
        loading = true;
        Debug.Log($"[QuestSceneMenu] 跳到 {e.label}（{e.scene}）");
        var levels = LevelManager.Instance;
        var game = GameManager.Instance;
        if (levels != null && game != null)
        {
            if (e.kind == Kind.Level) { levels.LoadLevel(e.levelIndex); return; }
            if (e.kind == Kind.MainMenu) { levels.ReturnToMainMenu(); return; }
            game.ChangeState(GameState.GameComplete);
        }
        SceneManager.LoadScene(e.scene);
    }
}
