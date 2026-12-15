using UnityEngine;

/// <summary>
/// 測試工具：用游標標出左右手的掌心與指尖，並在畫面上顯示手勢與手指伸直程度。
/// 只用來調整與驗收，不參與遊戲判定；關閉這個元件就會全部隱藏。
/// </summary>
[DefaultExecutionOrder(20)] // 等 HandGestureDetector 算完
public class HandGestureMonitor : MonoBehaviour
{
    [SerializeField] private HandGestureDetector detector;

    [Header("Cursors")]
    [SerializeField] private Transform leftCursor;
    [SerializeField] private Transform rightCursor;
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
        cursor.gameObject.SetActive(hand.IsAvailable);
        if (!hand.IsAvailable)
            return;

        bool isPointing = hand.Gesture == HandGesture.Point;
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
        var content = new GUIContent(Describe("左手", detector.Left) + "\n" + Describe("右手", detector.Right));
        Vector2 size = style.CalcSize(content);
        GUI.Box(new Rect(12f, 12f, size.x, size.y), content, style);
    }

    private static string Describe(string label, HandGestureDetector.Hand hand)
    {
        if (!hand.IsAvailable)
            return label + "　沒有追蹤到";

        return $"{label}　{DescribeGesture(hand.Gesture)}　伸直程度：" +
               $"食指 {hand.GetStraightness(0):F2}　中指 {hand.GetStraightness(1):F2}　" +
               $"無名指 {hand.GetStraightness(2):F2}　小指 {hand.GetStraightness(3):F2}";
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
