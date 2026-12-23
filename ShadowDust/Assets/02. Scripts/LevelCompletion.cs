using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

/// <summary>
/// 共用的過關流程：更新遊戲狀態，並在幾秒後進入下一關。
/// 何時過關由各關卡的控制器決定，達成時呼叫 Complete()。
/// </summary>
public class LevelCompletion : MonoBehaviour
{
    [SerializeField, Min(0f), Tooltip("過關後等待幾秒才進入下一關")]
    private float nextLevelDelay = 3f;

    [SerializeField, Tooltip("直接播放本場景（沒有 LevelManager）時要載入的下一關")]
    private string fallbackNextScene = "";

    [SerializeField, Tooltip("過關時觸發，之後可以接動畫、音效與特效")]
    private UnityEvent onCompleted = new UnityEvent();

    public bool IsComplete { get; private set; }

    public void Complete()
    {
        if (IsComplete)
            return;

        IsComplete = true;
        Debug.Log("Level Complete!");

        // 直接播放關卡場景時沒有 GameManager（它從 MainMenu 帶過來）
        if (GameManager.Instance != null)
            GameManager.Instance.ChangeState(GameState.LevelComplete);

        onCompleted.Invoke();
        StartCoroutine(LoadNextLevel());
    }

    private IEnumerator LoadNextLevel()
    {
        yield return new WaitForSeconds(nextLevelDelay);

        // 從主選單進入時由 LevelManager 管理關卡順序；直接播放本場景時沒有 LevelManager
        LevelManager levels = LevelManager.Instance;
        if (levels != null && levels.CurrentLevelIndex >= 0)
            levels.NextLevel();
        else if (!string.IsNullOrEmpty(fallbackNextScene))
            SceneManager.LoadScene(fallbackNextScene);
        else
            Debug.LogWarning("LevelCompletion 沒有設定下一關，停留在目前場景。", this);
    }
}
