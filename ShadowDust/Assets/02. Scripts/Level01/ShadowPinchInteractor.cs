
using UnityEngine;
using ShadowDust.ShadowCubes;

/// <summary>
/// 偵測手部捏合並將捏合位置投影到指定平面，讓玩家抓取及拖曳指定 Tag 的關卡物件。
/// </summary>
public class ShadowPinchInteractor : MonoBehaviour
{
    [Header("Hand Tracking")]
    public MediaPipeHandSource handSource;

    [Header("Pinch Detection")]
    public float pinchThreshold = 0.35f;
    public float releaseThreshold = 0.50f;

    [Header("Projection")]
    public Light spotLight;
    public Transform pinchCursor;
    public float projectionPlaneZ = -1f;

    [Header("Puzzle Interaction")]
    [SerializeField, Tooltip("可互動物件必須使用此 Tag；捏合時會抓取游標附近最近的物件。")]
    private string puzzlePieceTag = "PuzzlePiece";
    public float grabDistance = 1.2f;

    private Transform heldPuzzlePiece;
    private GameObject[] puzzlePieces = new GameObject[0];
    private bool isHolding;
    private Vector3 grabOffset;
    private bool isPinching = false;

    private void Awake()
    {
        RefreshPuzzlePieces();
    }

    /// <summary>
    /// 更新手部捏合狀態、投影游標位置及物件互動。
    /// </summary>
    void Update()
    {
        if (handSource == null) return;

        
        TrackedHand hand = handSource.GetHand(false);

        if (hand == null)
        {
            if (pinchCursor != null)
                pinchCursor.gameObject.SetActive(false);

            if (isPinching)
            {
                isPinching = false;
                Debug.Log("Pinch End - Hand Lost");
            }

            if (isHolding)
            {
                isHolding = false;
                heldPuzzlePiece = null;
                Debug.Log("Puzzle Released - Hand Lost");
            }

            return;
        }

        
        Vector3 thumb = hand.joints[4];
        Vector3 index = hand.joints[8];

     
        Vector3 pinchPoint = (thumb + index) * 0.5f;

       
        float handSize = Vector3.Distance(
            hand.joints[0],
            hand.joints[9]
        );

        if (handSize < 0.0001f) return;

        float pinchRatio =
            Vector3.Distance(thumb, index) / handSize;

        if (!isPinching && pinchRatio < pinchThreshold)
        {
            isPinching = true;
            RefreshPuzzlePieces();
            Debug.Log("Pinch Start");
        }
        else if (isPinching && pinchRatio > releaseThreshold)
        {
            isPinching = false;
            Debug.Log("Pinch End");
        }

        
        if (spotLight == null || pinchCursor == null)
            return;

        Vector3 lightPos = spotLight.transform.position;
        Vector3 direction = pinchPoint - lightPos;

        
        if (Mathf.Abs(direction.z) < 0.0001f)
            return;

        float t = (projectionPlaneZ - lightPos.z) / direction.z;

        if (t <= 0f) return;

        Vector3 projectedPoint = lightPos + direction * t;

        pinchCursor.gameObject.SetActive(true);
        pinchCursor.position = projectedPoint;
        UpdatePuzzleInteraction();
    }


    /// <summary>
    /// 依捏合狀態抓取、移動或放開最近的 Tag 符合物件。
    /// </summary>
    void UpdatePuzzleInteraction()
    {
        if (pinchCursor == null)
            return;

        if (!pinchCursor.gameObject.activeSelf)
            return;

        Vector3 cursorPos = pinchCursor.position;

        
        if (isPinching && !isHolding)
        {
            float closestDistance = grabDistance;
            foreach (GameObject piece in puzzlePieces)
            {
                if (piece == null || !piece.activeInHierarchy)
                    continue;

                Vector3 piecePosition = piece.transform.position;
                float distance = Vector2.Distance(
                    new Vector2(cursorPos.x, cursorPos.y),
                    new Vector2(piecePosition.x, piecePosition.y)
                );

                if (distance <= closestDistance)
                {
                    closestDistance = distance;
                    heldPuzzlePiece = piece.transform;
                }
            }

            if (heldPuzzlePiece != null)
            {
                isHolding = true;
                grabOffset = heldPuzzlePiece.position - cursorPos;
                Debug.Log("Puzzle Grabbed: " + heldPuzzlePiece.name);
            }
        }

        if (isHolding)
        {
            if (isPinching)
            {
                if (heldPuzzlePiece == null)
                {
                    isHolding = false;
                    return;
                }

                heldPuzzlePiece.position = cursorPos + grabOffset;
            }
            else
            {
                isHolding = false;
                heldPuzzlePiece = null;
                Debug.Log("Puzzle Released");
            }
        }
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
