using UnityEngine;

/// <summary>
/// 測試工具：用游標標出左右手的掌心與指尖，並在畫面上顯示手勢與手指伸直程度。
/// 只用來調整與驗收，不參與遊戲判定；關閉這個元件就會全部隱藏。
/// </summary>
[DefaultExecutionOrder(20)] // 等 HandGestureDetector 算完
public class HandGestureMonitor : MonoBehaviour
{
    [SerializeField] private HandGestureDetector detector;
    [SerializeField, Tooltip("可留空；有指定時會顯示觸手攻擊狀態")]
    private ShadowAttackController attack;
    [SerializeField, Tooltip("可留空；有指定時會顯示擦除進度")]
    private NameEraseController erase;
    [SerializeField, Tooltip("可留空；有指定時會顯示書寫進度")]
    private StrokeWritingController writing;
    [SerializeField, Tooltip("可留空；有指定時會顯示霧氣狀態")]
    private FogController fog;
    [SerializeField, Tooltip("可留空；有指定時會顯示目前階段")]
    private Level03Controller level;

    [Header("Cursors")]
    [SerializeField] private Transform leftCursor;
    [SerializeField] private Transform rightCursor;
    [SerializeField, Tooltip("勾選才顯示掌心的大圓球；預設只顯示伸食指時的指尖小圓球")]
    private bool showPalmCursor = false;
    [SerializeField, Min(0f), Tooltip("張開手掌時，掌心游標的大小")]
    private float palmSize = 0.8f;
    [SerializeField, Min(0f), Tooltip("伸食指時，指尖游標的大小")]
    private float fingertipSize = 0.25f;
    [SerializeField, Min(0f), Tooltip("沒有手勢時，掌心游標的大小")]
    private float idleSize = 0.35f;

    private GUIStyle style;

    private void Start()
    {
        if (detector == null || leftCursor == null || rightCursor == null)
        {
            Debug.LogError("HandGestureMonitor 沒有指定 HandGestureDetector 或游標。", this);
            enabled = false;
        }
    }

    private void Update()
    {
        UpdateCursor(detector.Left, leftCursor);
        UpdateCursor(detector.Right, rightCursor);
    }

    private void OnDisable()
    {
        if (leftCursor != null) leftCursor.gameObject.SetActive(false);
        if (rightCursor != null) rightCursor.gameObject.SetActive(false);
    }

    private void UpdateCursor(HandGestureDetector.Hand hand, Transform cursor)
    {
        bool isPointing = hand.Gesture == HandGesture.Point;
        // 掌心的大圓球不顯示，只在伸食指（書寫）時顯示指尖小圓球
        bool show = hand.IsAvailable && (isPointing || showPalmCursor);
        cursor.gameObject.SetActive(show);
        if (!show)
            return;

        cursor.position = isPointing ? hand.FingertipPosition : hand.PalmPosition;

        float size = isPointing ? fingertipSize : hand.Gesture == HandGesture.OpenPalm ? palmSize : idleSize;
        cursor.localScale = Vector3.one * size;
    }

    private void OnGUI()
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, richText = false };
            style.normal.textColor = Color.white;
        }

        style.fontSize = Mathf.Max(12, Screen.height / 45);
        string text = Describe("左手", detector.Left) + "\n" + Describe("右手", detector.Right);
        if (attack != null)
            text += "\n觸手　" + DescribeAttack();
        if (erase != null)
            text += "\n擦除　" + (erase.IsComplete ? "完成" : $"{erase.Progress:P0}（到 {erase.RequiredRatio:P0} 完成）");
        if (writing != null)
            text += "\n書寫　" + DescribeWriting();
        if (fog != null)
            text += "\n霧氣　" + DescribeFog();
        if (level != null)
            text = "階段　" + DescribeLevel() + "\n" + text;
        var content = new GUIContent(text);
        Vector2 size = style.CalcSize(content);
        GUI.Box(new Rect(12f, 12f, size.x, size.y), content, style);
    }

    private static string Describe(string label, HandGestureDetector.Hand hand)
    {
        if (!hand.IsAvailable)
            return label + "　沒有追蹤到";

        return $"{label}　{(hand.IsRestrained ? "被抓住！" : "")}{DescribeGesture(hand.Gesture)}　伸直程度：" +
               $"食指 {hand.GetStraightness(0):F2}　中指 {hand.GetStraightness(1):F2}　" +
               $"無名指 {hand.GetStraightness(2):F2}　小指 {hand.GetStraightness(3):F2}";
    }

    private string DescribeLevel()
    {
        switch (level.State)
        {
            case Level03State.Fogged: return "吹散霧氣";
            case Level03State.MuralRevealed: return "看到壁畫，等霧氣恢復";
            case Level03State.QuestionHidden: return "再次吹散霧氣";
            case Level03State.Erasing: return "用手掌擦掉「頓」";
            case Level03State.Writing: return "用食指寫「門」";
            default: return "PASS";
        }
    }

    private string DescribeFog()
    {
        string text = $"濃度 {fog.Density:P0}　";
        if (fog.IsDissipating) return text + "已散開，不再恢復";
        if (fog.BlowStrength > 0f) return text + "吹氣中";
        if (fog.Density >= 1f) return text + "按住 F 吹散";
        return text + (fog.TimeUntilRecovery > 0f ? $"{fog.TimeUntilRecovery:F0} 秒後恢復" : "恢復中");
    }

    private string DescribeWriting()
    {
        if (writing.IsComplete) return "完成";
        if (!writing.IsWriting) return "還沒開始";
        return $"第 {writing.CompletedStrokes + 1} / {writing.StrokeCount} 畫　{(writing.IsPenDown ? "書寫中" : "從起點下筆")}";
    }

    private string DescribeAttack()
    {
        switch (attack.State)
        {
            case AttackState.Waiting: return $"{attack.TimeUntilAttack:F0} 秒後攻擊";
            case AttackState.Warning: return "預警！";
            case AttackState.Reaching: return "攻擊中";
            case AttackState.Holding: return "抓住了，按 Space 掙脫";
            default: return "未啟動";
        }
    }

    private static string DescribeGesture(HandGesture gesture)
    {
        switch (gesture)
        {
            case HandGesture.OpenPalm: return "張開手掌";
            case HandGesture.Point: return "伸食指";
            default: return "沒有手勢";
        }
    }
}
