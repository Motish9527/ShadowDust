using ShadowDust.ShadowCubes;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 主選單和結局沒有按鈕，頭盔裡改成舉起雙手：兩隻手都看到並維持一下，就開始遊戲或回到主選單。只在 Quest 場景裡用。
/// </summary>
public class QuestRaiseHands : MonoBehaviour
{
    public enum Action { StartGame, ReturnToMainMenu }

    public QuestHandSource source;
    public TextMesh text;
    public Action action;
    [Tooltip("主選單有開場演出時：舉手後播開場（開場播完自己進第一關），不直接進關卡")]
    public MainMenuController menu;
    [TextArea] public string prompt = "把雙手舉到眼前，開始遊戲";
    [Tooltip("兩隻手都要出現幾秒")]
    public float holdSeconds = 1.5f;
    [Tooltip("直接播放這個場景（沒有 LevelManager）時要載入的場景")]
    public string fallbackScene = "Level001";

    private float held;
    private bool done;

    public float Held => held;

    private void Update()
    {
        if (done)
            return;

        held = source.HandCount == 2 ? held + Time.deltaTime : 0f;
        string s = held > 0f ? prompt + "\n" + new string('●', Mathf.CeilToInt(held / holdSeconds * 5f)) : prompt;
        if (text.text != s)
            text.text = s;
        if (held < holdSeconds)
            return;

        done = true;
        if (action == Action.StartGame && menu != null)
        {
            text.text = "";
            menu.StartGame();
            return;
        }
        LevelManager levels = LevelManager.Instance;
        if (levels != null && GameManager.Instance != null)
        {
            if (action == Action.StartGame) levels.StartGame();
            else levels.ReturnToMainMenu();
        }
        else
        {
            SceneManager.LoadScene(fallbackScene);
        }
    }
}
