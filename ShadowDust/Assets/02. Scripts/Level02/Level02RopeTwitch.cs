using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Level002 的拉繩抽動（Arduino），看起來是地板下的黑影在干擾：
///   黑影先從地板冒出（預警），接著伸上來抓住小鳥，抓到的那一刻拉繩收緊，然後縮回地板。
///   捧著小鳥時：每隔 minInterval～maxInterval 秒來抓一次，有 doubleChance 的機會連拉兩下
///   碰到牆壁掉下去時：黑影很快竄上來，抓到時猛拉一下
/// 黑影用 Level003 的觸手（Resources/Level02ShadowTentacle），只是外觀，不會碰到迷宮或小鳥。
/// 用現有的 l、r、j 指令，Arduino 不用重燒。拉多少看 lightPullMs、strongPullMs（收線轉幾毫秒）。
/// 不需要放進場景：進 Level002 時自動加到 BirdController 上；要調數字，Play 時在 Inspector 改那個物件上的這個元件。
/// </summary>
[DefaultExecutionOrder(17)] // 等 BirdController 這一幀的狀態更新完
public class Level02RopeTwitch : MonoBehaviour
{
    const string SceneName = "Level002";
    const string TentaclePrefab = "Level02ShadowTentacle";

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

    [Header("黑影（畫面）")]
    [Tooltip("顯示從地板伸上來抓小鳥的黑影；關掉就跟以前一樣直接抽，畫面上不顯示")]
    public bool showShadow = true;
    [Min(0.05f), Tooltip("捧著時：黑影先在地板冒出幾秒（預警）才伸上來")]
    public float warningSeconds = 0.7f;
    [Min(0.05f), Tooltip("碰到牆壁時：黑影冒出幾秒就竄上來")]
    public float wallWarningSeconds = 0.12f;
    [Min(0f), Tooltip("輕抽：抓住小鳥多久才縮回")]
    public float lightHoldSeconds = 0.4f;
    [Min(0f), Tooltip("猛拉：抓住小鳥多久才縮回")]
    public float strongHoldSeconds = 0.7f;
    [Tooltip("地板表面的高度")]
    public float floorY = -4.47f;
    [Tooltip("黑影根部的 z，越小離牆越遠")]
    public float floorZ = -1f;
    [Min(0f), Tooltip("根部離房間中央最遠多少（左右對稱）")]
    public float maxBaseX = 7f;
    [Min(0f), Tooltip("根部離小鳥正下方最多偏移多少")]
    public float baseRandomOffset = 1.2f;

    enum Phase { None, Warning, Reaching, Holding }

    BirdController bird;
    BirdState lastState;
    float heldTime;
    float nextTwitch;

    ShadowTentacle tentacle;
    Phase phase = Phase.None;
    float phaseTime;
    bool strong;           // 這一次是碰牆的猛拉
    bool twice;            // 這一次要連拉兩下
    bool secondDone;
    Vector3 fixedTarget;   // 碰牆時抓掉下去的位置，不跟著飛回去的小鳥
    string reason;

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

