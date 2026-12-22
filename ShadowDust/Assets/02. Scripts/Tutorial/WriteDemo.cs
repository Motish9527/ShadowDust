using System.Collections;
using ShadowDust.ShadowCubes;
using UnityEngine;

public enum WriteDemoStep
{
    Fogged,
    Blow,
    FogReturns,
    BlowAgain,
    Erase,
    Tentacle,
    Struggle,
    EraseAgain,
    Write,
    Done,
    Leaving
}

/// <summary>
/// 第三關前的示範：對著牆吹氣把霧吹散，停下來霧會飄回來，再吹一次；張開手掌擦掉錯字，
/// 擦到一半被黑色觸手抓住，用力甩手掙脫後接著擦；最後伸出食指照筆順寫上正確的字。
/// 吹氣只用畫面表示（DemoBreath），不收音。示範的手透過 DemoHandTracker 當成玩家的手，
/// 手勢、擦除、書寫、觸手都是第三關真正的判定（HandGestureDetector、NameEraseController、StrokeWritingController、ShadowAttackController）。
/// 示範場景不放 ArduinoBinding，不會拉到真的繩子。
/// </summary>
public class WriteDemo : LevelDemo
{
    [Header("Hand")]
    [SerializeField, Tooltip("示範的右手；它的 Source 要留空")]
    private MediaPipeHandRig hand;

    [SerializeField, Tooltip("把示範的手交給第三關的判定元件")]
    private DemoHandTracker tracker;

    [SerializeField, Tooltip("用來取得投影平面")]
    private HandGestureDetector detector;

    [SerializeField, Min(0.01f), Tooltip("手腕到中指根部的長度")]
    private float handSize = 0.63f;

    [SerializeField, Tooltip("張開手掌擦字時的角度；(0,0,0) 是手背朝玩家、手指朝上")]
    private Vector3 wipeAngles = new Vector3(0f, -10f, 5f);

    [SerializeField, Tooltip("伸食指寫字時的角度")]
    private Vector3 pointAngles = new Vector3(0f, -25f, 18f);

    [SerializeField, Tooltip("手從畫面外進來時，影子的起點")]
    private Vector2 handEntry = new Vector2(3f, -11f);

    [Header("Wall")]
    [SerializeField] private DemoBreath breath;
    [SerializeField] private NameEraseController erase;
    [SerializeField] private StrokeWritingController writing;

    [SerializeField, Tooltip("黑色觸手；間隔設短一點，示範叫它時馬上出來")]
    private ShadowAttackController attack;

    [SerializeField, Tooltip("寫錯的字")]
    private Renderer wrongCharacter;

    [SerializeField, Tooltip("正確的字；底下是引導線、墨跡和起點標記")]
    private Transform correctCharacter;

    [SerializeField, Tooltip("依筆順排列，和 StrokeWritingController 的一樣")]
    private Transform[] strokes = new Transform[0];

    [SerializeField, Min(0.1f), Tooltip("寫字時指尖每秒移動多遠")]
    private float writeSpeed = 2.2f;

    [SerializeField, Min(0f), Tooltip("甩手時左右晃多遠")]
    private float shakeDistance = 0.75f;

    [SerializeField, Min(0.1f), Tooltip("甩手幾秒後掙脫")]
    private float shakeSeconds = 2f;

    [Header("Steps")]
    [SerializeField, TextArea]
    private string foggedText = "牆被霧遮住了……";

    [SerializeField, TextArea]
    private string blowText = "對著牆吹氣，把霧吹散";

    [SerializeField, TextArea]
    private string fogReturnsText = "停下來，霧會慢慢飄回來";

    [SerializeField, TextArea]
    private string blowAgainText = "再吹一次";

    [SerializeField, TextArea]
    private string eraseText = "這個字寫錯了\n張開手掌，把它擦掉";

    [SerializeField, TextArea]
    private string tentacleText = "小心！黑色觸手會抓住你的手";

    [SerializeField, TextArea]
    private string struggleText = "被抓住就不能擦了\n用力甩手，掙脫它！";

    [SerializeField, TextArea]
    private string eraseAgainText = "掙脫了！\n接著把字擦乾淨";

    [SerializeField, TextArea]
    private string writeText = "伸出食指\n照著線，一筆一筆寫上正確的字";

