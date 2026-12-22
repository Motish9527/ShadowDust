using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Level002 的拉繩抽動（Arduino），模仿暗處有東西在拉扯，畫面上不顯示任何東西：
///   捧著小鳥時：每隔 minInterval～maxInterval 秒隨機抽一下，有 doubleChance 的機會連抽兩下
///   碰到牆壁掉下去時：猛拉一下
/// 用現有的 l、r、j 指令，Arduino 不用重燒。拉多少看 lightPullMs、strongPullMs（收線轉幾毫秒）。
/// 不需要放進場景：進 Level002 時自動加到 BirdController 上；要調數字，Play 時在 Inspector 改那個物件上的這個元件。
/// </summary>
[DefaultExecutionOrder(17)] // 等 BirdController 這一幀的狀態更新完
public class Level02RopeTwitch : MonoBehaviour
{
    const string SceneName = "Level002";

    [Tooltip("要不要抽動")]
    public bool twitchEnabled = true;

    [Header("捧著小鳥時隨機抽動")]
    [Min(0f), Tooltip("捧起小鳥後，至少隔幾秒才開始抽")]
    public float firstDelay = 4f;
    [Min(0.5f), Tooltip("兩次抽動之間最短幾秒")]
    public float minInterval = 6f;
    [Min(0.5f), Tooltip("兩次抽動之間最長幾秒")]
    public float maxInterval = 14f;
    [Range(0f, 1f), Tooltip("連抽兩下的機會")]
    public float doubleChance = 0.3f;
    [Min(0.1f), Tooltip("連抽兩下時，第二下隔幾秒")]
    public float doubleGap = 0.35f;
    [Min(0), Tooltip("輕抽：收線轉幾毫秒（越大拉越多）")]
    public int lightPullMs = 120;

    [Header("碰到牆壁")]
    [Tooltip("小鳥碰到牆壁掉下去時猛拉一下")]
    public bool jerkOnWall = true;
    [Min(0), Tooltip("猛拉：收線轉幾毫秒，拉住 0.15 秒再放")]
    public int strongPullMs = 250;

    BirdController bird;
    BirdState lastState;
    float heldTime;
    float nextTwitch;
    float secondAt = -1f; // 連抽的第二下什麼時候抽；-1 是沒有

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        SceneManager.sceneLoaded += (scene, mode) => AttachTo(scene);
        AttachTo(SceneManager.GetActiveScene()); // 直接按 Play 開 Level002 時，第一個場景已經載入了
    }

    static void AttachTo(Scene scene)
    {
        if (scene.name != SceneName) return;
        foreach (var root in scene.GetRootGameObjects())
        {
            var bird = root.GetComponentInChildren<BirdController>(true);
            if (bird == null) continue;
            if (bird.GetComponent<Level02RopeTwitch>() == null) bird.gameObject.AddComponent<Level02RopeTwitch>();
            return;
        }
    }

    void Awake()
    {
        bird = GetComponent<BirdController>();
        lastState = bird.State;
        ResetSchedule();
    }

    /// <summary>重新捧起時從頭算：先隔 firstDelay 秒（再隨機多 0～2 秒）才抽第一下。</summary>
    void ResetSchedule()
    {
        heldTime = 0f;
        secondAt = -1f;
        nextTwitch = firstDelay + Random.Range(0f, 2f);
    }

    void Update()
    {
        BirdState state = bird.State;
        if (state != lastState)
        {
            if (state == BirdState.Failed && bird.HitWall && jerkOnWall && twitchEnabled)
                Pull(strongPullMs, true, "碰到牆壁");
            if (state == BirdState.Failed || state == BirdState.Idle)
                ResetSchedule(); // 重新捧起後，一樣先隔 firstDelay 秒
            lastState = state;
        }

        if (!twitchEnabled || !bird.IsHeld)
            return;

        heldTime += Time.deltaTime;
        if (secondAt >= 0f && heldTime >= secondAt)
        {
            secondAt = -1f;
            Pull(lightPullMs, false, "連抽第二下");
        }
        if (heldTime < nextTwitch)
            return;

        if (Pull(lightPullMs, false, "隨機抽動") && Random.value < doubleChance)
            secondAt = heldTime + doubleGap;
        ScheduleNext(heldTime);
    }

    void ScheduleNext(float from)
    {
        nextTwitch = from + Random.Range(minInterval, Mathf.Max(minInterval, maxInterval));
    }

    bool Pull(int ms, bool hold, string why)
    {
        bool sent = ArduinoTension.Twitch(ms, hold);
        Debug.Log($"[Level02RopeTwitch] {why}：{(hold ? "猛拉" : "抽一下")} {ms} ms" + (sent ? "" : "（Arduino 沒接上或正在拉，略過）"));
        return sent;
    }
}
