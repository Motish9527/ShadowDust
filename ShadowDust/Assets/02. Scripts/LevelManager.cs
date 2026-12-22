
using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections.Generic;

public class LevelManager : MonoBehaviour
{
    public static LevelManager Instance { get; private set; }

    [SerializeField]
    private List<string> levelScenes = new List<string>
    {
        "Tutorial001",
        "Level001",
        "Tutorial002",
        "Level002",
        "Tutorial003",
        "Level003"
    };

    [SerializeField]
    private string mainMenuScene = "00. MainMenu";

    [SerializeField]
    private string endingScene = "Ending";

    [SerializeField]
    private int currentLevelIndex = -1;

    public int CurrentLevelIndex => currentLevelIndex;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
    }

    // 開始遊戲
    [ContextMenu("Start Game")]
    public void StartGame()
    {
        LoadLevel(0);
    }

    // 載入指定關卡
    public void LoadLevel(int index)
    {
        if (index < 0 || index >= levelScenes.Count)
        {
            Debug.LogError("Invalid Level Index");
            return;
        }

        currentLevelIndex = index;

        GameManager.Instance.ChangeState(GameState.Playing);

        SceneManager.LoadScene(levelScenes[index]);
    }

    // 進入下一關
    [ContextMenu("Next Level")]
    public void NextLevel()
    {
        if (currentLevelIndex < 0)
            return;

        int nextIndex = currentLevelIndex + 1;

        if (nextIndex < levelScenes.Count)
        {
            LoadLevel(nextIndex);
        }
        else
        {
            FinishGame();
        }
    }

    // 重新開始目前關卡
   [ContextMenu("Restart Level")]
    public void RestartLevel()
    {
        if (currentLevelIndex < 0)
        {
            Debug.LogWarning("目前沒有正在進行的關卡");
            return;
        }

        LoadLevel(currentLevelIndex);
    }

    // 返回主選單
    [ContextMenu("Return To Main Menu")]
    public void ReturnToMainMenu()
    {
        currentLevelIndex = -1;

        GameManager.Instance.ChangeState(GameState.MainMenu);

        SceneManager.LoadScene(mainMenuScene);
    }

    // 全部關卡完成
    private void FinishGame()
    {
        currentLevelIndex = -1;

        GameManager.Instance.ChangeState(GameState.GameComplete);

        SceneManager.LoadScene(endingScene);
    }
}
