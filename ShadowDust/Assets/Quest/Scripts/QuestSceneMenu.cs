using ShadowDust.ShadowCubes;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Hands;

/// <summary>
/// 右下角的「設定」：用食指尖往前戳展開，裡面可以調麥克風靈敏度（－／＋），也可以戳要去的場景跳過去，幾秒沒動自己收起來。
/// 進場景時（和頭盔重新對位、重設視角時）放在當下視野的右下角，之後固定在房間裡，不跟著頭轉。
/// 只在 Quest 場景（QuestScenes 產生）裡用。
/// </summary>
public class QuestSceneMenu : MonoBehaviour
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

    public QuestHandSource source;
    public Transform head;
    public Material panelMaterial;
    public Font font;
    public Entry[] entries;

    [Tooltip("放的位置，相對進場景時的頭（真實公尺）：右、下、前")]
    public Vector3 offset = new Vector3(0.17f, -0.17f, 0.42f);
    public Vector2 buttonSize = new Vector2(0.075f, 0.03f);
    public float gap = 0.006f;
    [Tooltip("展開後幾秒沒動就收起來")]
    public float collapseAfter = 8f;

    // 按鈕編號：0 設定開關、1 －、2 靈敏度數字、3 ＋、4.. 場景
    public const int ToggleIndex = 0, MinusIndex = 1, ValueIndex = 2, PlusIndex = 3, FirstScene = 4;

    static readonly Color Idle = new Color(0.08f, 0.06f, 0.05f, 0.72f);
    static readonly Color Current = new Color(0.45f, 0.3f, 0.12f, 0.85f);
    static readonly Color Pressed = new Color(0.9f, 0.6f, 0.2f, 0.95f);
    static readonly Color Meter = new Color(1f, 0.7f, 0.25f, 0.95f);

    private Transform[] buttons;
    private Renderer[] backs;
    private TextMesh[] labels;
    private Vector2[] sizes;
    private Transform meter;
    private QuestFogBlow blow;
    private readonly Vector3[] lastTip = new Vector3[3];
    private readonly bool[] hadTip = new bool[3];
    private bool open;
    private float idle;
    private float flash = -1f;
    private int flashIndex = -1;
    private bool placed;
    private Vector3 rigPos;
    private Quaternion rigRot;
    private bool loading;

    public bool Open => open;
    public int Count => buttons == null ? 0 : buttons.Length;
    public Transform Button(int i) => buttons[i];
    public TextMesh Label(int i) => labels[i];
    public Renderer Back(int i) => backs[i];
    public int Placements { get; private set; }

    private void Awake()
    {
        int n = FirstScene + entries.Length;
        buttons = new Transform[n];
        backs = new Renderer[n];
        labels = new TextMesh[n];
        sizes = new Vector2[n];
        float row = buttonSize.y + gap;
        float side = 0.024f, middle = 0.066f, half = (middle + side) * 0.5f + 0.003f;
        Make(ToggleIndex, "設定", Vector2.zero, buttonSize);
        Make(MinusIndex, "－", new Vector2(-half, row), new Vector2(side, buttonSize.y));
        Make(ValueIndex, "", new Vector2(0f, row), new Vector2(middle, buttonSize.y));
        Make(PlusIndex, "＋", new Vector2(half, row), new Vector2(side, buttonSize.y));
        string current = SceneManager.GetActiveScene().name;
        for (int k = 0; k < entries.Length; k++)
        {
            string label = entries[k].scene == current ? "● " + entries[k].label : entries[k].label;
            Make(FirstScene + k, label, new Vector2(0f, (2 + k) * row), buttonSize);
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
        block.SetColor("_Color", Meter);
        mr.SetPropertyBlock(block);
        meter.gameObject.SetActive(false);

        blow = FindAnyObjectByType<QuestFogBlow>();
        ShowValue();
        SetOpen(false);
    }

    private void Make(int i, string label, Vector2 at, Vector2 size)
    {
        var button = new GameObject("按鈕 " + (label == "" ? "靈敏度" : label)).transform;
        button.SetParent(transform, false);
        button.localPosition = at;

        var back = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(back.GetComponent<Collider>());
        back.name = "底";
        back.transform.SetParent(button, false);
        back.transform.localScale = new Vector3(size.x, size.y, 1f);
        var r = back.GetComponent<MeshRenderer>();
        r.sharedMaterial = panelMaterial;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;

        var textGo = new GameObject("字");
        textGo.transform.SetParent(button, false);
        textGo.transform.localPosition = new Vector3(0f, 0f, -0.002f);
        var text = textGo.AddComponent<TextMesh>();
        text.font = font;
        var tr = textGo.GetComponent<MeshRenderer>();
        tr.sharedMaterial = font.material;
        tr.shadowCastingMode = ShadowCastingMode.Off;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.fontSize = 64;
        text.characterSize = 0.0024f;
        text.color = Color.white;
        text.text = label;

        buttons[i] = button;
        backs[i] = r;
        labels[i] = text;
        sizes[i] = size;
    }

    private void LateUpdate()
    {
        if (head == null)
            return;
        // 頭盔對位（進場景 0.5 秒後、重設視角時）會移動整個頭盔架，這時重新放到視野右下角；其他時候固定不動
        var rig = head.parent;
        if (!placed || (rig != null && (rig.position != rigPos || rig.rotation != rigRot)))
            Place();

        for (int h = 0; h < 2; h++)
        {
            var hand = source != null ? source.GetHand(h == 0) : null;
            if (hand == null) { hadTip[h] = false; continue; }
            Poke(h, hand.World(XRHandJointID.IndexTip));
        }

        if (open)
        {
            idle += Time.unscaledDeltaTime;
            if (idle > collapseAfter) SetOpen(false);
            UpdateMeter();
        }
        if (flash >= 0f)
        {
            flash -= Time.unscaledDeltaTime;
            if (flash < 0f) { flashIndex = -1; Paint(); }
        }
    }

    /// <summary>放在現在視野的右下角（只看頭的水平方向，低頭也不會歪掉），面向眼睛，之後固定在房間裡。</summary>
    public void Place()
    {
        float s = head.lossyScale.x;
        transform.localScale = Vector3.one * s;
        Vector3 flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(-head.up, Vector3.up);
        if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
        Quaternion yaw = Quaternion.LookRotation(flat.normalized, Vector3.up);
        Vector3 target = head.position + yaw * (offset * s);
        transform.SetPositionAndRotation(target, Quaternion.LookRotation(target - head.position, Vector3.up));
        placed = true;
        Placements++;
        var rig = head.parent;
        if (rig != null) { rigPos = rig.position; rigRot = rig.rotation; }
        for (int i = 0; i < hadTip.Length; i++) hadTip[i] = false; // 換位置後上一格的指尖位置不算數
    }

    /// <summary>
    /// 一隻指尖這一幀的位置。要從按鈕前面（頭這一側）往前穿過按鈕面才算按下，手從旁邊滑過去不算。
    /// id 0、1 是左右手，2 給測試用。按到了回傳按鈕編號，沒有就 -1。
    /// </summary>
    public int Poke(int id, Vector3 tipWorld)
    {
        Vector3 now = transform.InverseTransformPoint(tipWorld);
        Vector3 before = lastTip[id];
        bool had = hadTip[id];
        lastTip[id] = now;
        hadTip[id] = true;
        if (!had || loading || !(before.z < 0f && now.z >= 0f && now.z < 0.03f))
            return -1;

        for (int i = 0; i < buttons.Length; i++)
        {
            if (i == ValueIndex || !buttons[i].gameObject.activeSelf) continue;
            Vector3 c = buttons[i].localPosition;
            if (Mathf.Abs(now.x - c.x) <= sizes[i].x * 0.5f && Mathf.Abs(now.y - c.y) <= sizes[i].y * 0.5f)
            {
                Press(i);
                return i;
            }
        }
        return -1;
    }

    /// <summary>0 = 展開或收起，1／3 = 靈敏度減／加，4.. = 跳到 entries[i - 4]。</summary>
    public void Press(int i)
    {
        flashIndex = i;
        flash = 0.15f;
        idle = 0f;
        if (i == ToggleIndex) { SetOpen(!open); return; }
        if (i == MinusIndex || i == PlusIndex)
        {
            QuestMicSensitivity.Value += i == PlusIndex ? 1 : -1;
            Debug.Log($"[QuestSceneMenu] 麥克風靈敏度 {QuestMicSensitivity.Value}");
            ShowValue();
            Paint();
            return;
        }
        if (i < FirstScene) return;
        Paint();
        Go(entries[i - FirstScene]);
    }

    private void ShowValue() => labels[ValueIndex].text = $"靈敏度 {QuestMicSensitivity.Value}";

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

    private void SetOpen(bool value)
    {
        open = value;
        idle = 0f;
        for (int i = 1; i < buttons.Length; i++) buttons[i].gameObject.SetActive(open);
        labels[ToggleIndex].text = open ? "收起" : "設定";
        Paint();
    }

    private void Paint()
    {
        string current = SceneManager.GetActiveScene().name;
        var block = new MaterialPropertyBlock();
        for (int i = 0; i < backs.Length; i++)
        {
            bool here = i >= FirstScene && entries[i - FirstScene].scene == current;
            Color c = i == flashIndex ? Pressed : here ? Current : Idle;
            block.SetColor("_Color", c);
            backs[i].SetPropertyBlock(block);
        }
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
