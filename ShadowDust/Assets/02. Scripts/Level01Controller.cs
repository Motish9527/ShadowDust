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

    [SerializeField, Min(0f), Tooltip("過關後等待幾秒才進入下一關")]
    private float nextLevelDelay = 3f;

    [SerializeField, Tooltip("直接播放本場景（沒有 LevelManager）時要載入的下一關")]
    private string fallbackNextScene = "Level002";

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
}
