using ShadowDust.ShadowCubes;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;

/// <summary>
/// 頭盔裡的開場運鏡（主選單的開場、Level001 從棺木醒來）。只在 Quest 場景（QuestScenes 產生）裡用。
///   電腦版由 Cinemachine 直接搬動 Main Camera；頭盔裡相機是玩家的頭，不能被搶走。
///   這裡把 Cinemachine 的輸出改到一個看不見的「運鏡位置」，再移動整個頭盔架，讓玩家的眼睛跟著它走、轉身跟著它轉，
///   低頭抬頭仍由玩家自己（只跟水平方向，比較不會暈）。運鏡結束後頭盔架回到關卡原本的位置。
///   FaintEffect（眼皮與模糊）是全螢幕後製，頭盔裡改成眼前一片會變暗的黑幕。
///   跳過：雙手舉到眼前幾秒（電腦版是 Esc）。
/// </summary>
[DefaultExecutionOrder(32000)] // 要排在 CinemachineBrain 之後，用這一幀算好的運鏡位置
public class QuestCutscene : MonoBehaviour
{
    public QuestRig rig;
    public QuestHandSource source;
    public CinemachineBrain brain;
    [Tooltip("Cinemachine 改搬這個物件，頭盔架跟著它")]
    public Transform shot;
    [Tooltip("運鏡時這個 Director 在播才顯示跳過提示、才能跳過")]
    public PlayableDirector director;
    [Tooltip("Timeline 控制的眼皮數值；元件本身在頭盔裡關掉，不做全螢幕後製")]
    public FaintEffect faint;
    [Tooltip("跳過時呼叫它的哪個方法（MainMenuController.SkipOpening、Level01Intro.Skip）")]
    public MonoBehaviour skipTarget;
    public string skipMethod = "Skip";
    public Material overlayMaterial;
    public Font font;
    [Tooltip("雙手要舉幾秒才跳過")]
    public float skipHoldSeconds = 2f;
    public string skipHint = "雙手舉到眼前，跳過";
    [Tooltip("運鏡時頭盔架的大小；運鏡照正常人的視角拍，用 1。結束後回到關卡原本的大小")]
    public float followScale = 1f;

    public bool Following { get; private set; }
    public float Darkness { get; private set; }
    public float SkipHeld { get; private set; }

    private bool savedCustom;
    private Vector3 savedPosition;
    private float savedYaw, savedScale;
    private float headYawAtStart;
    private Transform head;
    private Renderer veil;
    private MaterialPropertyBlock block;
    private TextMesh hint;
    private bool skipped;
    private bool skipArmed;

    private void Awake()
    {
        head = rig.head;
        if (brain != null && shot != null)
            brain.ControlledObject = shot.gameObject;

        // 眼前的黑幕：跟著頭，最後才畫，不投影
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(q.GetComponent<Collider>());
        q.name = "Quest Eyelids（眼皮）";
        q.transform.SetParent(head, false);
        veil = q.GetComponent<MeshRenderer>();
        veil.sharedMaterial = overlayMaterial;
        veil.shadowCastingMode = ShadowCastingMode.Off;
        veil.receiveShadows = false;
        veil.sortingOrder = 32000;
        veil.enabled = false;
        block = new MaterialPropertyBlock();

        var t = new GameObject("Quest Skip Hint（跳過提示）");
        t.transform.SetParent(head, false);
        hint = t.AddComponent<TextMesh>();
        hint.font = font;
        var tr = t.GetComponent<MeshRenderer>();
        tr.sharedMaterial = font.material;
        tr.shadowCastingMode = ShadowCastingMode.Off;
        tr.sortingOrder = 32001;
        hint.anchor = TextAnchor.MiddleCenter;
        hint.alignment = TextAlignment.Center;
        hint.fontSize = 64;
        hint.color = new Color(0.95f, 0.8f, 0.5f, 0.85f);
        hint.text = "";
    }

    private void LateUpdate()
    {
        if (faint != null && faint.enabled)
            faint.enabled = false; // Level01Intro 會把它打開；頭盔裡用黑幕代替全螢幕後製

        bool on = brain != null && brain.isActiveAndEnabled && brain.ActiveVirtualCamera != null;
        if (on && !Following) Begin();
        else if (!on && Following) End();
        if (Following) Follow();

        UpdateVeil();
        UpdateSkip();
    }