    [SerializeField, TextArea]
    private string doneText = "寫對了！";

    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private readonly Vector3[] shape = new Vector3[DemoHandShapes.JointCount];
    private readonly Vector3[] joints = new Vector3[DemoHandShapes.JointCount];
    private MaterialPropertyBlock tintBlock;
    private Vector2 target; // 掌心或指尖的影子要落在哪裡
    private float pointing; // 0 張開手掌，1 只伸食指
    private float shakeRoll; // 甩手時手腕轉幾度
    private bool handVisible;

    public WriteDemoStep Step { get; private set; }
    public NameEraseController Erase => erase;
    public StrokeWritingController Writing => writing;
    public float FogDensity => breath.Density;

    /// <summary>示範中手真的被觸手抓住、也真的掙脫了。</summary>
    public bool ShowedEscape { get; private set; }

    public bool IsGrabbed => detector.Right.IsRestrained;
    public override MediaPipeHandRig[] Hands => new[] { hand };

    protected override void Awake()
    {
        base.Awake();
        tintBlock = new MaterialPropertyBlock();
        target = handEntry;
        tracker.SetHand(false, null);
    }

    protected override IEnumerator Play()
    {
        Say(WriteDemoStep.Fogged, foggedText);
        yield return new WaitForSeconds(1.8f);

        Say(WriteDemoStep.Blow, blowText);
        yield return new WaitForSeconds(0.8f);
        yield return BlowUntil(0.5f);

        Say(WriteDemoStep.FogReturns, fogReturnsText);
        yield return new WaitForSeconds(2.6f);

        Say(WriteDemoStep.BlowAgain, blowAgainText);
        yield return BlowUntil(0.12f);
        breath.ClearFog();
        yield return new WaitForSeconds(0.8f);

        Say(WriteDemoStep.Erase, eraseText);
        erase.BeginErasing();
        SetVisible(true);
        yield return WipeCharacter();
        yield return new WaitForSeconds(0.6f);

        Say(WriteDemoStep.Write, writeText);
        writing.BeginWriting();
        yield return ChangeToPointing(StrokePoint(0, 0) + new Vector2(0.5f, -0.8f), 0.9f);
        yield return new WaitForSeconds(1.2f);
        for (int i = 0; i < strokes.Length; i++)
            yield return WriteStroke(i);

        Say(WriteDemoStep.Done, doneText);
        yield return new WaitForSeconds(0.5f);
        yield return Move(handEntry, 1.4f);
        SetVisible(false);
    }

    protected override void OnLeaving()
    {
        Step = WriteDemoStep.Leaving;
    }

    private void Say(WriteDemoStep step, string text)
    {
        Step = step;
        Say(text);
    }

    private IEnumerator BlowUntil(float density)
    {
        const float Timeout = 8f;
        breath.IsBlowing = true;
        for (float t = 0f; breath.Density > density && t < Timeout; t += Time.deltaTime)
            yield return null;
        breath.IsBlowing = false;

        if (breath.Density > density)
            Debug.LogError($"示範吹了 {Timeout} 秒，霧還有 {breath.Density:0.00}；檢查 Fog Strength。", this);
    }

    /// <summary>手掌左右來回擦，由上往下，擦乾淨就停。</summary>
    private IEnumerator WipeCharacter()
    {
        const int Rows = 4;
        Vector2 center = wrongCharacter.transform.position;
        Vector2 half = (Vector2)wrongCharacter.transform.lossyScale * 0.36f;
        yield return Move(center + new Vector2(half.x, half.y), 1.6f);
        yield return new WaitForSeconds(0.3f);

        for (int row = 0; row < Rows && !erase.IsComplete; row++)
        {
            if (row == 1)
                yield return GetGrabbedAndEscape(center + new Vector2(0.3f, half.y * 0.4f));

            float y = center.y + Mathf.Lerp(half.y, -half.y, row / (Rows - 1f));
            float side = row % 2 == 0 ? 1f : -1f;
            yield return Move(new Vector2(center.x + half.x * side, y), 0.25f);
            yield return Move(new Vector2(center.x - half.x * side, y), 0.85f);
        }

        yield return WaitFor(() => erase.IsComplete, "錯字應該要擦乾淨了");
    }

