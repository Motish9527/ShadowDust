using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Level001 的過關判定：所有拼圖都吸附到自己的位置後，觸發一次過關，並在幾秒後進入下一關。
/// </summary>
public class Level01Controller : MonoBehaviour
{
    [SerializeField, Tooltip("必須全部吸附才算過關的拼圖")]
    private PuzzleCube[] puzzlePieces = new PuzzleCube[0];

    [SerializeField, Tooltip("過關時顯示在畫面中央的文字；留空則不顯示")]
    private string completeMessage = "PASS";

    [SerializeField, Min(0f), Tooltip("過關後等待幾秒才進入下一關")]
    private float nextLevelDelay = 3f;

    [SerializeField, Tooltip("直接播放本場景（沒有 LevelManager）時要載入的下一關")]
    private string fallbackNextScene = "Level002";

    private GUIStyle messageStyle;

    public bool IsComplete { get; private set; }

    private void Start()
    {
        if (puzzlePieces.Length == 0)
            Debug.LogError("Level01Controller 沒有指定任何拼圖，無法判定過關。", this);
    }

    private void Update()
    {
        if (!IsComplete && AllPiecesSnapped())
            CompleteLevel();
    }

    private bool AllPiecesSnapped()
    {
        foreach (PuzzleCube piece in puzzlePieces)
        {
            if (piece == null || !piece.isSnapped)
                return false;
        }

        return puzzlePieces.Length > 0;
    }

    private void CompleteLevel()
    {
        IsComplete = true;
        Debug.Log("Level Complete!");

        // 直接播放關卡場景時沒有 GameManager（它從 MainMenu 帶過來）
        if (GameManager.Instance != null)
            GameManager.Instance.ChangeState(GameState.LevelComplete);

        StartCoroutine(LoadNextLevel());
    }

    private IEnumerator LoadNextLevel()
    {
        yield return new WaitForSeconds(nextLevelDelay);

        // 從主選單進入時由 LevelManager 管理關卡順序；直接播放本場景時沒有 LevelManager
        LevelManager levels = LevelManager.Instance;
        if (levels != null && levels.CurrentLevelIndex >= 0)
            levels.NextLevel();
        else
            SceneManager.LoadScene(fallbackNextScene);
    }

    private void OnGUI()
    {
        if (!IsComplete || string.IsNullOrEmpty(completeMessage))
            return;

        if (messageStyle == null)
        {
            messageStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
        }

        messageStyle.fontSize = Screen.height / 8;
        messageStyle.normal.textColor = Color.white;

        // 牆面很亮，用一條半透明深色底襯托文字（文字只畫一次，避免看起來疊兩層）
        float height = Screen.height / 4f;
        Rect area = new Rect(0f, (Screen.height - height) * 0.5f, Screen.width, height);
        Color previousColor = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(area, Texture2D.whiteTexture);
        GUI.color = previousColor;
        GUI.Label(area, completeMessage, messageStyle);
    }
}
