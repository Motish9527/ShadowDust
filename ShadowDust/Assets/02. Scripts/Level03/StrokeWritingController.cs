using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 用食指依照筆畫引導寫字。玩家從起點開始，依序經過每個 StrokeCheckpoint 就完成一畫；
/// 墨跡沿著筆畫路徑顯示，所以手稍微抖動也不會變形。
/// 抬筆或被觸手抓住時，只重來目前這一畫，已完成的筆畫會保留。
/// 全部寫完後，可以讓刻好的完整名字淡入，手寫的墨跡同時沉進去消失。
/// </summary>
[DefaultExecutionOrder(15)] // 等 ShadowAttackController 更新完手是否被抓住
public class StrokeWritingController : MonoBehaviour
{
    private static readonly int VisibilityId = Shader.PropertyToID("_Visibility");

    [Header("References")]
    [SerializeField] private HandGestureDetector hands;
    [SerializeField, Tooltip("依筆順排列；每個物件底下放這一畫的 StrokeCheckpoint")]
    private Transform[] strokes = new Transform[0];

    [Header("Writing")]
    [SerializeField, Min(0f), Tooltip("手勢中斷在幾秒內不算抬筆，避免辨識閃爍造成重寫")]
    private float penLiftGracePeriod = 0.3f;

    [Header("Visual")]
    [SerializeField, Tooltip("目前筆畫的引導線")]
    private LineRenderer guideLine;
    [SerializeField, Tooltip("墨跡的樣板，每一畫會複製一條")]
    private LineRenderer inkTemplate;
    [SerializeField, Tooltip("標示起點，會忽大忽小")]
    private Transform startMarker;
    [SerializeField, Tooltip("還沒下筆時沿著路徑移動，示範書寫方向")]
    private Transform directionMarker;
    [SerializeField, Min(0.1f), Tooltip("示範點每秒移動多遠")]
    private float directionSpeed = 2f;
    [SerializeField, Tooltip("可不指定。寫完後淡入的完整名字；材質用 ShadowDust/Erasable Text，Visibility 設 0")]
    private Renderer completedName;
    [SerializeField, Min(0.01f), Tooltip("完整名字淡入、墨跡消失要幾秒")]
    private float revealDuration = 1.2f;

    [Header("Events")]
    [SerializeField, Tooltip("每完成一畫時觸發")]
    private UnityEvent onStrokeCompleted = new UnityEvent();
    [SerializeField, Tooltip("所有筆畫都完成時觸發")]
    private UnityEvent onCompleted = new UnityEvent();

    private readonly List<StrokeCheckpoint> checkpoints = new List<StrokeCheckpoint>();
    private readonly List<LineRenderer> inks = new List<LineRenderer>();
    private MaterialPropertyBlock properties;
    private float inkWidth;
    private float reveal; // 完整名字淡入的進度，0～1
    private HandGestureDetector.Hand writer; // 正在書寫的手；null 表示還沒下筆
    private LineRenderer ink;
    private Vector3 startMarkerScale;
    private Vector2 lastFingertip;
    private float penLiftTime;
    private float hintTime;
    private float segmentProgress; // 目前這一段寫了多少，0～1
    private int nextCheckpoint;

    public bool IsWriting { get; private set; }
    public bool IsComplete { get; private set; }
    public int CompletedStrokes { get; private set; }
    public int StrokeCount => strokes.Length;
    public bool IsPenDown => writer != null;

    private void Start()
    {
        if (hands == null || guideLine == null || inkTemplate == null || startMarker == null
            || directionMarker == null || !HasValidStrokes())
        {
            Debug.LogError("StrokeWritingController 有欄位沒有指定，或有筆畫少於兩個 StrokeCheckpoint。", this);
            enabled = false;
            return;
        }

        Initialize();
    }

