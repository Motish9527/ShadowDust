
using UnityEngine;
using ShadowDust.ShadowCubes;

/// <summary>
/// 偵測左右手捏合並將捏合位置投影到指定平面，讓玩家抓取及拖曳指定 Tag 的關卡物件。
/// 兩隻手各自獨立，可以同時各抓一個物件。
/// </summary>
public class ShadowPinchInteractor : MonoBehaviour
{
    [Header("Hand Tracking")]
    [Tooltip("鏡頭版放 MediaPipeHandSource，Quest 版放 QuestHandSource")]
    public HandTracker handSource;

    [Header("Pinch Detection")]
    public float pinchThreshold = 0.35f;
    public float releaseThreshold = 0.50f;

    [Header("Projection")]
    public Light spotLight;
    [Tooltip("右手的游標；左手的游標會在執行時自動複製一個。")]
    public Transform pinchCursor;
    [Tooltip("看不看得到捏合點的小球。關掉時游標照樣跟著手（抓取判定不變），只是不畫出來，畫面上只剩手影")]
    public bool showPinchCursor = false;
    public float projectionPlaneZ = -1f;

    [Header("Puzzle Interaction")]
    [SerializeField, Tooltip("可互動物件必須使用此 Tag；捏合時會抓取游標附近最近的物件。")]
    private string puzzlePieceTag = "PuzzlePiece";
    public float grabDistance = 1.2f;

    /// <summary>單隻手的捏合與抓取狀態。</summary>
    private class HandGrab
    {
        public bool isLeft;
        public string label;
        public Transform cursor;
        public Transform heldPiece;
        public Vector3 grabOffset;
        public bool isPinching;
        public bool isHolding;
        public bool waitForNewPinch; // 拼圖吸附後，要先張開手再捏合才能抓下一個
    }

    private readonly HandGrab rightHand = new HandGrab { isLeft = false, label = "Right" };
    private readonly HandGrab leftHand = new HandGrab { isLeft = true, label = "Left" };
    private GameObject[] puzzlePieces = new GameObject[0];

    private void Awake()
    {
        rightHand.cursor = pinchCursor;
        if (pinchCursor != null)
        {
            // 先關掉外觀再複製，左手的游標也一樣看不到
            foreach (var r in pinchCursor.GetComponentsInChildren<Renderer>(true))
                r.enabled = showPinchCursor;
            leftHand.cursor = Instantiate(pinchCursor, pinchCursor.parent);
            leftHand.cursor.name = pinchCursor.name + " (Left)";
            leftHand.cursor.gameObject.SetActive(false);
        }

        RefreshPuzzlePieces();
    }

    /// <summary>
    /// 分別更新左右手的捏合狀態、投影游標位置及物件互動。
    /// </summary>
    void Update()
    {
        if (handSource == null) return;

        UpdateHand(rightHand, leftHand);
        UpdateHand(leftHand, rightHand);
    }

    private void UpdateHand(HandGrab grab, HandGrab otherGrab)
    {
        IHandPose hand = handSource.GetPose(grab.isLeft);

        if (hand == null)
        {
            if (grab.cursor != null)
                grab.cursor.gameObject.SetActive(false);

            if (grab.isPinching)
            {
                grab.isPinching = false;
                Debug.Log("Pinch End - Hand Lost (" + grab.label + ")");
            }

            if (grab.isHolding)
            {
                grab.isHolding = false;
                grab.heldPiece = null;
                Debug.Log("Puzzle Released - Hand Lost (" + grab.label + ")");
            }

            return;
        }

        Vector3 thumb = hand.ThumbTip();
        Vector3 index = hand.IndexTip();
        Vector3 pinchPoint = (thumb + index) * 0.5f;

        float handSize = Vector3.Distance(hand.Wrist, hand.MiddleKnuckle());
        if (handSize < 0.0001f) return;

        float pinchRatio = Vector3.Distance(thumb, index) / handSize;

        if (!grab.isPinching && pinchRatio < pinchThreshold)
        {
            grab.isPinching = true;
            grab.waitForNewPinch = false;
            RefreshPuzzlePieces();
            Debug.Log("Pinch Start (" + grab.label + ")");
        }
        else if (grab.isPinching && pinchRatio > releaseThreshold)
        {
            grab.isPinching = false;
            Debug.Log("Pinch End (" + grab.label + ")");
        }

        if (spotLight == null || grab.cursor == null)
            return;

        Vector3 lightPos = spotLight.transform.position;
        Vector3 direction = pinchPoint - lightPos;

        if (Mathf.Abs(direction.z) < 0.0001f)
            return;

        float t = (projectionPlaneZ - lightPos.z) / direction.z;
        if (t <= 0f) return;

        grab.cursor.gameObject.SetActive(true);
        grab.cursor.position = lightPos + direction * t;
        UpdatePuzzleInteraction(grab, otherGrab);
    }

