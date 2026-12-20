using ShadowDust.ShadowCubes;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Hands;

/// <summary>
/// 視野右下角的小選單：用食指尖往前戳「場景」展開，再戳要去的場景就跳過去，幾秒沒動自己收起來。
/// 選單慢慢跟著頭走，手指靠近時停住，戳的時候不會跑掉。只在 Quest 場景（QuestScenes 產生）裡用。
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

    [Tooltip("相對頭的位置（真實公尺）：右、下、前")]
    public Vector3 offset = new Vector3(0.17f, -0.17f, 0.42f);
    [Tooltip("跟著頭移動的快慢")]
    public float follow = 3f;
    [Tooltip("指尖離選單多近就停住不跟（真實公尺）")]
    public float holdDistance = 0.15f;
    public Vector2 buttonSize = new Vector2(0.075f, 0.03f);
    public float gap = 0.006f;
    [Tooltip("展開後幾秒沒動就收起來")]
    public float collapseAfter = 6f;

    static readonly Color Idle = new Color(0.08f, 0.06f, 0.05f, 0.72f);
    static readonly Color Current = new Color(0.45f, 0.3f, 0.12f, 0.85f);
    static readonly Color Pressed = new Color(0.9f, 0.6f, 0.2f, 0.95f);

    private Transform[] buttons;      // 0 = 「場景」開關，1.. = entries
    private Renderer[] backs;
    private TextMesh[] labels;
    private readonly Vector3[] lastTip = new Vector3[3];
    private readonly bool[] hadTip = new bool[3];
    private bool open;
    private float idle;
    private float flash = -1f;
    private int flashIndex = -1;
    private bool placed;
    private bool loading;

    public bool Open => open;
    public int Count => buttons == null ? 0 : buttons.Length;
    public Transform Button(int i) => buttons[i];
    public TextMesh Label(int i) => labels[i];
    public Renderer Back(int i) => backs[i];

    private void Awake()
    {
        int n = entries.Length + 1;
        buttons = new Transform[n];
        backs = new Renderer[n];
        labels = new TextMesh[n];
        string current = SceneManager.GetActiveScene().name;
        for (int i = 0; i < n; i++)
        {
            string label = i == 0 ? "場景" : entries[i - 1].label;
            var button = new GameObject("按鈕 " + label).transform;
            button.SetParent(transform, false);
            // 開關在最下面，展開的場景往上排
            button.localPosition = new Vector3(0f, i * (buttonSize.y + gap), 0f);

            var back = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(back.GetComponent<Collider>());
            back.name = "底";
            back.transform.SetParent(button, false);
            back.transform.localScale = new Vector3(buttonSize.x, buttonSize.y, 1f);
            var r = back.GetComponent<MeshRenderer>();
            r.sharedMaterial = panelMaterial;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;

            var textGo = new GameObject("字");
            textGo.transform.SetParent(button, false);
            textGo.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            var text = textGo.AddComponent<TextMesh>();
            text.font = font;
            textGo.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            textGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.fontSize = 64;
            text.characterSize = 0.0024f;
            text.color = Color.white;
            text.text = label;

            buttons[i] = button;
            backs[i] = r;
            labels[i] = text;
            button.gameObject.SetActive(i == 0);
        }
        for (int i = 1; i < n; i++)
            if (entries[i - 1].scene == current) labels[i].text = "● " + entries[i - 1].label;
        Paint();
    }

    private void LateUpdate()
    {
        if (head == null)
            return;
        Follow();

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
        }
        if (flash >= 0f)
        {
            flash -= Time.unscaledDeltaTime;
            if (flash < 0f) { flashIndex = -1; Paint(); }
        }
    }

    /// <summary>跟著頭走；任何一隻手的指尖靠近選單時停住。</summary>
    private void Follow()
    {
        float s = head.lossyScale.x;
        transform.localScale = Vector3.one * s;
        Vector3 target = head.TransformPoint(offset);
        Quaternion facing = Quaternion.LookRotation(target - head.position, head.up);
        if (!placed)
        {
            transform.SetPositionAndRotation(target, facing);
            placed = true;
            return;
        }
        if (FingerNear())
            return;
        float k = 1f - Mathf.Exp(-follow * Time.unscaledDeltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(transform.position, target, k), Quaternion.Slerp(transform.rotation, facing, k));
    }

    private bool FingerNear()
    {
        if (source == null) return false;
        float top = open ? (buttons.Length - 1) * (buttonSize.y + gap) : 0f;
        for (int h = 0; h < 2; h++)
        {
            var hand = source.GetHand(h == 0);
            if (hand == null) continue;
            Vector3 p = transform.InverseTransformPoint(hand.World(XRHandJointID.IndexTip));
            if (Mathf.Abs(p.x) < buttonSize.x * 0.5f + holdDistance && p.y > -holdDistance && p.y < top + holdDistance
                && p.z > -holdDistance && p.z < 0.05f)
                return true;
        }
        return false;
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
            if (!buttons[i].gameObject.activeSelf) continue;
            Vector3 c = buttons[i].localPosition;
            if (Mathf.Abs(now.x - c.x) <= buttonSize.x * 0.5f && Mathf.Abs(now.y - c.y) <= buttonSize.y * 0.5f)
            {
                Press(i);
                return i;
            }
        }
        return -1;
    }

    /// <summary>0 = 展開或收起，其他 = 跳到 entries[i - 1]。</summary>
    public void Press(int i)
    {
        flashIndex = i;
        flash = 0.15f;
        idle = 0f;
        if (i == 0)
        {
            SetOpen(!open);
            return;
        }
        Paint();
        Go(entries[i - 1]);
    }

    private void SetOpen(bool value)
    {
        open = value;
        idle = 0f;
        for (int i = 1; i < buttons.Length; i++) buttons[i].gameObject.SetActive(open);
        labels[0].text = open ? "收起" : "場景";
        Paint();
    }

    private void Paint()
    {
        string current = SceneManager.GetActiveScene().name;
        var block = new MaterialPropertyBlock();
        for (int i = 0; i < backs.Length; i++)
        {
            Color c = i == flashIndex ? Pressed : i > 0 && entries[i - 1].scene == current ? Current : Idle;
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