        var prefab = Resources.Load<GameObject>(TentaclePrefab);
        if (prefab != null)
        {
            // 放在小鳥同一個場景的最上層，離開 Level002 時一起清掉
            var go = Instantiate(prefab);
            go.name = "Shadow Grab（黑影干擾，Level02RopeTwitch 產生）";
            SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            tentacle = go.GetComponent<ShadowTentacle>();
        }
        else
        {
            Debug.LogWarning($"[Level02RopeTwitch] 找不到 Resources/{TentaclePrefab}，抽動時畫面上不會有黑影。");
        }
    }

    /// <summary>重新捧起時從頭算：先隔 firstDelay 秒（再隨機多 0～2 秒）才抽第一下。</summary>
    void ResetSchedule()
    {
        heldTime = 0f;
        nextTwitch = firstDelay + Random.Range(0f, 2f);
    }

    void Update()
    {
        BirdState state = bird.State;
        if (state != lastState)
        {
            if (state == BirdState.Failed && bird.HitWall && jerkOnWall && twitchEnabled)
                StartGrab(true, false, "碰到牆壁");
            else if (state == BirdState.Failed || state == BirdState.Completed)
                CancelGrab(); // 自己沒捧好掉了、或到終點：黑影沒抓到東西，縮回去
            if (state == BirdState.Failed || state == BirdState.Idle)
                ResetSchedule(); // 重新捧起後，一樣先隔 firstDelay 秒
            lastState = state;
        }

        UpdateGrab();

        if (!twitchEnabled || !bird.IsHeld || phase != Phase.None)
            return;

        heldTime += Time.deltaTime;
        if (heldTime < nextTwitch)
            return;

        StartGrab(false, Random.value < doubleChance, "隨機抽動");
        nextTwitch = heldTime + Random.Range(minInterval, Mathf.Max(minInterval, maxInterval));
    }

    Vector3 Target => strong ? fixedTarget : bird.transform.position;

    void StartGrab(bool isStrong, bool isDouble, string why)
    {
        strong = isStrong;
        twice = isDouble;
        secondDone = false;
        reason = why;
        fixedTarget = bird.transform.position;

        if (!showShadow || tentacle == null)
        {
            // 沒有黑影：跟以前一樣立刻抽
            Pull(why);
            if (isDouble) Invoke(nameof(PullSecond), doubleGap);
            phase = Phase.None;
            return;
        }

        if (phase == Phase.None || tentacle.State == TentacleState.Hidden)
        {
            float x = Target.x + Random.Range(-baseRandomOffset, baseRandomOffset);
            var root = new Vector3(Mathf.Clamp(x, -maxBaseX, maxBaseX), floorY, floorZ);
            tentacle.Emerge(root, Target, isStrong ? wallWarningSeconds : warningSeconds);
            SetPhase(Phase.Warning);
        }
        else if (phase == Phase.Warning)
        {
            phaseTime = Mathf.Max(phaseTime, warningSeconds); // 已經在冒了：碰牆就馬上竄上來
        }
        else if (phase == Phase.Holding)
        {
            Pull(why); // 已經抓著：直接猛拉
            SetPhase(Phase.Holding);
        }
        // Reaching：照常伸上去，抓到時用這次的力道
    }

    void UpdateGrab()
    {
        if (phase == Phase.None || tentacle == null)
            return;

        phaseTime += Time.deltaTime;
        tentacle.Follow(Target);

        // 捧著時的那一下：玩家在黑影抓到前就掉了小鳥，黑影撲空縮回
        if (!strong && !bird.IsHeld)
        {
            CancelGrab();
            return;
        }

        switch (phase)
        {
            case Phase.Warning:
                if (phaseTime >= (strong ? wallWarningSeconds : warningSeconds))
                {
                    tentacle.Extend();
                    SetPhase(Phase.Reaching);
                }
                break;

            case Phase.Reaching:
                if (tentacle.State == TentacleState.Holding)
                {
                    Pull(reason); // 抓到的那一刻拉繩收緊
                    SetPhase(Phase.Holding);
                }
                else if (tentacle.State == TentacleState.Hidden)
                {
                    SetPhase(Phase.None);
                }
                break;

            case Phase.Holding:
                if (twice && !secondDone && phaseTime >= doubleGap)
                {
                    secondDone = true;
                    Pull("連抽第二下");
                }
                float hold = strong ? strongHoldSeconds : lightHoldSeconds;
                if (twice) hold = Mathf.Max(hold, doubleGap + 0.25f);
                if (phaseTime >= hold)
                {
                    tentacle.Retract();
                    SetPhase(Phase.None);
                }
                break;
        }
    }

    void CancelGrab()
    {
        if (phase == Phase.None)
            return;
        if (tentacle != null)
            tentacle.Retract();
        SetPhase(Phase.None);
    }

    void SetPhase(Phase next)
    {
        phase = next;
        phaseTime = 0f;
    }

    void PullSecond() => Pull("連抽第二下");

    void Pull(string why)
    {
        int ms = strong ? strongPullMs : lightPullMs;
        bool sent = ArduinoTension.Twitch(ms, strong);
        Debug.Log($"[Level02RopeTwitch] {why}：{(strong ? "猛拉" : "抽一下")} {ms} ms" + (sent ? "" : "（Arduino 沒接上或正在拉，略過）"));
    }

    void OnDestroy()
    {
        if (tentacle != null)
            Destroy(tentacle.gameObject);
    }
}