    /// <summary>擦到一半，觸手從地板冒出來抓住手；甩手掙脫。</summary>
    private IEnumerator GetGrabbedAndEscape(Vector2 spot)
    {
        Say(WriteDemoStep.Tentacle, tentacleText);
        attack.BeginAttacks();
        yield return Move(spot, 1.2f);
        yield return WaitFor(() => attack.State == AttackState.Holding, "的手應該要被觸手抓住", 5f);
        bool grabbed = IsGrabbed;
        yield return new WaitForSeconds(0.8f);

        Say(WriteDemoStep.Struggle, struggleText);
        yield return new WaitForSeconds(0.9f);
        for (float t = 0f; t < shakeSeconds; t += Time.deltaTime)
        {
            // 越甩越大力
            float power = Mathf.Lerp(0.5f, 1f, t / shakeSeconds);
            float swing = Mathf.Sin(t * Mathf.PI * 2f * 2.6f) * power;
            target = spot + new Vector2(swing * shakeDistance, Mathf.Abs(swing) * 0.15f);
            shakeRoll = -swing * 22f;
            yield return null;
        }

        attack.Escape();
        attack.StopAttacks();
        ShowedEscape = grabbed && !IsGrabbed;
        shakeRoll = 0f;
        yield return Move(spot + new Vector2(1.3f, 0.5f), 0.4f);

        Say(WriteDemoStep.EraseAgain, eraseAgainText);
        yield return new WaitForSeconds(1.2f);
    }

    private IEnumerator WriteStroke(int index)    {
        yield return Move(StrokePoint(index, 0), 0.5f);
        yield return WaitFor(() => writing.IsPenDown, $"第 {index + 1} 畫應該要下筆了");

        for (int i = 1; i < strokes[index].childCount; i++)
        {
            Vector2 next = StrokePoint(index, i);
            yield return Move(next, Vector2.Distance(target, next) / writeSpeed, false);
        }

        yield return WaitFor(() => writing.CompletedStrokes > index, $"第 {index + 1} 畫應該要寫完了");
    }

    private Vector2 StrokePoint(int stroke, int point)
    {
        return strokes[stroke].GetChild(point).position;
    }

    private IEnumerator WaitFor(System.Func<bool> condition, string expectation, float timeout = 1.5f)
    {
        for (float t = 0f; !condition() && t < timeout; t += Time.deltaTime)
            yield return null;

        if (!condition())
            Debug.LogError($"示範{expectation}，但沒有；檢查手勢和筆畫位置。", this);
    }

    private IEnumerator Move(Vector2 to, float seconds, bool smooth = true)
    {
        Vector2 from = target;
        for (float t = Time.deltaTime / seconds; t < 1f; t += Time.deltaTime / seconds)
        {
            target = Vector2.Lerp(from, to, smooth ? Mathf.SmoothStep(0f, 1f, t) : t);
            yield return null;
        }

        target = to;
        yield return null;
    }

    private IEnumerator ChangeToPointing(Vector2 to, float seconds)
    {
        Vector2 from = target;
        for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
        {
            pointing = Mathf.SmoothStep(0f, 1f, t);
            target = Vector2.Lerp(from, to, pointing);
            yield return null;
        }

        pointing = 1f;
        target = to;
    }

    private void SetVisible(bool visible)
    {
        handVisible = visible;
        if (visible)
            PoseHand();
        else
            tracker.SetHand(false, null);
        SetHandsVisible(visible);
    }

    protected override void Update()
    {
        base.Update();
        breath.Brightness = Brightness;
    }

    private void LateUpdate()
    {
        if (handVisible)
            PoseHand();

        // 字和筆畫不受燈光影響，要跟著變暗
        Tint(wrongCharacter);
        foreach (Renderer part in correctCharacter.GetComponentsInChildren<Renderer>())
            Tint(part);
    }

    private void Tint(Renderer part)
    {
        Color color = part.sharedMaterial.color * Brightness;
        color.a = part.sharedMaterial.color.a;
        part.GetPropertyBlock(tintBlock);
        tintBlock.SetColor(ColorId, color);
        part.SetPropertyBlock(tintBlock);
    }

    /// <summary>張開手掌時讓掌心的影子落在 target，伸食指時改用指尖。</summary>
    private void PoseHand()
    {
        for (int i = 0; i < shape.Length; i++)
            shape[i] = Vector3.Lerp(DemoHandShapes.Open[i], DemoHandShapes.Pointing[i], pointing);

        Vector3 anchor = Vector3.Lerp(DemoHandShapes.Palm(shape), shape[DemoHandShapes.IndexTip], pointing);
        Quaternion rotation = Quaternion.Slerp(Quaternion.Euler(wipeAngles), Quaternion.Euler(pointAngles), pointing)
            * Quaternion.Euler(0f, 0f, shakeRoll);
        var onWall = new Vector3(target.x, target.y, detector.PlaneZ);
        DemoHandShapes.Place(shape, anchor, false, HandPositionFor(onWall), rotation, handSize, joints);

        hand.Pose(joints);
        tracker.SetHand(false, joints);
    }
}
