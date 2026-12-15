
using UnityEngine;

/// <summary>
/// 定義遊戲流程可切換的主要狀態。
/// </summary>
public enum GameState
{
    MainMenu,
    Playing,
    Paused,
    LevelComplete,
    GameComplete
}

/// <summary>
/// 管理遊戲整體狀態、提供單例存取，並切換場景時保持物件。
/// </summary>
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    [SerializeField]
    private GameState currentState = GameState.MainMenu;

    public GameState CurrentState => currentState;

    private void Awake()
    {
        // 確保只有一個 GameManager
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        // 切換 Scene 時保留此物件
        DontDestroyOnLoad(gameObject);
    }

    public void ChangeState(GameState newState)
    {
        currentState = newState;
        Debug.Log("Game State: " + currentState);
    }

    [ContextMenu("Test Playing")]
    private void TestPlaying()
    {
        ChangeState(GameState.Playing);
    }

    [ContextMenu("Test Level Complete")]
    private void TestLevelComplete()
    {
        ChangeState(GameState.LevelComplete);
    }
}
