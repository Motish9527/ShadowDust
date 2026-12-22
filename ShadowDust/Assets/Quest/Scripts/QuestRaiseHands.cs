using ShadowDust.ShadowCubes;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.SceneManagement;

/// <summary>
/// 主選單和結局沒有按鈕，頭盔裡改成舉起雙手：兩隻手都舉到眼前並維持一下，就開始遊戲或回到主選單；示範場景用來跳過。只在 Quest 場景裡用。
/// 手只是被頭盔看到不算，掌心要在眼前（見 HandUp）；而且要先看到一次手放下，免得上一個畫面舉著的手直接觸發。
/// </summary>
public class QuestRaiseHands : MonoBehaviour
{
    public enum Action { StartGame, ReturnToMainMenu, SkipDemo }

    public QuestHandSource source;
    [Tooltip("頭（頭盔相機），用來判斷手是不是舉到眼前；沒填就用 Camera.main")]
    public Transform head;
    public TextMesh text;
    public Action action;
    [Tooltip("主選單有開場演出時：舉手後播開場（開場播完自己進第一關），不直接進關卡")]
    public MainMenuController menu;
    [Tooltip("SkipDemo 時要跳過的示範")]
    public LevelDemo demo;
    [TextArea] public string prompt = "把雙手舉到眼前，開始遊戲";
    [Tooltip("兩隻手都要出現幾秒")]
    public float holdSeconds = 1.5f;
    [Tooltip("直接播放這個場景（沒有 LevelManager）時要載入的場景")]
    public string fallbackScene = "Level001";

    private float held;
    private bool done;
    private bool armed;

    public float Held => held;
    public bool Armed => armed;

    // 掌心在頭的座標裡（公尺）：前方 10～75 公分、不低於眼睛下方 25 公分、左右 50 公分內，才算舉到眼前
    public const float MinForward = 0.10f, MaxForward = 0.75f, MinUp = -0.25f, MaxSide = 0.50f;

    public static bool HandUp(QuestHand hand, Transform head, out Vector3 local)
    {
        local = Vector3.zero;
        if (hand == null || head == null) return false;
        local = head.InverseTransformPoint(hand.Palm);
        return local.z > MinForward && local.z < MaxForward && local.y > MinUp && Mathf.Abs(local.x) < MaxSide;
    }

    public static bool BothUp(QuestHandSource source, Transform head)
    {
        if (source == null) return false;
        return HandUp(source.GetHand(true), head, out _) && HandUp(source.GetHand(false), head, out _);
    }

    /// <summary>給紀錄用：兩隻手掌心在頭座標裡的位置。</summary>
    public static string Describe(QuestHandSource source, Transform head)
    {
        if (source == null) return "沒有手部來源";
        HandUp(source.GetHand(true), head, out var l);
        HandUp(source.GetHand(false), head, out var r);
        return $"左 {(source.GetHand(true) != null ? l.ToString("F2") : "無")}，右 {(source.GetHand(false) != null ? r.ToString("F2") : "無")}";
    }

    private void Update()
    {
        if (done)
            return;

        if (head == null && Camera.main != null) head = Camera.main.transform;
        bool up = BothUp(source, head);
        if (!up) armed = true;
        held = armed && up ? held + Time.deltaTime : 0f;
        string s = held > 0f ? prompt + "\n" + new string('●', Mathf.CeilToInt(held / holdSeconds * 5f)) : prompt;
        if (text.text != s)
            text.text = s;
        if (held < holdSeconds)
            return;

        done = true;
        if (action == Action.StartGame && head != null)
            QuestRig.RememberFacing(head.localRotation); // 看著標題舉手，這時最可能是正對前方
        Debug.Log($"[QuestRaiseHands] 雙手舉到眼前（{Describe(source, head)}）→ {action}");
        if (action == Action.StartGame && menu != null)
        {
            text.text = "";
            menu.StartGame();
            return;
        }
        if (action == Action.SkipDemo)
        {
            text.text = "";
            demo.Skip();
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
