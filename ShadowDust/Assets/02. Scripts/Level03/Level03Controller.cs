using UnityEngine;

public enum Level03State
{
    Fogged,         // 壁畫被霧遮住，等玩家吹散
    MuralRevealed,  // 看到壁畫，黑液流出、觸手開始攻擊；等霧重新遮住
    QuestionHidden, // 已換成 WHO ARE YOU？，等玩家再次吹散
    Erasing,        // 擦掉錯字
    Writing,        // 寫上正確的字
    Completed
}

/// <summary>
/// Level003 的流程：依序推進各階段，並通知霧氣、黑液、觸手、擦除與書寫何時開始或停止。
/// 觸手攻擊有自己的狀態，不受這裡的階段影響，只由這裡啟動與停止。
/// </summary>
[DefaultExecutionOrder(18)] // 等霧氣、擦除與書寫更新完這一幀
public class Level03Controller : MonoBehaviour
{
    [Header("Wall Content")]
    [SerializeField, Tooltip("第一次吹散霧氣時看到的壁畫")]
    private GameObject mural;
    [SerializeField, Tooltip("第二次吹散霧氣時看到的問題與名字")]
    private GameObject question;

    [Header("Systems")]
    [SerializeField] private FogController fog;
    [SerializeField] private CorruptionController corruption;
    [SerializeField] private ShadowAttackController attack;
    [SerializeField] private NameEraseController erase;
    [SerializeField] private StrokeWritingController writing;
    [SerializeField] private LevelCompletion completion;

    [Header("Fog")]
    [SerializeField, Range(0f, 0.95f), Tooltip("霧氣濃度降到多少以下，就算玩家已經看見牆上的內容；不需要完全吹散")]
    private float visibleDensity = 0.6f;

    [Header("Timing")]
    [SerializeField, Min(0f), Tooltip("看到壁畫後，幾秒才開始流出黑液")]
    private float corruptionDelay = 1.5f;

    private float stateTime;
    private bool attacksStarted;

    public Level03State State { get; private set; } = Level03State.Fogged;

    private bool IsWallVisible => fog.Density <= visibleDensity;

    private void Start()
    {
        if (mural == null || question == null || fog == null || corruption == null
            || attack == null || erase == null || writing == null || completion == null)
        {
            Debug.LogError("Level03Controller 有欄位沒有指定。", this);
            enabled = false;
            return;
        }

        fog.RevealDensity = visibleDensity; // 霧在這個濃度剛好讓牆透出來，跟這裡的判定對齊
        ShowQuestion(false);
    }

    private void Update()
    {
        Step(Time.deltaTime);
    }

    private void Step(float deltaTime)
    {
        stateTime += deltaTime;

        switch (State)
        {
            case Level03State.Fogged:
                if (IsWallVisible)
                    ChangeState(Level03State.MuralRevealed);
                break;

            case Level03State.MuralRevealed:
                UpdateCorruption();
                // 攻擊開始後，才趁霧完全遮住時替換，玩家不會看到變化的瞬間
                if (attacksStarted && fog.Density >= 1f)
                {
                    ShowQuestion(true);
                    ChangeState(Level03State.QuestionHidden);
                }
                break;

            case Level03State.QuestionHidden:
                if (IsWallVisible)
                {
                    // 擦字、寫字要看得到手、字和撲過來的觸手：房間濃霧會連手一起蓋掉，所以這時讓霧散光、不再回來
                    fog.Dissipate();
                    erase.BeginErasing();
                    ChangeState(Level03State.Erasing);
                }
                break;

            case Level03State.Erasing:
                if (erase.IsComplete)
                {
                    writing.BeginWriting();
                    ChangeState(Level03State.Writing);
                }
                break;

            case Level03State.Writing:
                if (writing.IsComplete)
                    Finish();
                break;
        }
    }

    private void UpdateCorruption()
    {
        if (attacksStarted)
            return;

        if (stateTime >= corruptionDelay)
            corruption.Begin();

        if (corruption.IsFormed)
        {
            attacksStarted = true;
            attack.BeginAttacks();
        }
    }

    private void Finish()
    {
        ChangeState(Level03State.Completed);
        attack.StopAttacks(); // 同時送出解除所有硬體束縛的訊號
        fog.Dissipate();
        corruption.Recede();
        completion.Complete();
    }

    private void ShowQuestion(bool visible)
    {
        mural.SetActive(!visible);
        question.SetActive(visible);
    }

    private void ChangeState(Level03State newState)
    {
        State = newState;
        stateTime = 0f;
        Debug.Log("Level03 " + newState);
    }
}