    private void Begin()
    {
        Following = true;
        rig.Suspended = true;
        savedCustom = rig.customSpot;
        savedPosition = rig.headPosition;
        savedYaw = rig.headYaw;
        savedScale = rig.transform.localScale.x;
        headYawAtStart = Yaw(head.localRotation * Vector3.forward);
        Debug.Log("[QuestCutscene] 開始運鏡，頭盔架跟著運鏡走");
    }

    /// <summary>眼睛放到運鏡位置；水平方向照運鏡轉，玩家自己的轉頭照樣有效。</summary>
    private void Follow()
    {
        float s = followScale; // 每一格都設：中途被改回關卡的 7 倍時，轉頭會晃得很大
        rig.transform.localScale = Vector3.one * s;
        var rotation = Quaternion.Euler(0f, Yaw(shot.forward) - headYawAtStart, 0f);
        rig.transform.SetPositionAndRotation(shot.position - rotation * (head.localPosition * s), rotation);
    }

    private void End()
    {
        Following = false;
        rig.Suspended = false;
        rig.customSpot = savedCustom;
        rig.headPosition = savedPosition;
        rig.headYaw = savedYaw;
        rig.transform.localScale = Vector3.one * savedScale;
        rig.AlignToRoom(head.localPosition, head.localRotation); // 面向用記住的正面，不管這一刻在看哪裡
        Debug.Log("[QuestCutscene] 運鏡結束，回到關卡位置");
    }

    private void UpdateVeil()
    {
        float eye = faint != null ? faint.eyeOpen : 1f;
        float blur = faint != null ? faint.blur : 0f;
        Darkness = Mathf.Clamp01(Mathf.Max(1f - eye, blur * 0.35f));
        bool show = Darkness > 0.001f && (Following || (director != null && director.state == PlayState.Playing));
        veil.enabled = show;
        if (!show) return;
        // 放在相機近裁切面外一點，大到蓋住整個視野
        var cam = head.GetComponent<Camera>();
        float scale = Mathf.Max(1e-4f, head.lossyScale.x);
        float d = Mathf.Max(0.06f, (cam != null ? cam.nearClipPlane : 0.05f) * 1.5f / scale);
        veil.transform.localPosition = new Vector3(0f, 0f, d);
        veil.transform.localRotation = Quaternion.identity;
        veil.transform.localScale = new Vector3(d * 8f, d * 8f, 1f);
        block.SetColor("_Color", new Color(0f, 0f, 0f, Darkness));
        veil.SetPropertyBlock(block);
    }

    private void UpdateSkip()
    {
        bool playing = !skipped && skipTarget != null && director != null && director.state == PlayState.Playing;
        if (!playing)
        {
            SkipHeld = 0f;
            skipArmed = false;
            if (hint.text != "") hint.text = "";
            return;
        }
        // 手要真的舉到眼前；運鏡開始後要先看到一次手放下，舉手開始遊戲的那個動作不能直接接成跳過
        bool up = QuestRaiseHands.BothUp(source, head);
        if (!up) skipArmed = true;
        SkipHeld = skipArmed && up ? SkipHeld + Time.deltaTime : 0f;
        string s = SkipHeld > 0f ? skipHint + "\n" + new string('●', Mathf.CeilToInt(SkipHeld / skipHoldSeconds * 5f)) : skipHint;
        if (hint.text != s) hint.text = s;
        // 視野右下，跟著頭
        var cam = head.GetComponent<Camera>();
        float scale = Mathf.Max(1e-4f, head.lossyScale.x);
        float d = Mathf.Max(0.6f, (cam != null ? cam.nearClipPlane : 0.05f) * 2f / scale);
        hint.transform.localPosition = new Vector3(0.2f, -0.17f, 1f) * d;
        hint.transform.localRotation = Quaternion.identity;
        hint.characterSize = 0.0045f * d;
        if (SkipHeld >= skipHoldSeconds) Skip();
    }

    public void Skip()
    {
        if (skipped || skipTarget == null) return;
        skipped = true;
        hint.text = "";
        Debug.Log($"[QuestCutscene] 跳過運鏡（{skipTarget.GetType().Name}.{skipMethod}），手 {QuestRaiseHands.Describe(source, head)}");
        skipTarget.SendMessage(skipMethod, SendMessageOptions.DontRequireReceiver);
    }

    private static float Yaw(Vector3 forward) => Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
}
