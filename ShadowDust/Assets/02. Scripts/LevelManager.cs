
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

    [SerializeField, Tooltip("場景名稱以這個開頭的算教學關；勾選跳過教學時不會載入")]
    private string tutorialPrefix = "Tutorial";

    [SerializeField]
    private string mainMenuScene = "00. MainMenu";

    [SerializeField]
    private string endingScene = "Ending";

    [Header("Story")]
    [SerializeField, Tooltip("關卡之間的劇情文字檔（格式見檔案開頭）；留空就不播劇情")]
    private TextAsset story;

    [SerializeField, Tooltip("劇情用的字型，要有中文字")]
    private Font storyFont;

    [SerializeField]
    private int currentLevelIndex = -1;

    public int CurrentLevelIndex => currentLevelIndex;

    /// <summary>
    /// 跳過所有教學關，由主選單的勾選框設定。只在這次執行期間有效，關掉遊戲就恢復成不跳過，
    /// 下一位玩家（和自動測試）不會被上一次的設定影響。
    /// </summary>
    public static bool SkipTutorials { get; set; }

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
        if (StoryInterlude.IsPlaying)
            return;

        // 劇情 [Start]：開場之後、第一關（或第一個示範）之前
        int first = NextPlayableIndex(-1);
        StoryInterlude.Play(story, storyFont, "Start", () => LoadLevelOrFinish(first));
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
        if (currentLevelIndex < 0 || StoryInterlude.IsPlaying)
            return;

        // 劇情 [After 場景名稱]：這一關結束後，不管下一個是示範、下一關還是結局都會先播
        string finished = levelScenes[currentLevelIndex];
        int nextIndex = NextPlayableIndex(currentLevelIndex);
        StoryInterlude.Play(story, storyFont, "After " + finished, () => LoadLevelOrFinish(nextIndex));
    }

    private void LoadLevelOrFinish(int index)
    {
        if (index < levelScenes.Count)
            LoadLevel(index);
        else
            FinishGame();
    }

    /// <summary>index 之後第一個要玩的關卡；勾選跳過教學時略過教學關。都沒有時回傳關卡數。</summary>
    private int NextPlayableIndex(int index)
    {
        int next = index + 1;
        while (SkipTutorials && next < levelScenes.Count && IsTutorial(levelScenes[next]))
            next++;
        return next;
    }

    private bool IsTutorial(string scene)
    {
        return !string.IsNullOrEmpty(tutorialPrefix) && scene.StartsWith(tutorialPrefix);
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
