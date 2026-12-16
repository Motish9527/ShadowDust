using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

/// <summary>
/// 共用的過關流程：顯示過關文字、更新遊戲狀態，並在幾秒後進入下一關。
/// 何時過關由各關卡的控制器決定，達成時呼叫 Complete()。
/// </summary>
public class LevelCompletion : MonoBehaviour
{
    [SerializeField, Tooltip("過關時顯示在畫面中央的文字；留空則不顯示")]
    private string completeMessage = "PASS";

    [SerializeField, Min(0f), Tooltip("過關後等待幾秒才進入下一關")]
    private float nextLevelDelay = 3f;

    [SerializeField, Tooltip("直接播放本場景（沒有 LevelManager）時要載入的下一關")]
    private string fallbackNextScene = "";

    [SerializeField, Tooltip("過關時觸發，之後可以接動畫、音效與特效")]
    private UnityEvent onCompleted = new UnityEvent();

    private GUIStyle messageStyle;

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