    private void Initialize()
    {
        startMarkerScale = startMarker.localScale;
        inkTemplate.gameObject.SetActive(false);

        // LineRenderer 的粗細不受物件縮放影響，這裡補上，讓整組文字可以一起縮放
        guideLine.widthMultiplier *= Mathf.Abs(guideLine.transform.lossyScale.x);
        inkTemplate.widthMultiplier *= Mathf.Abs(inkTemplate.transform.lossyScale.x);
        inkWidth = inkTemplate.widthMultiplier;
        ShowHints(false);
        guideLine.enabled = false;

        if (completedName != null)
        {
            properties = new MaterialPropertyBlock();
            SetReveal(0f);
        }
    }

    private bool HasValidStrokes()
    {
        foreach (Transform stroke in strokes)
        {
            if (stroke == null || stroke.GetComponentsInChildren<StrokeCheckpoint>(true).Length < 2)
                return false;
        }
        return strokes.Length > 0;
    }

    /// <summary>開始書寫，顯示第一畫的引導。</summary>
    public void BeginWriting()
    {
        if (IsWriting || IsComplete)
            return;

        IsWriting = true;
        PrepareStroke();
    }

    private void Update()
    {
        Step(Time.deltaTime);
    }

    private void Step(float deltaTime)
    {
        if (IsComplete && reveal < 1f)
            SetReveal(Mathf.MoveTowards(reveal, 1f, deltaTime / revealDuration));

        if (!IsWriting)
            return;

        if (writer == null)
            TryBeginStroke();
        else
            ContinueStroke(deltaTime);

        if (IsWriting)
            UpdateHints(deltaTime);
    }

    private static bool IsPointing(HandGestureDetector.Hand hand)
    {
        return hand.CanAct && hand.Gesture == HandGesture.Point;
    }

    private void TryBeginStroke()
    {
        if (!TryPenDown(hands.Left))
            TryPenDown(hands.Right);
    }

    private bool TryPenDown(HandGestureDetector.Hand hand)
    {
        Vector2 fingertip = hand.FingertipPosition;
        if (!IsPointing(hand) || !checkpoints[0].IsCrossedBy(fingertip, fingertip))
            return false;

        writer = hand;
        lastFingertip = fingertip;
        penLiftTime = 0f;
        nextCheckpoint = 1;
        segmentProgress = 0f;
        DrawInk();
        return true;
    }

    private void ContinueStroke(float deltaTime)
    {
        if (writer.IsRestrained)
        {
            ResetStroke("Grabbed");
            return;
        }

        if (!IsPointing(writer))
        {
            penLiftTime += deltaTime;
            if (penLiftTime > penLiftGracePeriod)
                ResetStroke("Pen Lifted");
            return;
        }

        penLiftTime = 0f;
        Vector2 fingertip = writer.FingertipPosition;

        while (nextCheckpoint < checkpoints.Count
               && checkpoints[nextCheckpoint].IsCrossedBy(lastFingertip, fingertip))
        {
            // 下一個點只看這個點之後的移動，避免倒著經過也算
            lastFingertip = ClosestOnSegment(checkpoints[nextCheckpoint].Position, lastFingertip, fingertip);
            nextCheckpoint++;
            segmentProgress = 0f;
        }

        lastFingertip = fingertip;

        if (nextCheckpoint >= checkpoints.Count)
        {
            CompleteStroke();
            return;
        }

        Vector2 from = checkpoints[nextCheckpoint - 1].Position;
        Vector2 to = checkpoints[nextCheckpoint].Position;
        segmentProgress = Mathf.Max(segmentProgress, ProjectOnSegment(fingertip, from, to));
        DrawInk();
    }

    private void ResetStroke(string reason)
    {
        Debug.Log($"Stroke {CompletedStrokes + 1} Reset - {reason}");
        writer = null;
        ink.positionCount = 0;
        hintTime = 0f;
    }

    private void CompleteStroke()
    {
        DrawInk();
        writer = null;
        CompletedStrokes++;
        Debug.Log($"Stroke Completed: {CompletedStrokes} / {strokes.Length}");
        onStrokeCompleted.Invoke();

        if (CompletedStrokes < strokes.Length)
        {
            PrepareStroke();
            return;
        }

        IsWriting = false;
        IsComplete = true;
        guideLine.enabled = false;
        ShowHints(false);
        Debug.Log("Writing Completed");
        onCompleted.Invoke();
    }