    /// <summary>
    /// 依捏合狀態抓取、移動或放開最近的 Tag 符合物件。另一隻手正拿著的物件不會被搶走。
    /// </summary>
    private void UpdatePuzzleInteraction(HandGrab grab, HandGrab otherGrab)
    {
        Vector3 cursorPos = grab.cursor.position;

        if (grab.isPinching && !grab.isHolding && !grab.waitForNewPinch)
        {
            float closestDistance = grabDistance;
            foreach (GameObject piece in puzzlePieces)
            {
                if (piece == null || !piece.activeInHierarchy || IsSnapped(piece.transform))
                    continue;

                if (otherGrab.isHolding && otherGrab.heldPiece == piece.transform)
                    continue;

                Vector3 piecePosition = piece.transform.position;
                float distance = Vector2.Distance(
                    new Vector2(cursorPos.x, cursorPos.y),
                    new Vector2(piecePosition.x, piecePosition.y)
                );

                if (distance <= closestDistance)
                {
                    closestDistance = distance;
                    grab.heldPiece = piece.transform;
                }
            }

            if (grab.heldPiece != null)
            {
                grab.isHolding = true;
                grab.grabOffset = grab.heldPiece.position - cursorPos;
                Debug.Log("Puzzle Grabbed: " + grab.heldPiece.name + " (" + grab.label + ")");
            }
        }

        if (grab.isHolding)
        {
            if (grab.isPinching)
            {
                if (grab.heldPiece == null)
                {
                    grab.isHolding = false;
                    return;
                }

                // 已吸附到位：自動放手，不再拖動
                if (IsSnapped(grab.heldPiece))
                {
                    grab.isHolding = false;
                    grab.heldPiece = null;
                    grab.waitForNewPinch = true;
                    Debug.Log("Puzzle Released - Snapped (" + grab.label + ")");
                    return;
                }

                grab.heldPiece.position = cursorPos + grab.grabOffset;
            }
            else
            {
                grab.isHolding = false;
                grab.heldPiece = null;
                Debug.Log("Puzzle Released (" + grab.label + ")");
            }
        }
    }

    /// <summary>沒有 PuzzleCube 的物件（例如測試方塊）一律視為未吸附。</summary>
    private static bool IsSnapped(Transform piece)
    {
        return piece.TryGetComponent(out PuzzleCube cube) && cube.isSnapped;
    }

    private void RefreshPuzzlePieces()
    {
        if (string.IsNullOrWhiteSpace(puzzlePieceTag))
        {
            Debug.LogError("Puzzle Piece Tag is empty. Set it in the Inspector.", this);
            puzzlePieces = new GameObject[0];
            return;
        }

        try
        {
            puzzlePieces = GameObject.FindGameObjectsWithTag(puzzlePieceTag);
        }
        catch (UnityException exception)
        {
            Debug.LogError(
                "Puzzle Piece Tag '" + puzzlePieceTag + "' is not defined. Add it in Project Settings > Tags and Layers. " +
                exception.Message,
                this);
            puzzlePieces = new GameObject[0];
        }
    }

}
