using System.Collections;
using ShadowDust.ShadowCubes;
using UnityEngine;

public enum PuzzleDemoStep
{
    Falling,
    RaiseHand,
    Pinch,
    Carry,
    Restored,
    Leaving
}

/// <summary>
/// 第一關前的示範：昏倒後的夢境裡，壁畫掉下一塊碎片，一隻手舉到光前，捏起碎片拼回缺口，演完就醒來進入第一關。
/// </summary>
public class PuzzleDemo : LevelDemo
{
    [Header("Puzzle")]
    [SerializeField, Tooltip("示範用的壁畫碎片；一開始嵌在缺口裡")]
    private PuzzleCube piece;

    [SerializeField, Tooltip("碎片的發光效果；掉下來之後才開始發亮")]
    private PuzzlePieceGlow pieceGlow;

    [SerializeField, Tooltip("碎片掉到地上的位置與角度")]
    private Transform fallenSpot;

    [Header("Hand")]
    [SerializeField, Tooltip("示範的右手；它的 Source 要留空")]
    private MediaPipeHandRig hand;

    [SerializeField, Tooltip("捏合點投影到牆前的游標，和第一關的一樣")]
    private Transform pinchCursor;

    [SerializeField, Tooltip("游標所在的平面，和第一關的 Projection Plane Z 一樣")]
    private float cursorPlaneZ = -1f;

    [SerializeField, Min(0.01f), Tooltip("手腕到中指根部的長度")]
    private float handSize = 0.75f;

    [SerializeField, Tooltip("手的角度；(0,0,0) 是手背朝玩家、手指朝上")]
    private Vector3 handAngles = new Vector3(0f, -30f, 10f);

    [SerializeField, Tooltip("手從畫面外進來時，游標的起點")]
    private Vector2 handEntry = new Vector2(5.5f, -10f);

    [Header("Steps")]
    [SerializeField, TextArea]
    private string fallingText = "壁畫掉了一塊……";

    [SerializeField, TextArea]
    private string raiseHandText = "把手舉到光前\n牆上會出現手的影子";

    [SerializeField, TextArea]
    private string pinchText = "用拇指和食指，捏住碎片";

    [SerializeField, TextArea]
    private string carryText = "捏著不放，移到壁畫的缺口";

    [SerializeField, TextArea]
    private string restoredText = "靠近缺口，碎片就會拼回去";

    private readonly Vector3[] shape = new Vector3[DemoHandShapes.JointCount];
    private readonly Vector3[] joints = new Vector3[DemoHandShapes.JointCount];
    private Vector2 cursor;
    private float pinch;

    public PuzzleDemoStep Step { get; private set; }
    public override MediaPipeHandRig[] Hands => new[] { hand };

    protected override void Awake()
    {
        base.Awake();

        // 掉下來之前嵌在壁畫裡
        piece.isSnapped = true;
        pieceGlow.enabled = false;
        piece.transform.SetPositionAndRotation(piece.targetSlot.position, piece.targetSlot.rotation);
        pinchCursor.gameObject.SetActive(false);
        cursor = handEntry;
    }

    protected override IEnumerator Play()
    {
        Say(PuzzleDemoStep.Falling, fallingText);
        yield return DropPiece(0.9f);
        yield return new WaitForSeconds(1f);

        Say(PuzzleDemoStep.RaiseHand, raiseHandText);
        PoseHand();
        SetHandVisible(true);
        yield return MoveHand((Vector2)fallenSpot.position + new Vector2(1.2f, 1.6f), 1.8f);
        yield return new WaitForSeconds(1.2f);

        Say(PuzzleDemoStep.Pinch, pinchText);
        yield return MoveHand(fallenSpot.position, 1f);
        yield return ChangePinch(1f, 0.6f);
        yield return new WaitForSeconds(1f);

        Say(PuzzleDemoStep.Carry, carryText);
        yield return MoveHand(piece.targetSlot.position, 3f, true);
        if (piece.isSnapped)
            Say(PuzzleDemoStep.Restored, restoredText);
        else
            Debug.LogError("示範的手到了缺口，但碎片沒有吸附；檢查 Snap Distance。", this);
        yield return new WaitForSeconds(0.8f);
        yield return ChangePinch(0f, 0.6f);
        yield return MoveHand(handEntry, 1.6f);
        SetHandVisible(false);
    }

    protected override void OnLeaving()
    {
        Step = PuzzleDemoStep.Leaving;
    }

    private void Say(PuzzleDemoStep step, string text)
    {
        Step = step;
        Say(text);
    }

    private IEnumerator DropPiece(float seconds)
    {
        Transform slot = piece.targetSlot;
        for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
        {
            // 往下越掉越快，水平等速往外飛
            Vector3 position = Vector3.Lerp(slot.position, fallenSpot.position, t);
            position.y = Mathf.Lerp(slot.position.y, fallenSpot.position.y, t * t);
            piece.transform.SetPositionAndRotation(position, Quaternion.Slerp(slot.rotation, fallenSpot.rotation, t));
            yield return null;
        }

        piece.transform.SetPositionAndRotation(fallenSpot.position, fallenSpot.rotation);
        piece.isSnapped = false;
        pieceGlow.enabled = true;
    }

    /// <summary>把游標移到目標；carry 時碎片跟著走，靠近缺口會由 PuzzleCube 自己吸附，和遊戲裡一樣。</summary>
    private IEnumerator MoveHand(Vector2 target, float seconds, bool carry = false)
    {
        Vector2 from = cursor;
        for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
        {
            cursor = Vector2.Lerp(from, target, Mathf.SmoothStep(0f, 1f, t));
            if (carry && !piece.isSnapped)
                piece.transform.position = new Vector3(cursor.x, cursor.y, fallenSpot.position.z);
            yield return null;
        }

        cursor = target;
    }

    private IEnumerator ChangePinch(float target, float seconds)
    {
        while (!Mathf.Approximately(pinch, target))
        {
            pinch = Mathf.MoveTowards(pinch, target, Time.deltaTime / seconds);
            yield return null;
        }
    }

    private void SetHandVisible(bool visible)
    {
        SetHandsVisible(visible);
        pinchCursor.gameObject.SetActive(visible);
    }

    private void LateUpdate()
    {
        if (pinchCursor.gameObject.activeSelf)
            PoseHand();
    }

    /// <summary>讓捏合點的影子剛好落在游標；張開與捏合之間直接內插關節點。</summary>
    private void PoseHand()
    {
        float amount = Mathf.SmoothStep(0f, 1f, pinch);
        for (int i = 0; i < shape.Length; i++)
            shape[i] = Vector3.Lerp(DemoHandShapes.Open[i], DemoHandShapes.Pinched[i], amount);

        Vector3 onPlane = new Vector3(cursor.x, cursor.y, cursorPlaneZ);
        Vector3 pinchCenter =
            (DemoHandShapes.Pinched[DemoHandShapes.ThumbTip] + DemoHandShapes.Pinched[DemoHandShapes.IndexTip]) * 0.5f;
        DemoHandShapes.Place(
            shape, pinchCenter, false, HandPositionFor(onPlane), Quaternion.Euler(handAngles), handSize, joints);

        hand.Pose(joints);
        pinchCursor.position = onPlane;
    }
}