    /// <summary>準備下一畫：讀取路徑、顯示引導線，並建立新的墨跡。</summary>
    private void PrepareStroke()
    {
        strokes[CompletedStrokes].GetComponentsInChildren(true, checkpoints);
        hintTime = 0f;

        guideLine.enabled = true;
        guideLine.positionCount = checkpoints.Count;
        for (int i = 0; i < checkpoints.Count; i++)
            guideLine.SetPosition(i, OnLayer(checkpoints[i].Position, guideLine.transform));

        ink = Instantiate(inkTemplate, inkTemplate.transform.parent);
        ink.name = "Ink_" + (CompletedStrokes + 1);
        ink.positionCount = 0;
        ink.gameObject.SetActive(true);
        inks.Add(ink);
    }

    /// <summary>完整名字淡入，墨跡同時變細消失；沒有指定完整名字時保留墨跡。</summary>
    private void SetReveal(float value)
    {
        reveal = value;
        if (completedName == null)
            return;

        completedName.GetPropertyBlock(properties);
        properties.SetFloat(VisibilityId, reveal);
        completedName.SetPropertyBlock(properties);

        foreach (LineRenderer line in inks)
            line.widthMultiplier = inkWidth * (1f - reveal);
    }

    private void DrawInk()
    {
        bool finished = nextCheckpoint >= checkpoints.Count;
        ink.positionCount = finished ? checkpoints.Count : nextCheckpoint + 1;

        for (int i = 0; i < nextCheckpoint; i++)
            ink.SetPosition(i, OnLayer(checkpoints[i].Position, ink.transform));

        if (!finished)
        {
            Vector2 tip = Vector2.Lerp(
                checkpoints[nextCheckpoint - 1].Position, checkpoints[nextCheckpoint].Position, segmentProgress);
            ink.SetPosition(nextCheckpoint, OnLayer(tip, ink.transform));
        }
    }

    private void UpdateHints(float deltaTime)
    {
        ShowHints(writer == null);
        if (writer != null)
            return;

        hintTime += deltaTime;
        startMarker.position = OnLayer(checkpoints[0].Position, startMarker);
        startMarker.localScale = startMarkerScale * (1f + 0.25f * Mathf.Sin(hintTime * 6f));
        directionMarker.position = OnLayer(PointAlongStroke(hintTime * directionSpeed), directionMarker);
    }

    private void ShowHints(bool visible)
    {
        startMarker.gameObject.SetActive(visible);
        directionMarker.gameObject.SetActive(visible);
    }

    /// <summary>從起點沿著路徑走 distance 的位置；走到終點後從頭循環。</summary>
    private Vector2 PointAlongStroke(float distance)
    {
        float length = 0f;
        for (int i = 1; i < checkpoints.Count; i++)
            length += Vector2.Distance(checkpoints[i - 1].Position, checkpoints[i].Position);

        distance = Mathf.Repeat(distance, length + directionSpeed * 0.5f); // 到終點後停半秒

        for (int i = 1; i < checkpoints.Count; i++)
        {
            Vector2 from = checkpoints[i - 1].Position;
            Vector2 to = checkpoints[i].Position;
            float segment = Vector2.Distance(from, to);
            if (distance <= segment)
                return Vector2.MoveTowards(from, to, distance);
            distance -= segment;
        }

        return checkpoints[checkpoints.Count - 1].Position;
    }

    private static Vector3 OnLayer(Vector2 position, Transform layer)
    {
        return new Vector3(position.x, position.y, layer.position.z);
    }

    private static float ProjectOnSegment(Vector2 point, Vector2 from, Vector2 to)
    {
        Vector2 direction = to - from;
        float lengthSquared = direction.sqrMagnitude;
        return lengthSquared > 0f ? Mathf.Clamp01(Vector2.Dot(point - from, direction) / lengthSquared) : 0f;
    }

    private static Vector2 ClosestOnSegment(Vector2 point, Vector2 from, Vector2 to)
    {
        return Vector2.Lerp(from, to, ProjectOnSegment(point, from, to));
    }
}
